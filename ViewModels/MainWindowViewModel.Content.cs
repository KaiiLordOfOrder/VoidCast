using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamerHub.Models;
using StreamerHub.Services;

namespace StreamerHub.ViewModels;

public partial class MainWindowViewModel
{
    private readonly ContentFeedService _contentService = new();
    private List<ContentItem> _allContentItems = new();
    private string _activeContentFilter = "All";

    [ObservableProperty] private string _contentSearchQuery = "";
    [ObservableProperty] private ContentItem? _selectedContentStats;

    public ObservableCollection<ContentItem> FilteredContentItems { get; } = new();

    partial void OnContentSearchQueryChanged(string value)
    {
        ApplyContentFilter();
    }

    [RelayCommand]
    private async Task RefreshContentFeedAsync()
    {
        if (!IsTwitchConnected && !IsYoutubeConnected)
        {
            StatusMessage = "Connect Twitch or YouTube in Accounts first to load content.";
            return;
        }

        try
        {
            StatusMessage = "Fetching recent VODs and videos from Twitch & YouTube...";
            var combined = new List<ContentItem>();

            if (IsTwitchConnected)
            {
                var twRes = await _contentService.GetTwitchVodsAsync(
                    _twitchAuth, _twitchAccessToken, _twitchRefreshToken, _twitchUserId);

                if (twRes.newAccessToken != _twitchAccessToken || twRes.newRefreshToken != _twitchRefreshToken)
                {
                    _twitchAccessToken = twRes.newAccessToken;
                    _twitchRefreshToken = twRes.newRefreshToken;
                    _db.SaveSetting("TwitchAccessToken", _twitchAccessToken);
                    _db.SaveSetting("TwitchRefreshToken", _twitchRefreshToken);
                }

                combined.AddRange(twRes.items);
            }

            if (IsYoutubeConnected)
            {
                var ytRes = await _contentService.GetYouTubeVideosAsync(
                    _youtubeAuth, _youtubeAccessToken, _youtubeRefreshToken);

                if (ytRes.newAccessToken != _youtubeAccessToken)
                {
                    _youtubeAccessToken = ytRes.newAccessToken;
                    _db.SaveSetting("YoutubeAccessToken", _youtubeAccessToken);
                }

                combined.AddRange(ytRes.items);
            }

            _allContentItems = combined.OrderByDescending(x => x.PublishedAt).ToList();
            ApplyContentFilter();
            StatusMessage = $"Loaded {_allContentItems.Count} videos/VODs across connected platforms.";

            // Load card thumbnails in the background without freezing UI
            _ = LoadThumbnailsInBackgroundAsync(_allContentItems);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Content Feed Error: {ex.Message}";
        }
    }

    private async Task LoadThumbnailsInBackgroundAsync(List<ContentItem> items)
    {
        foreach (var item in items)
        {
            if (item.ThumbnailBitmap is null && !string.IsNullOrWhiteSpace(item.ThumbnailUrl))
            {
                item.ThumbnailBitmap = await _contentService.DownloadThumbnailAsync(item.ThumbnailUrl);
            }
        }
    }

    [RelayCommand]
    private void FilterContent(string platform)
    {
        _activeContentFilter = platform;
        ApplyContentFilter();
    }

    private void ApplyContentFilter()
    {
        FilteredContentItems.Clear();

        IEnumerable<ContentItem> items = _activeContentFilter == "All"
            ? _allContentItems
            : _allContentItems.Where(x => x.Platform.Equals(_activeContentFilter, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(ContentSearchQuery))
        {
            items = items.Where(x => x.Title.Contains(ContentSearchQuery.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        foreach (var item in items)
        {
            FilteredContentItems.Add(item);
        }
    }

    [RelayCommand]
    private void ViewContentStats(ContentItem? item)
    {
        SelectedContentStats = item;
    }

    [RelayCommand]
    private void CloseContentStats()
    {
        SelectedContentStats = null;
    }

    [RelayCommand]
    private void LoadContentIntoEditor(ContentItem? item)
    {
        if (item is null) return;
        SelectedPreset = null;
        EditingId = 0;
        PresetName = $"{item.Platform} Re-run";
        StreamTitle = item.Title;
        Description = item.Description;
        SelectedContentStats = null;
        SwitchTab("Dashboard");
        StatusMessage = $"Copied '{item.Title}' into editor — ready to save or push live!";
    }

    [RelayCommand]
    private void OpenContentUrl(ContentItem? item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Url)) return;
        Process.Start(new ProcessStartInfo { FileName = item.Url, UseShellExecute = true });
    }
}
