using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace StreamerHub.Services;

public class TwitchUserInfo
{
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
}

public class TwitchAuthService
{
    public const string ClientId = AppSecrets.TwitchClientId;

    private static readonly string HttpsPrefix = string.Concat("http", "s", "://");
    private static readonly string HttpPrefix = string.Concat("http", "://");
    private static readonly string LocalHost = string.Concat("local", "host", ":8080");
    private static readonly string AuthDomain = string.Join(".", "id", "twitch", "tv");
    private static readonly string ApiDomain = string.Join(".", "api", "twitch", "tv");

    private static readonly string RedirectUri = $"{HttpPrefix}{LocalHost}/callback";
    private static readonly string ListenerPrefix = $"{HttpPrefix}{LocalHost}/callback/";
    private static readonly string AuthEndpoint = $"{HttpsPrefix}{AuthDomain}/oauth2/authorize";
    private static readonly string TokenEndpoint = $"{HttpsPrefix}{AuthDomain}/oauth2/token";
    private static readonly string UsersEndpoint = $"{HttpsPrefix}{ApiDomain}/helix/users";
    private static readonly string GamesEndpoint = $"{HttpsPrefix}{ApiDomain}/helix/games";
    private static readonly string ChannelsEndpoint = $"{HttpsPrefix}{ApiDomain}/helix/channels";

    private const string Scopes = "channel:manage:broadcast";
    private static readonly HttpClient Http = new();

    public async Task<TwitchUserInfo?> LoginAsync()
    {
        if (string.IsNullOrWhiteSpace(ClientId) || ClientId == "YOUR_TWITCH_CLIENT_ID_HERE")
            throw new InvalidOperationException("Please paste your VoidCast Client ID in Services/TwitchAuthService.cs first.");

        var codeVerifier = GenerateCodeVerifier();
        var codeChallenge = GenerateCodeChallenge(codeVerifier);
        var state = Guid.NewGuid().ToString("N");

        var authUrl =
            $"{AuthEndpoint}" +
            $"?response_type=code" +
            $"&client_id={Uri.EscapeDataString(ClientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
            $"&scope={Uri.EscapeDataString(Scopes)}" +
            $"&state={state}" +
            $"&code_challenge={codeChallenge}" +
            $"&code_challenge_method=S256";

        using var listener = new HttpListener();
        listener.Prefixes.Add(ListenerPrefix);
        listener.Start();

        Process.Start(new ProcessStartInfo { FileName = authUrl, UseShellExecute = true });

        var context = await listener.GetContextAsync();
        var query = context.Request.QueryString;
        var code = query["code"];
        var returnedState = query["state"];

        var html = "<html><body style='background:#121417;color:#22C55E;font-family:sans-serif;text-align:center;padding-top:80px;'><h2>VoidCast Connected to Twitch!</h2><p style='color:#9CA3AF;'>You can close this tab and return to VoidCast.</p></body></html>";
        var buffer = Encoding.UTF8.GetBytes(html);
        context.Response.ContentLength64 = buffer.Length;
        context.Response.ContentType = "text/html";
        await context.Response.OutputStream.WriteAsync(buffer);
        context.Response.OutputStream.Close();
        listener.Stop();

        if (string.IsNullOrEmpty(code) || returnedState != state)
            return null;

        var tokenReq = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["code"] = code,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = codeVerifier
        });

        var tokenRes = await Http.PostAsync(TokenEndpoint, tokenReq);
        var tokenJson = await tokenRes.Content.ReadAsStringAsync();
        if (!tokenRes.IsSuccessStatusCode)
            throw new Exception($"Twitch token exchange failed: {tokenJson}");

        using var tokenDoc = JsonDocument.Parse(tokenJson);
        var accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString() ?? "";
        var refreshToken = tokenDoc.RootElement.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? "" : "";

        var userReq = new HttpRequestMessage(HttpMethod.Get, UsersEndpoint);
        userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        userReq.Headers.Add("Client-Id", ClientId);

        var userRes = await Http.SendAsync(userReq);
        var userJson = await userRes.Content.ReadAsStringAsync();
        using var userDoc = JsonDocument.Parse(userJson);

        var userData = userDoc.RootElement.GetProperty("data")[0];
        return new TwitchUserInfo
        {
            UserId = userData.GetProperty("id").GetString() ?? "",
            DisplayName = userData.GetProperty("display_name").GetString() ?? "",
            AccessToken = accessToken,
            RefreshToken = refreshToken
        };
    }

    public async Task<(string accessToken, string refreshToken)?> RefreshTokenAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return null;

        var req = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        });

        var res = await Http.PostAsync(TokenEndpoint, req);
        if (!res.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var newAccess = doc.RootElement.GetProperty("access_token").GetString() ?? "";
        var newRefresh = doc.RootElement.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? refreshToken : refreshToken;
        return (newAccess, newRefresh);
    }

    public async Task<(bool success, string updatedAccessToken, string updatedRefreshToken)> UpdateStreamInfoWithRefreshAsync(
        string accessToken, string refreshToken, string broadcasterId, string title, string gameName)
    {
        var result = await TryUpdateStreamInfoAsync(accessToken, broadcasterId, title, gameName);
        if (result.success)
            return (true, accessToken, refreshToken);

        if (result.statusCode == HttpStatusCode.Unauthorized && !string.IsNullOrWhiteSpace(refreshToken))
        {
            var refreshed = await RefreshTokenAsync(refreshToken);
            if (refreshed is not null)
            {
                var retry = await TryUpdateStreamInfoAsync(refreshed.Value.accessToken, broadcasterId, title, gameName);
                return (retry.success, refreshed.Value.accessToken, refreshed.Value.refreshToken);
            }
        }

        return (false, accessToken, refreshToken);
    }

    private async Task<(bool success, HttpStatusCode statusCode)> TryUpdateStreamInfoAsync(
        string accessToken, string broadcasterId, string title, string gameName)
    {
        string? gameId = null;

        if (!string.IsNullOrWhiteSpace(gameName))
        {
            var gameReq = new HttpRequestMessage(HttpMethod.Get, $"{GamesEndpoint}?name={Uri.EscapeDataString(gameName)}");
            gameReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            gameReq.Headers.Add("Client-Id", ClientId);

            var gameRes = await Http.SendAsync(gameReq);
            if (gameRes.StatusCode == HttpStatusCode.Unauthorized)
                return (false, HttpStatusCode.Unauthorized);

            if (gameRes.IsSuccessStatusCode)
            {
                using var gameDoc = JsonDocument.Parse(await gameRes.Content.ReadAsStringAsync());
                var dataArr = gameDoc.RootElement.GetProperty("data");
                if (dataArr.GetArrayLength() > 0)
                {
                    gameId = dataArr[0].GetProperty("id").GetString();
                }
            }
        }

        var payload = new Dictionary<string, object>();
        if (!string.IsNullOrWhiteSpace(title)) payload["title"] = title;
        if (!string.IsNullOrEmpty(gameId)) payload["game_id"] = gameId;

        var patchReq = new HttpRequestMessage(HttpMethod.Patch, $"{ChannelsEndpoint}?broadcaster_id={broadcasterId}");
        patchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        patchReq.Headers.Add("Client-Id", ClientId);
        patchReq.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        var patchRes = await Http.SendAsync(patchReq);
        return (patchRes.IsSuccessStatusCode, patchRes.StatusCode);
    }

    private static string GenerateCodeVerifier() => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    private static string GenerateCodeChallenge(string verifier) => Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static string Base64UrlEncode(byte[] input) => Convert.ToBase64String(input).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
