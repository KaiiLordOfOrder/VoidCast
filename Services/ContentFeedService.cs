using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using StreamerHub.Models;

namespace StreamerHub.Services;

public class ContentFeedService
{
    private static readonly string HttpsPrefix = string.Concat("http", "s", "://");
    private static readonly string TwitchApi = string.Join(".", "api", "twitch", "tv");
    private static readonly string GoogleApi = string.Join(".", "www", "googleapis", "com");

    private static readonly string TwitchVideosUrl = $"{HttpsPrefix}{TwitchApi}/helix/videos";
    private static readonly string YtChannelsUrl = $"{HttpsPrefix}{GoogleApi}/youtube/v3/channels";
    private static readonly string YtPlaylistItemsUrl = $"{HttpsPrefix}{GoogleApi}/youtube/v3/playlistItems";
    private static readonly string YtVideosUrl = $"{HttpsPrefix}{GoogleApi}/youtube/v3/videos";

    private static readonly HttpClient Http = new();

    public async Task<(List<ContentItem> items, string newAccessToken, string newRefreshToken)> GetTwitchVodsAsync(
        TwitchAuthService auth, string accessToken, string refreshToken, string userId)
    {
        var items = new List<ContentItem>();
        var activeToken = accessToken;
        var activeRefresh = refreshToken;

        if (string.IsNullOrWhiteSpace(activeToken) || string.IsNullOrWhiteSpace(userId))
            return (items, activeToken, activeRefresh);

        var res = await SendTwitchVideosRequestAsync(activeToken, userId);

        if (res.StatusCode == HttpStatusCode.Unauthorized && !string.IsNullOrWhiteSpace(activeRefresh))
        {
            var renewed = await auth.RefreshTokenAsync(activeRefresh);
            if (renewed is not null)
            {
                activeToken = renewed.Value.accessToken;
                activeRefresh = renewed.Value.refreshToken;
                res = await SendTwitchVideosRequestAsync(activeToken, userId);
            }
        }

        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new Exception($"Twitch VODs error ({res.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        foreach (var v in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var views = v.TryGetProperty("view_count", out var vc) ? vc.GetInt64() : 0;
            var createdStr = v.GetProperty("created_at").GetString();
            DateTime.TryParse(createdStr, out var created);

            var rawThumb = v.TryGetProperty("thumbnail_url", out var th) ? th.GetString() ?? "" : "";
            var thumbUrl = rawThumb.Replace("%{width}", "640").Replace("%{height}", "360");

            items.Add(new ContentItem
            {
                VideoId = v.GetProperty("id").GetString() ?? "",
                Platform = "Twitch",
                BadgeColor = "#9146FF",
                Title = v.GetProperty("title").GetString() ?? "(Untitled VOD)",
                Description = v.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                ThumbnailUrl = thumbUrl,
                ViewCountText = $"{views:N0} views",
                LikeCountText = "N/A (Twitch VOD)",
                CommentCountText = "Chat Replay",
                DurationOrType = v.TryGetProperty("duration", out var dur) ? dur.GetString() ?? "VOD" : "VOD",
                PublishedAt = created,
                PublishedDateText = created.ToString("dd MMM yyyy"),
                Url = v.GetProperty("url").GetString() ?? ""
            });
        }

        return (items, activeToken, activeRefresh);
    }

