using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using DiceChaosDisplay.Services;

namespace DiceChaosDisplay.Views;

public partial class UpdateDialog : Window
{
    private readonly GitHubUpdateService _updateService;
    private readonly Action<bool>? _onIncludeBetaChanged;
    private CancellationTokenSource? _cts;
    private GitHubReleaseInfo? _currentRelease;
    private bool _isDownloading;

    public StagedUpdateInfo? ReadyStagedUpdate { get; private set; }
    public string? SkippedVersionTag { get; private set; }
    public UpdateCheckResult? LastCheckResult { get; private set; }

    public UpdateDialog(
        bool includePrereleases,
        GitHubReleaseInfo? preloadedRelease = null,
        Action<bool>? onIncludeBetaChanged = null,
        GitHubUpdateService? customService = null)
    {
        InitializeComponent();

        _updateService = customService ?? new GitHubUpdateService();
        _onIncludeBetaChanged = onIncludeBetaChanged;
        IncludeBetaCheckBox.IsChecked = includePrereleases;

        var currentVer = GitHubUpdateService.GetCurrentAppVersion();
        VersionSummaryText.Text = $"Installed version: {currentVer.ToTagString()}";

        if (preloadedRelease is not null)
        {
            ApplyCheckResult(new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, currentVer, preloadedRelease));
        }
        else
        {
            ReleaseNotesBox.Text = "Contacting GitHub Releases (dicechaos/DiceChaosDisplay)...";
            Loaded += async (_, _) => await RunCheckAsync();
        }
    }

    private async Task RunCheckAsync()
    {
        if (_isDownloading) return;

        CancelActiveWork();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        SetCheckingUiState();
        bool includeBeta = IncludeBetaCheckBox.IsChecked == true;

        try
        {
            var res = await _updateService.CheckForUpdateAsync(includeBeta, ct: ct);
            if (!ct.IsCancellationRequested)
            {
                ApplyCheckResult(res);
            }
        }
        catch (OperationCanceledException)
        {
            // Dialog closed or re-check triggered
        }
    }

    private void SetCheckingUiState()
    {
        HeadlineText.Text = "Checking GitHub for updates...";
        BetaBadge.Visibility = Visibility.Collapsed;
        PackageMetaText.Text = "";
        InstallButton.Visibility = Visibility.Collapsed;
        SkipVersionButton.Visibility = Visibility.Collapsed;
        RecheckButton.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStageText.Text = "Querying GitHub Releases...";
        ProgressDetailText.Text = "";
        DownloadProgressBar.IsIndeterminate = true;
    }

    private void ApplyCheckResult(UpdateCheckResult result)
    {
        LastCheckResult = result;
        _currentRelease = result.AvailableRelease;
        RecheckButton.IsEnabled = true;
        ProgressPanel.Visibility = Visibility.Collapsed;
        DownloadProgressBar.IsIndeterminate = false;

        switch (result.Status)
        {
            case UpdateCheckStatus.UpdateAvailable when result.AvailableRelease is { } rel:
                HeadlineText.Text = rel.IsPrerelease
                    ? $"New Beta Update Available — {rel.TagName}"
                    : $"Update Available — {rel.TagName}";
                BetaBadge.Visibility = rel.IsPrerelease ? Visibility.Visible : Visibility.Collapsed;
                VersionSummaryText.Text =
                    $"Installed: {result.CurrentVersion.ToTagString()}  →  Latest: {rel.TagName}" +
                    (rel.PublishedAtUtc is { } dt ? $"  •  Published {dt.ToLocalTime():MMM d, yyyy}" : "");

                bool hasChecksum = !string.IsNullOrWhiteSpace(rel.ChecksumsAssetUrl) || !string.IsNullOrWhiteSpace(rel.NativeSha256Digest);
                PackageMetaText.Text = rel.CanAutoInstall
                    ? $"{rel.FormattedAssetSize}{(hasChecksum ? " · SHA-256 Verified" : "")}"
                    : "Manual download on GitHub";

                ReleaseNotesBox.Text = string.IsNullOrWhiteSpace(rel.Body)
                    ? $"Release {rel.Name} is ready to download and install."
                    : rel.Body.Trim();

                InstallButton.Visibility = rel.CanAutoInstall ? Visibility.Visible : Visibility.Collapsed;
                InstallButton.IsEnabled = true;
                InstallButton.Content = "⬇ Download & Install Update";
                SkipVersionButton.Visibility = Visibility.Visible;
                break;

            case UpdateCheckStatus.UpToDate:
                HeadlineText.Text = "You're up to date!";
                BetaBadge.Visibility = Visibility.Collapsed;
                VersionSummaryText.Text = $"Installed version: {result.CurrentVersion.ToTagString()} (latest available)";
                PackageMetaText.Text = "";
                ReleaseNotesBox.Text = result.AvailableRelease is { } latest && !string.IsNullOrWhiteSpace(latest.Body)
                    ? $"Latest release ({latest.TagName}):\n\n{latest.Body.Trim()}"
                    : "You already have the newest version of Dice Chaos Display installed.";
                InstallButton.Visibility = Visibility.Collapsed;
                SkipVersionButton.Visibility = Visibility.Collapsed;
                break;

            default:
                HeadlineText.Text = "Could not check for updates";
                BetaBadge.Visibility = Visibility.Collapsed;
                VersionSummaryText.Text = $"Installed version: {result.CurrentVersion.ToTagString()}";
                PackageMetaText.Text = "";
                ReleaseNotesBox.Text =
                    $"{result.ErrorMessage ?? "Unknown network error."}\n\n" +
                    "Dice Chaos Display works 100% offline. You can retry when connected or click 'Open on GitHub' to check manually.";
                InstallButton.Visibility = Visibility.Collapsed;
                SkipVersionButton.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_isDownloading)
        {
            CancelActiveWork();
            return;
        }

        if (_currentRelease is null || !_currentRelease.CanAutoInstall)
            return;

        _isDownloading = true;
        CancelActiveWork();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        RecheckButton.IsEnabled = false;
        IncludeBetaCheckBox.IsEnabled = false;
        SkipVersionButton.Visibility = Visibility.Collapsed;
        InstallButton.Content = "✕ Cancel Download";
        CloseButton.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = false;
        DownloadProgressBar.Value = 0;

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            ProgressStageText.Text = p.Stage;
            if (p.Stage.StartsWith("Downloading", StringComparison.Ordinal))
            {
                DownloadProgressBar.IsIndeterminate = p.TotalBytes <= 0;
                DownloadProgressBar.Value = p.Fraction * 100.0;
                string recMb = $"{p.BytesReceived / (1024.0 * 1024.0):0.0} MB";
                ProgressDetailText.Text = p.TotalBytes > 0
                    ? $"{recMb} / {p.TotalBytes / (1024.0 * 1024.0):0.0} MB ({p.Fraction * 100.0:0}%)"
                    : recMb;
            }
            else
            {
                DownloadProgressBar.IsIndeterminate = true;
                ProgressDetailText.Text = "";
            }
        });

        try
        {
            var staged = await _updateService.DownloadAndStageUpdateAsync(_currentRelease, progress, ct: ct);
            ReadyStagedUpdate = staged;
            _isDownloading = false;
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            _isDownloading = false;
            RestoreAfterDownloadStopped("Download canceled.");
        }
        catch (Exception ex)
        {
            _isDownloading = false;
            RestoreAfterDownloadStopped($"Update download failed:\n{ex.Message}");
            MessageBox.Show(
                this,
                $"Could not download or verify the update:\n\n{ex.Message}",
                "Update Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void RestoreAfterDownloadStopped(string statusLine)
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        DownloadProgressBar.IsIndeterminate = false;
        RecheckButton.IsEnabled = true;
        IncludeBetaCheckBox.IsEnabled = true;
        CloseButton.IsEnabled = true;
        InstallButton.Content = "⬇ Download & Install Update";
        SkipVersionButton.Visibility = _currentRelease is not null ? Visibility.Visible : Visibility.Collapsed;
        PackageMetaText.Text = statusLine;
    }

    private async void IncludeBetaCheckBox_Click(object sender, RoutedEventArgs e)
    {
        bool includeBeta = IncludeBetaCheckBox.IsChecked == true;
        _onIncludeBetaChanged?.Invoke(includeBeta);
        await RunCheckAsync();
    }

    private async void Recheck_Click(object sender, RoutedEventArgs e)
    {
        await RunCheckAsync();
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        string url = _currentRelease?.HtmlUrl ?? GitHubUpdateService.ReleasesPageUrl;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private void SkipVersion_Click(object sender, RoutedEventArgs e)
    {
        if (_currentRelease is not null)
        {
            SkippedVersionTag = _currentRelease.TagName;
        }
        DialogResult = false;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        CancelActiveWork();
        _updateService.Dispose();
    }

    private void CancelActiveWork()
    {
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = null;
    }
}
