using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace StreamerHub.Services;

public class YouTubeUserInfo
{
    public string ChannelId { get; set; } = string.Empty;
    public string ChannelTitle { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
}

public class YouTubeAuthService
{
    public const string ClientId = AppSecrets.GoogleClientId;
    public const string ClientSecret = AppSecrets.GoogleClientSecret;

    private static readonly string HttpsPrefix = string.Concat("http", "s", "://");
    private static readonly string HttpPrefix = string.Concat("http", "://");
    private static readonly string LocalHost = string.Concat("local", "host", ":8081");
    private static readonly string AccountsDomain = string.Join(".", "accounts", "google", "com");
    private static readonly string OAuthDomain = string.Join(".", "oauth2", "googleapis", "com");
    private static readonly string ApiDomain = string.Join(".", "www", "googleapis", "com");

    private static readonly string RedirectUri = $"{HttpPrefix}{LocalHost}/callback";
    private static readonly string ListenerPrefix = $"{HttpPrefix}{LocalHost}/callback/";
    private static readonly string AuthEndpoint = $"{HttpsPrefix}{AccountsDomain}/o/oauth2/v2/auth";
    private static readonly string TokenEndpoint = $"{HttpsPrefix}{OAuthDomain}/token";
    private static readonly string ChannelsEndpoint = $"{HttpsPrefix}{ApiDomain}/youtube/v3/channels";
    private static readonly string BroadcastsEndpoint = $"{HttpsPrefix}{ApiDomain}/youtube/v3/liveBroadcasts";
    private static readonly string VideosEndpoint = $"{HttpsPrefix}{ApiDomain}/youtube/v3/videos";
    private static readonly string ThumbnailsUploadEndpoint = $"{HttpsPrefix}{ApiDomain}/upload/youtube/v3/thumbnails/set";

    private static readonly HttpClient Http = new();

    public async Task<YouTubeUserInfo?> LoginAsync()
    {
        if (string.IsNullOrWhiteSpace(ClientId) || ClientId == "YOUR_GOOGLE_CLIENT_ID_HERE")
            throw new InvalidOperationException("Please paste your Google Client ID in Services/YouTubeAuthService.cs first.");

        var codeVerifier = GenerateCodeVerifier();
        var codeChallenge = GenerateCodeChallenge(codeVerifier);
        var state = Guid.NewGuid().ToString("N");

        var scopeParam = string.Join(" ",
            $"{HttpsPrefix}{ApiDomain}/auth/youtube",
            $"{HttpsPrefix}{ApiDomain}/auth/youtube.force-ssl");

        var authUrl =
            $"{AuthEndpoint}" +
            $"?response_type=code" +
            $"&client_id={Uri.EscapeDataString(ClientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}" +
            $"&scope={Uri.EscapeDataString(scopeParam)}" +
            $"&state={state}" +
            $"&access_type=offline" +
            $"&prompt=consent" +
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

        var html = "<html><body style='background:#121417;color:#FF4E45;font-family:sans-serif;text-align:center;padding-top:80px;'><h2>VoidCast Connected to YouTube!</h2><p style='color:#9CA3AF;'>You can close this tab and return to VoidCast.</p></body></html>";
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
            ["client_secret"] = ClientSecret,
            ["code"] = code,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = codeVerifier
        });

        var tokenRes = await Http.PostAsync(TokenEndpoint, tokenReq);
        var tokenJson = await tokenRes.Content.ReadAsStringAsync();
        if (!tokenRes.IsSuccessStatusCode)
            throw new Exception($"YouTube token exchange failed: {tokenJson}");

        using var tokenDoc = JsonDocument.Parse(tokenJson);
        var accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString() ?? "";
        var refreshToken = tokenDoc.RootElement.TryGetProperty("refresh_token", out var rt) ? rt.GetString() ?? "" : "";

        var chReq = new HttpRequestMessage(HttpMethod.Get, $"{ChannelsEndpoint}?part=snippet&mine=true");
        chReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var chRes = await Http.SendAsync(chReq);
        var chJson = await chRes.Content.ReadAsStringAsync();
        using var chDoc = JsonDocument.Parse(chJson);

