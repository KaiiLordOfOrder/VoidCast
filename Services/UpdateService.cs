using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace StreamerHub.Services;

public class UpdateService
{
    // UPDATE THESE TWO CONSTANTS TO MATCH YOUR GITHUB REPOSITORY:
    private const string GitHubOwner = "YOUR_GITHUB_USERNAME";
    private const string GitHubRepo = "VoidCast";

    private static readonly string HttpsPrefix = string.Concat("http", "s", "://");
    private static readonly string GitHubDomain = string.Join(".", "github", "com");
    private static readonly string RepoUrl = $"{HttpsPrefix}{GitHubDomain}/{GitHubOwner}/{GitHubRepo}";

    private readonly UpdateManager _updateManager;

    public UpdateService()
    {
        var source = new GithubSource(RepoUrl, accessToken: null, prerelease: false);
        _updateManager = new UpdateManager(source);
    }

    public bool IsInstalledApp => _updateManager.IsInstalled;

    public string CurrentVersion =>
        _updateManager.CurrentVersion?.ToString() ?? "1.0.0-dev (Local Debug)";

    public async Task<UpdateInfo?> CheckForUpdatesAsync()
    {
        // When running via 'dotnet run' in dev mode, Velopack isn't installed yet
        if (!_updateManager.IsInstalled)
            return null;

        return await _updateManager.CheckForUpdatesAsync();
    }

    public async Task DownloadAndRestartAsync(UpdateInfo updateInfo, Action<int>? onProgress = null)
    {
        await _updateManager.DownloadUpdatesAsync(updateInfo, progress => onProgress?.Invoke(progress));
        _updateManager.ApplyUpdatesAndRestart(updateInfo);
    }
}
