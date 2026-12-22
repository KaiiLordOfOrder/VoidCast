using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamerHub.Data;
using StreamerHub.Models;
using StreamerHub.Services;

namespace StreamerHub.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly LocalDatabase _db = new();
    private readonly TwitchAuthService _twitchAuth = new();
    private readonly YouTubeAuthService _youtubeAuth = new();

    public ObservableCollection<StreamPreset> Presets { get; } = new();

    // --- Navigation State ---
    [ObservableProperty] private bool _isDashboardTab = true;
    [ObservableProperty] private bool _isContentTab;
    [ObservableProperty] private bool _isBrandingTab;
    [ObservableProperty] private bool _isAccountsTab;

    // --- Preset Editor State ---
    [ObservableProperty] private int _editingId;
    [ObservableProperty] private string _presetName = "";
    [ObservableProperty] private string _streamTitle = "";
    [ObservableProperty] private string _gameCategory = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _thumbnailPath = "";
    [ObservableProperty] private Bitmap? _thumbnailPreview;
    [ObservableProperty] private string _statusMessage = "Ready — VoidCast local SQLite connected.";
    [ObservableProperty] private StreamPreset? _selectedPreset;

    // --- Twitch & YouTube UI State ---
    [ObservableProperty] private bool _isTwitchConnected;
    [ObservableProperty] private string _twitchStatusTitle = "Offline — Not Connected";
    [ObservableProperty] private string _twitchStatusSubtitle = "Click Accounts to link Twitch";
    [ObservableProperty] private string _twitchButtonText = "Connect Twitch Account";

    [ObservableProperty] private bool _isYoutubeConnected;
    [ObservableProperty] private string _youtubeStatusTitle = "Offline — Not Connected";
    [ObservableProperty] private string _youtubeStatusSubtitle = "Click Accounts to link YouTube";
    [ObservableProperty] private string _youtubeButtonText = "Connect YouTube Account";

    [ObservableProperty] private string _kickUsername = "";
    [ObservableProperty] private string _geminiApiKey = "";

    private string _twitchAccessToken = "";
    private string _twitchRefreshToken = "";
    private string _twitchUserId = "";
    private string _twitchDisplayName = "";

    private string _youtubeAccessToken = "";
    private string _youtubeRefreshToken = "";
    private string _youtubeChannelTitle = "";

    public MainWindowViewModel()
    {
        LoadPresets();
        LoadSettings();
        InitializeUpdater();
    }

    private void LoadSettings()
    {
        _twitchAccessToken = _db.GetSetting("TwitchAccessToken");
        _twitchRefreshToken = _db.GetSetting("TwitchRefreshToken");
        _twitchUserId = _db.GetSetting("TwitchUserId");
        _twitchDisplayName = _db.GetSetting("TwitchDisplayName");

        _youtubeAccessToken = _db.GetSetting("YoutubeAccessToken");
        _youtubeRefreshToken = _db.GetSetting("YoutubeRefreshToken");
        _youtubeChannelTitle = _db.GetSetting("YoutubeChannelTitle");

        UpdateAccountUiState();

        KickUsername = _db.GetSetting("KickUsername");
        GeminiApiKey = _db.GetSetting("GeminiApiKey");
    }

    private void UpdateAccountUiState()
    {
        IsTwitchConnected = !string.IsNullOrEmpty(_twitchAccessToken) && !string.IsNullOrEmpty(_twitchUserId);
        TwitchStatusTitle = IsTwitchConnected ? $"Connected: {_twitchDisplayName}" : "Offline — Not Connected";
        TwitchStatusSubtitle = IsTwitchConnected ? "Auto-refresh active" : "Click Accounts to link Twitch";
        TwitchButtonText = IsTwitchConnected ? $"Disconnect Twitch ({_twitchDisplayName})" : "Connect Twitch Account";

        IsYoutubeConnected = !string.IsNullOrEmpty(_youtubeAccessToken);
        YoutubeStatusTitle = IsYoutubeConnected ? $"Connected: {_youtubeChannelTitle}" : "Offline — Not Connected";
        YoutubeStatusSubtitle = IsYoutubeConnected ? "Auto-refresh active" : "Click Accounts to link YouTube";
        YoutubeButtonText = IsYoutubeConnected ? $"Disconnect YouTube ({_youtubeChannelTitle})" : "Connect YouTube Account";
    }
    [RelayCommand]
    private async Task ToggleTwitchConnectionAsync()
    {
        if (IsTwitchConnected)
        {
            _twitchAccessToken = _twitchRefreshToken = _twitchUserId = _twitchDisplayName = "";
            _db.SaveSetting("TwitchAccessToken", "");
            _db.SaveSetting("TwitchRefreshToken", "");
            _db.SaveSetting("TwitchUserId", "");
            _db.SaveSetting("TwitchDisplayName", "");
            UpdateAccountUiState();
            StatusMessage = "Disconnected Twitch account.";
            return;
        }

        try
        {
            StatusMessage = "Opening browser to authorize VoidCast on Twitch...";
            var user = await _twitchAuth.LoginAsync();
            if (user is null) { StatusMessage = "Twitch login cancelled."; return; }

            _twitchAccessToken = user.AccessToken;
            _twitchRefreshToken = user.RefreshToken;
            _twitchUserId = user.UserId;
            _twitchDisplayName = user.DisplayName;

            _db.SaveSetting("TwitchAccessToken", user.AccessToken);
            _db.SaveSetting("TwitchRefreshToken", user.RefreshToken);
            _db.SaveSetting("TwitchUserId", user.UserId);
            _db.SaveSetting("TwitchDisplayName", user.DisplayName);

            UpdateAccountUiState();
            StatusMessage = $"Successfully linked Twitch: {user.DisplayName}!";
        }
        catch (Exception ex) { StatusMessage = $"Twitch Login Error: {ex.Message}"; }
    }

    [RelayCommand]
    private async Task ToggleYoutubeConnectionAsync()
    {
        if (IsYoutubeConnected)
        {
            _youtubeAccessToken = _youtubeRefreshToken = _youtubeChannelTitle = "";
            _db.SaveSetting("YoutubeAccessToken", "");
            _db.SaveSetting("YoutubeRefreshToken", "");
            _db.SaveSetting("YoutubeChannelTitle", "");
            UpdateAccountUiState();
            StatusMessage = "Disconnected YouTube account.";
            return;
        }

        try
        {
            StatusMessage = "Opening browser to authorize VoidCast on YouTube...";
            var yt = await _youtubeAuth.LoginAsync();
            if (yt is null) { StatusMessage = "YouTube login cancelled."; return; }

            _youtubeAccessToken = yt.AccessToken;
            _youtubeRefreshToken = yt.RefreshToken;
            _youtubeChannelTitle = yt.ChannelTitle;

            _db.SaveSetting("YoutubeAccessToken", yt.AccessToken);
            _db.SaveSetting("YoutubeRefreshToken", yt.RefreshToken);
            _db.SaveSetting("YoutubeChannelTitle", yt.ChannelTitle);

            UpdateAccountUiState();
            StatusMessage = $"Successfully linked YouTube: {yt.ChannelTitle}!";
        }
        catch (Exception ex) { StatusMessage = $"YouTube Login Error: {ex.Message}"; }
    }

    [RelayCommand]
    private void SwitchTab(string tabName)
    {
        IsDashboardTab = tabName == "Dashboard";
        IsContentTab = tabName == "Content";
        IsBrandingTab = tabName == "Branding";
        IsAccountsTab = tabName == "Accounts";
        StatusMessage = $"Switched to {tabName} view.";
    }

    [RelayCommand]
    private void SaveAccountSettings()
    {
        _db.SaveSetting("KickUsername", KickUsername.Trim());
        _db.SaveSetting("GeminiApiKey", GeminiApiKey.Trim());
        StatusMessage = "Saved settings locally in SQLite.";
    }

    partial void OnThumbnailPathChanged(string value)
    {
        ThumbnailPreview?.Dispose();
        ThumbnailPreview = null;

        if (!string.IsNullOrWhiteSpace(value) && File.Exists(value))
        {
            try
            {
                using var stream = File.OpenRead(value);
                ThumbnailPreview = new Bitmap(stream);
            }
            catch { StatusMessage = "Could not load image preview."; }
        }
    }

    partial void OnSelectedPresetChanged(StreamPreset? value)
    {
        if (value is null) return;
        EditingId = value.Id;
        PresetName = value.PresetName;
        StreamTitle = value.StreamTitle;
        GameCategory = value.GameCategory;
        Description = value.Description;
        ThumbnailPath = value.ThumbnailPath;
        StatusMessage = $"Loaded preset: {value.PresetName}";
    }

    private void LoadPresets()
    {
        Presets.Clear();
        foreach (var item in _db.GetAllPresets()) Presets.Add(item);
    }

    [RelayCommand]
    private void NewPreset()
    {
        SelectedPreset = null;
        EditingId = 0;
        PresetName = StreamTitle = GameCategory = Description = ThumbnailPath = "";
        StatusMessage = "Creating new preset...";
    }

    [RelayCommand]
    private void ClearThumbnail()
    {
        ThumbnailPath = "";
        StatusMessage = "Thumbnail cleared.";
    }

    [RelayCommand]
    private void SavePreset()
    {
        if (string.IsNullOrWhiteSpace(PresetName) || string.IsNullOrWhiteSpace(StreamTitle))
        {
            StatusMessage = "Please enter at least a Preset Name and Stream Title.";
            return;
        }

        _db.SavePreset(new StreamPreset
        {
            Id = EditingId,
            PresetName = PresetName.Trim(),
            StreamTitle = StreamTitle.Trim(),
            GameCategory = GameCategory.Trim(),
            Description = Description.Trim(),
            ThumbnailPath = ThumbnailPath.Trim()
        });

        LoadPresets();
        StatusMessage = $"Saved '{PresetName}' to local SQLite.";
    }

    [RelayCommand]
    private void DeletePreset()
    {
        if (EditingId == 0) return;
        _db.DeletePreset(EditingId);
        NewPreset();
        LoadPresets();
        StatusMessage = "Preset deleted.";
    }

    [RelayCommand]
    private async Task PushLiveAsync()
    {
        if (!IsTwitchConnected && !IsYoutubeConnected)
        {
            StatusMessage = "Connect Twitch or YouTube in the Accounts tab first.";
            return;
        }

        var results = new List<string>();

        try
        {
            StatusMessage = "Pushing stream details live...";

            if (IsTwitchConnected)
            {
                var twRes = await _twitchAuth.UpdateStreamInfoWithRefreshAsync(
                    _twitchAccessToken, _twitchRefreshToken, _twitchUserId, StreamTitle, GameCategory);

                if (twRes.updatedAccessToken != _twitchAccessToken || twRes.updatedRefreshToken != _twitchRefreshToken)
                {
                    _twitchAccessToken = twRes.updatedAccessToken;
                    _twitchRefreshToken = twRes.updatedRefreshToken;
                    _db.SaveSetting("TwitchAccessToken", _twitchAccessToken);
                    _db.SaveSetting("TwitchRefreshToken", _twitchRefreshToken);
                }

                results.Add(twRes.success ? "Twitch: Updated!" : "Twitch: Failed");
            }

            if (IsYoutubeConnected)
            {
                var ytRes = await _youtubeAuth.UpdateActiveBroadcastWithRefreshAsync(
                    _youtubeAccessToken, _youtubeRefreshToken, StreamTitle, Description, ThumbnailPath);

                if (ytRes.updatedAccessToken != _youtubeAccessToken)
                {
                    _youtubeAccessToken = ytRes.updatedAccessToken;
                    _db.SaveSetting("YoutubeAccessToken", _youtubeAccessToken);
                }

                results.Add($"YouTube: {ytRes.message}");
            }

            StatusMessage = string.Join("  |  ", results);
        }
        catch (Exception ex) { StatusMessage = $"Push Live Error: {ex.Message}"; }
    }
}