        var items = chDoc.RootElement.GetProperty("items");
        if (items.GetArrayLength() == 0)
            throw new Exception("No YouTube channel found on this Google account.");

        var channel = items[0];
        return new YouTubeUserInfo
        {
            ChannelId = channel.GetProperty("id").GetString() ?? "",
            ChannelTitle = channel.GetProperty("snippet").GetProperty("title").GetString() ?? "",
            AccessToken = accessToken,
            RefreshToken = refreshToken
        };
    }
    public async Task<string?> RefreshTokenAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return null;

        var req = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        });

        var res = await Http.PostAsync(TokenEndpoint, req);
        if (!res.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("access_token").GetString();
    }

    public async Task<(string message, string updatedAccessToken)> UpdateActiveBroadcastWithRefreshAsync(
        string accessToken, string refreshToken, string title, string description, string thumbnailPath)
    {
        var activeToken = accessToken;

        var listReq = new HttpRequestMessage(HttpMethod.Get, $"{BroadcastsEndpoint}?part=id,snippet&mine=true&broadcastStatus=all");
        listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);

        var listRes = await Http.SendAsync(listReq);

        if (listRes.StatusCode == HttpStatusCode.Unauthorized && !string.IsNullOrWhiteSpace(refreshToken))
        {
            var renewed = await RefreshTokenAsync(refreshToken);
            if (!string.IsNullOrEmpty(renewed))
            {
                activeToken = renewed;
                listReq = new HttpRequestMessage(HttpMethod.Get, $"{BroadcastsEndpoint}?part=id,snippet&mine=true&broadcastStatus=all");
                listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
                listRes = await Http.SendAsync(listReq);
            }
        }

        var listJson = await listRes.Content.ReadAsStringAsync();
        if (!listRes.IsSuccessStatusCode)
            throw new Exception($"Failed to query YouTube broadcasts: {listJson}");

        using var listDoc = JsonDocument.Parse(listJson);
        var items = listDoc.RootElement.GetProperty("items");
        if (items.GetArrayLength() == 0)
            return ("No active/upcoming YouTube stream found.", activeToken);

        var broadcast = items[0];
        var broadcastId = broadcast.GetProperty("id").GetString() ?? "";
        var categoryId = broadcast.GetProperty("snippet").TryGetProperty("categoryId", out var cat) ? cat.GetString() ?? "20" : "20";

        var updateBody = new
        {
            id = broadcastId,
            snippet = new
            {
                title = string.IsNullOrWhiteSpace(title) ? "Live Stream" : title,
                description = description ?? "",
                categoryId
            }
        };

        var putReq = new HttpRequestMessage(HttpMethod.Put, $"{VideosEndpoint}?part=snippet");
        putReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
        putReq.Content = new StringContent(JsonSerializer.Serialize(updateBody), Encoding.UTF8, "application/json");

        var putRes = await Http.SendAsync(putReq);
        if (!putRes.IsSuccessStatusCode)
            throw new Exception($"YouTube title/description update failed: {await putRes.Content.ReadAsStringAsync()}");

        if (!string.IsNullOrWhiteSpace(thumbnailPath) && File.Exists(thumbnailPath))
        {
            var ext = Path.GetExtension(thumbnailPath).ToLowerInvariant();
            var mime = ext == ".png" ? "image/png" : "image/jpeg";

            using var fileStream = File.OpenRead(thumbnailPath);
            var thumbReq = new HttpRequestMessage(HttpMethod.Post, $"{ThumbnailsUploadEndpoint}?videoId={broadcastId}&uploadType=media");
            thumbReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
            thumbReq.Content = new StreamContent(fileStream);
            thumbReq.Content.Headers.ContentType = new MediaTypeHeaderValue(mime);

            var thumbRes = await Http.SendAsync(thumbReq);
            if (!thumbRes.IsSuccessStatusCode)
                return ($"Updated YouTube title, but thumbnail upload failed ({thumbRes.StatusCode}).", activeToken);

            return ("Updated YouTube title, description & thumbnail!", activeToken);
        }

        return ("Updated YouTube title & description!", activeToken);
    }

    private static string GenerateCodeVerifier() => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    private static string GenerateCodeChallenge(string verifier) => Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static string Base64UrlEncode(byte[] input) => Convert.ToBase64String(input).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