    private static Task<HttpResponseMessage> SendTwitchVideosRequestAsync(string token, string userId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"{TwitchVideosUrl}?user_id={userId}&first=20");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("Client-Id", TwitchAuthService.ClientId);
        return Http.SendAsync(req);
    }

    public async Task<(List<ContentItem> items, string newAccessToken)> GetYouTubeVideosAsync(
        YouTubeAuthService auth, string accessToken, string refreshToken)
    {
        var items = new List<ContentItem>();
        var activeToken = accessToken;

        if (string.IsNullOrWhiteSpace(activeToken))
            return (items, activeToken);

        var chReq = new HttpRequestMessage(HttpMethod.Get, $"{YtChannelsUrl}?part=contentDetails&mine=true");
        chReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
        var chRes = await Http.SendAsync(chReq);

        if (chRes.StatusCode == HttpStatusCode.Unauthorized && !string.IsNullOrWhiteSpace(refreshToken))
        {
            var renewed = await auth.RefreshTokenAsync(refreshToken);
            if (!string.IsNullOrEmpty(renewed))
            {
                activeToken = renewed;
                chReq = new HttpRequestMessage(HttpMethod.Get, $"{YtChannelsUrl}?part=contentDetails&mine=true");
                chReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
                chRes = await Http.SendAsync(chReq);
            }
        }

        var chJson = await chRes.Content.ReadAsStringAsync();
        if (!chRes.IsSuccessStatusCode)
            throw new Exception($"YouTube channel error ({chRes.StatusCode}): {chJson}");

        string uploadsPlaylistId = "";
        using (var chDoc = JsonDocument.Parse(chJson))
        {
            var chItems = chDoc.RootElement.GetProperty("items");
            if (chItems.GetArrayLength() > 0)
            {
                uploadsPlaylistId = chItems[0]
                    .GetProperty("contentDetails")
                    .GetProperty("relatedPlaylists")
                    .GetProperty("uploads")
                    .GetString() ?? "";
            }
        }

        if (string.IsNullOrEmpty(uploadsPlaylistId))
            return (items, activeToken);

        var plReq = new HttpRequestMessage(HttpMethod.Get, $"{YtPlaylistItemsUrl}?part=snippet&playlistId={uploadsPlaylistId}&maxResults=20");
        plReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
        var plRes = await Http.SendAsync(plReq);
        if (!plRes.IsSuccessStatusCode) return (items, activeToken);

        var videoIds = new List<string>();
        using (var plDoc = JsonDocument.Parse(await plRes.Content.ReadAsStringAsync()))
        {
            foreach (var item in plDoc.RootElement.GetProperty("items").EnumerateArray())
            {
                var vid = item.GetProperty("snippet").GetProperty("resourceId").GetProperty("videoId").GetString();
                if (!string.IsNullOrEmpty(vid)) videoIds.Add(vid);
            }
        }

        if (videoIds.Count == 0) return (items, activeToken);

        var detailsReq = new HttpRequestMessage(HttpMethod.Get, $"{YtVideosUrl}?part=snippet,statistics,contentDetails&id={string.Join(",", videoIds)}");
        detailsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", activeToken);
        var detailsRes = await Http.SendAsync(detailsReq);
        if (!detailsRes.IsSuccessStatusCode) return (items, activeToken);

        var watchBase = $"{HttpsPrefix}{string.Join(".", "www", "youtube", "com")}/watch?v=";

        using var detailsDoc = JsonDocument.Parse(await detailsRes.Content.ReadAsStringAsync());
        foreach (var v in detailsDoc.RootElement.GetProperty("items").EnumerateArray())
        {
            var id = v.GetProperty("id").GetString() ?? "";
            var snippet = v.GetProperty("snippet");
            var stats = v.GetProperty("statistics");

            long.TryParse(stats.TryGetProperty("viewCount", out var vc) ? vc.GetString() ?? "0" : "0", out var views);
            long.TryParse(stats.TryGetProperty("likeCount", out var lc) ? lc.GetString() ?? "0" : "0", out var likes);
            long.TryParse(stats.TryGetProperty("commentCount", out var cc) ? cc.GetString() ?? "0" : "0", out var comments);

            var pubStr = snippet.GetProperty("publishedAt").GetString();
            DateTime.TryParse(pubStr, out var pubDate);

            string thumbUrl = "";
            if (snippet.TryGetProperty("thumbnails", out var thumbs))
            {
                if (thumbs.TryGetProperty("medium", out var med))
                    thumbUrl = med.GetProperty("url").GetString() ?? "";
                else if (thumbs.TryGetProperty("default", out var def))
                    thumbUrl = def.GetProperty("url").GetString() ?? "";
            }

            items.Add(new ContentItem
            {
                VideoId = id,
                Platform = "YouTube",
                BadgeColor = "#FF4E45",
                Title = snippet.GetProperty("title").GetString() ?? "(Untitled Video)",
                Description = snippet.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                ThumbnailUrl = thumbUrl,
                ViewCountText = $"{views:N0} views",
                LikeCountText = $"{likes:N0} likes",
                CommentCountText = $"{comments:N0} comments",
                DurationOrType = "YouTube",
                PublishedAt = pubDate,
                PublishedDateText = pubDate.ToString("dd MMM yyyy"),
                Url = $"{watchBase}{id}"
            });
        }

        return (items, activeToken);
    }

    public async Task<Bitmap?> DownloadThumbnailAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            using var ms = new MemoryStream(bytes);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }
}
