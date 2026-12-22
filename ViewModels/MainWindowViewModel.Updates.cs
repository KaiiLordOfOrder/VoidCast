using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StreamerHub.Services;
using Velopack;

namespace StreamerHub.ViewModels;

public partial class MainWindowViewModel
{
    private readonly UpdateService _updateService = new();
    private UpdateInfo? _pendingUpdate;

    [ObservableProperty] private string _appVersionText = "Version: 1.0.0-dev";
    [ObservableProperty] private string _updateStatusText = "You are on the latest version.";
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _isCheckingForUpdates;
    [ObservableProperty] private string _updateButtonText = "Check for Updates";

    public void InitializeUpdater()
    {
        AppVersionText = $"Current Version: {_updateService.CurrentVersion}";
        if (!_updateService.IsInstalledApp)
        {
            UpdateStatusText = "Running in development mode (install packaged release to test live updates).";
        }
    }

    [RelayCommand]
    private async Task CheckOrInstallUpdateAsync()
    {
        if (IsCheckingForUpdates) return;

        // If an update was already found, download & restart into it
        if (IsUpdateAvailable && _pendingUpdate is not null)
        {
            try
            {
                IsCheckingForUpdates = true;
                UpdateButtonText = "Downloading...";
                await _updateService.DownloadAndRestartAsync(_pendingUpdate, progress =>
                {
                    UpdateStatusText = $"Downloading update: {progress}%";
                    StatusMessage = $"Downloading VoidCast update ({progress}%)...";
                });
            }
            catch (Exception ex)
            {
                IsCheckingForUpdates = false;
                UpdateButtonText = "Retry Update";
                UpdateStatusText = $"Update failed: {ex.Message}";
            }
            return;
        }

        // Otherwise, check GitHub Releases for a newer version
        if (!_updateService.IsInstalledApp)
        {
            UpdateStatusText = "Dev build detected — package with 'vpk pack' and upload to GitHub Releases to test live updates.";
            StatusMessage = "Updater ready (inactive during 'dotnet run' debug mode).";
            return;
        }

        try
        {
            IsCheckingForUpdates = true;
            UpdateButtonText = "Checking...";
            UpdateStatusText = "Checking GitHub Releases for updates...";

            var update = await _updateService.CheckForUpdatesAsync();
            if (update is null)
            {
                IsUpdateAvailable = false;
                UpdateButtonText = "Check for Updates";
                UpdateStatusText = $"VoidCast is up to date ({_updateService.CurrentVersion}).";
                StatusMessage = "No new updates found.";
            }
            else
            {
                _pendingUpdate = update;
                IsUpdateAvailable = true;
                var newVer = update.TargetFullRelease.Version;
                UpdateButtonText = $"Install v{newVer} & Restart";
                UpdateStatusText = $"New version available: v{newVer}!";
                StatusMessage = $"VoidCast v{newVer} is available to install.";
            }
        }
        catch (Exception ex)
        {
            UpdateButtonText = "Check for Updates";
            UpdateStatusText = $"Could not check for updates: {ex.Message}";
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }
}
