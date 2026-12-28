using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;
using DiceChaosDisplay.Views;
using Xunit;

namespace DiceChaosDisplay.Tests;

[Collection("WpfUi")]
public sealed class GitHubUpdateTests
{
    [Fact]
    public void AppSemVer_ParsesAndComparesStableBetaAndMetadataCorrectly()
    {
        Assert.True(AppSemVer.TryParse("v1.0.0", out var v100));
        Assert.True(AppSemVer.TryParse("1.1.0-beta.1", out var v110b1));
        Assert.True(AppSemVer.TryParse("v1.1.0-beta.2+abcdef", out var v110b2));
        Assert.True(AppSemVer.TryParse("v1.1.0-beta.10", out var v110b10));
        Assert.True(AppSemVer.TryParse("v1.1.0", out var v110));
        Assert.True(AppSemVer.TryParse("1.2.0.0", out var v120));

        Assert.True(v110b1! > v100!);
        Assert.True(v110b2! > v110b1!);
        Assert.True(v110b10! > v110b2!); // Numeric prerelease comparison (10 > 2!)
        Assert.True(v110! > v110b10!);   // Stable outranks prerelease
        Assert.True(v120! > v110!);

        Assert.True(v110b2!.IsPrerelease);
        Assert.False(v110!.IsPrerelease);
        Assert.Equal("v1.1.0-beta.2", v110b2.ToTagString());
        Assert.Equal("v1.2.0", v120!.ToTagString());
    }

    [Fact]
    public async Task GitHubUpdateService_CheckForUpdate_HandlesBetaAndStableChannels_AndFailsGracefullyOffline()
    {
        const string allReleasesJson = """
        [
          {
            "tag_name": "v9.9.9",
            "name": "Draft Release",
            "draft": true,
            "prerelease": false,
            "html_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/tag/v9.9.9",
            "assets": []
          },
          {
            "tag_name": "v1.1.0-beta.2",
            "name": "Dice Chaos Display v1.1.0-beta.2",
            "body": "Wall-aware fog & low-end laptop Eco mode!",
            "draft": false,
            "prerelease": true,
            "html_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/tag/v1.1.0-beta.2",
            "published_at": "2026-12-12T18:00:00Z",
            "assets": [
              {
                "name": "DiceChaosDisplay-v1.1.0-beta.2-win-x64.zip",
                "browser_download_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.2/DiceChaosDisplay-v1.1.0-beta.2-win-x64.zip",
                "size": 104857600
              },
              {
                "name": "SHA256SUMS.txt",
                "browser_download_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.2/SHA256SUMS.txt",
                "size": 120
              }
            ]
          },
          {
            "tag_name": "v1.0.0",
            "name": "Initial Release",
            "draft": false,
            "prerelease": false,
            "html_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/tag/v1.0.0",
            "assets": []
          }
        ]
        """;

        const string latestStableJson = """
        {
          "tag_name": "v1.0.0",
          "name": "Initial Release",
          "draft": false,
          "prerelease": false,
          "html_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/tag/v1.0.0",
          "assets": []
        }
        """;

        using var handler = new MockHttpHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url.Contains("/releases/latest"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(latestStableJson, Encoding.UTF8, "application/json") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(allReleasesJson, Encoding.UTF8, "application/json") };
        });

        using var svc = new GitHubUpdateService(handler);
        var current = new AppSemVer(1, 0, 0);

        // Beta channel ON -> finds v1.1.0-beta.2, ignores draft v9.9.9!
        var betaRes = await svc.CheckForUpdateAsync(includePrereleases: true, currentVersionOverride: current);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, betaRes.Status);
        Assert.NotNull(betaRes.AvailableRelease);
        Assert.Equal("v1.1.0-beta.2", betaRes.AvailableRelease!.TagName);
        Assert.True(betaRes.AvailableRelease.IsPrerelease);
        Assert.True(betaRes.AvailableRelease.CanAutoInstall);
        Assert.Equal("DiceChaosDisplay-v1.1.0-beta.2-win-x64.zip", betaRes.AvailableRelease.AssetName);
        Assert.NotNull(betaRes.AvailableRelease.ChecksumsAssetUrl);

        // Beta channel OFF -> stable v1.0.0 is up-to-date!
        var stableRes = await svc.CheckForUpdateAsync(includePrereleases: false, currentVersionOverride: current);
        Assert.Equal(UpdateCheckStatus.UpToDate, stableRes.Status);

        // Offline failure -> clean Error result, never throws!
        using var offlineHandler = new MockHttpHandler(_ => throw new HttpRequestException("No internet connection"));
        using var offlineSvc = new GitHubUpdateService(offlineHandler);
        var offlineRes = await offlineSvc.CheckForUpdateAsync(includePrereleases: true, currentVersionOverride: current);
        Assert.Equal(UpdateCheckStatus.Error, offlineRes.Status);
        Assert.Contains("Could not reach GitHub", offlineRes.ErrorMessage);

        // Rate-limited 403 -> clean friendly Error!
        using var limitHandler = new MockHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var limitSvc = new GitHubUpdateService(limitHandler);
        var limitRes = await limitSvc.CheckForUpdateAsync(includePrereleases: true, currentVersionOverride: current);
        Assert.Equal(UpdateCheckStatus.Error, limitRes.Status);
        Assert.Contains("rate limit", limitRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GitHubUpdateService_DownloadAndStage_VerifiesSha256_UnwrapsWrapper_RejectsTamperZipSlipAndUntrustedUrl()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"DiceChaosUpdateStage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            // 1. Valid wrapped-folder ZIP + exact SHA256SUMS.txt
            byte[] validZip = CreateZipBytes(new Dictionary<string, string>
            {
                ["DiceChaosDisplay-v1.1.0-win-x64/DiceChaosDisplay.exe"] = "NEW_BINARY_PAYLOAD",
                ["DiceChaosDisplay-v1.1.0-win-x64/DiceChaosDisplay.dll"] = "NEW_DLL_PAYLOAD"
            });
            string validSha = Convert.ToHexString(SHA256.HashData(validZip)).ToLowerInvariant();
            string checksumsTxt = $"{validSha}  DiceChaosDisplay-v1.1.0-win-x64.zip\n";

            string zipUrl = "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0/DiceChaosDisplay-v1.1.0-win-x64.zip";
            string sumUrl = "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0/SHA256SUMS.txt";

            using var okHandler = new MockHttpHandler(req =>
            {
                if (req.RequestUri!.ToString() == sumUrl)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(checksumsTxt) };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validZip) };
            });

            using var svc = new GitHubUpdateService(okHandler);
            var release = new GitHubReleaseInfo(
                "v1.1.0", new AppSemVer(1, 1, 0), "v1.1.0", "Notes", GitHubUpdateService.ReleasesPageUrl,
                false, DateTimeOffset.UtcNow, "DiceChaosDisplay-v1.1.0-win-x64.zip", zipUrl, validZip.Length, sumUrl, null);

            var progressStages = new List<string>();
            var staged = await svc.DownloadAndStageUpdateAsync(
                release,
                new SyncProgress<UpdateDownloadProgress>(p => progressStages.Add(p.Stage)),
                customUpdatesRoot: tempRoot);

            Assert.True(staged.Sha256WasVerified);
            Assert.Equal(validSha, staged.VerifiedSha256);
            Assert.True(File.Exists(Path.Combine(staged.StagedRootDirectory, "DiceChaosDisplay.exe")));
            Assert.Contains(progressStages, s => s.Contains("Verifying SHA-256"));

            // 2. Tampered ZIP -> MUST fail SHA-256 check AND delete corrupt ZIP!
            string badSum = new string('a', 64) + "  DiceChaosDisplay-v1.1.0-win-x64.zip\n";
            using var badHandler = new MockHttpHandler(req =>
            {
                if (req.RequestUri!.ToString() == sumUrl)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(badSum) };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validZip) };
            });
            using var badSvc = new GitHubUpdateService(badHandler);
            string tamperRoot = Path.Combine(tempRoot, "tamper");
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                badSvc.DownloadAndStageUpdateAsync(release, customUpdatesRoot: tamperRoot));
            Assert.False(File.Exists(Path.Combine(tamperRoot, "v1.1.0", "DiceChaosDisplay-v1.1.0-win-x64.zip")));

            // 3. Zip-Slip path traversal archive -> MUST be blocked!
            byte[] zipSlipBytes = CreateZipBytes(new Dictionary<string, string>
            {
                ["../../escaped_evil.dll"] = "PWNED",
                ["DiceChaosDisplay.exe"] = "OK"
            });
            string slipZipPath = Path.Combine(tempRoot, "slip.zip");
            await File.WriteAllBytesAsync(slipZipPath, zipSlipBytes);
            Assert.Throws<InvalidDataException>(() =>
                GitHubUpdateService.ExtractZipSafely(slipZipPath, Path.Combine(tempRoot, "slip_out")));

            // 4. Untrusted download URL -> MUST be rejected!
            var evilRelease = release with { AssetDownloadUrl = "http://evil.example.com/app.zip" };
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.DownloadAndStageUpdateAsync(evilRelease, customUpdatesRoot: tempRoot));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void GitHubUpdateService_ApplyScript_OverwritesAppFilesAndPreservesUserCampaignsEndToEnd()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"DiceChaosApplyE2E_{Guid.NewGuid():N}");
        string installDir = Path.Combine(tempRoot, "Install Folder With Spaces");
        string stagedDir = Path.Combine(tempRoot, "staged");
        string zipPath = Path.Combine(tempRoot, "fake_update.zip");
        string logPath = Path.Combine(tempRoot, "update_error.log");

        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(Path.Combine(installDir, "maps"));
        Directory.CreateDirectory(stagedDir);
        Directory.CreateDirectory(Path.Combine(stagedDir, "sub"));

        try
        {
            // Existing install + user's precious local campaign & map inside the portable folder!
            File.WriteAllText(Path.Combine(installDir, "DiceChaosDisplay.exe"), "OLD_EXE_V1.0");
            File.WriteAllText(Path.Combine(installDir, "DiceChaosDisplay.dll"), "OLD_DLL_V1.0");
            File.WriteAllText(Path.Combine(installDir, "MyCampaign.dicechaos"), "USER_CAMPAIGN_DATA");
            File.WriteAllText(Path.Combine(installDir, "maps", "Berlin.dcvtt"), "USER_MAP_DATA");

            // Staged v1.1.0 payload
            File.WriteAllText(Path.Combine(stagedDir, "DiceChaosDisplay.exe"), "NEW_EXE_V1.1");
            File.WriteAllText(Path.Combine(stagedDir, "DiceChaosDisplay.dll"), "NEW_DLL_V1.1");
            File.WriteAllText(Path.Combine(stagedDir, "sub", "new_runtime.dll"), "NEW_RUNTIME");
            File.WriteAllText(zipPath, "DUMMY_ZIP");

            string scriptPath = GitHubUpdateService.WriteApplyUpdateScript(tempRoot);

            string psExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(psExe)) psExe = "powershell.exe";

            var psi = new ProcessStartInfo
            {
                FileName = psExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add("-ProcessId");
            psi.ArgumentList.Add("9999999"); // Non-existent PID -> proceeds immediately
            psi.ArgumentList.Add("-StagedDir");
            psi.ArgumentList.Add(stagedDir);
            psi.ArgumentList.Add("-TargetDir");
            psi.ArgumentList.Add(installDir);
            psi.ArgumentList.Add("-ZipPath");
            psi.ArgumentList.Add(zipPath);
            psi.ArgumentList.Add("-LogPath");
            psi.ArgumentList.Add(logPath);
            psi.ArgumentList.Add("-NoRelaunch");

            using var proc = Process.Start(psi)!;
            Assert.True(proc.WaitForExit(15000));

            // App binaries updated cleanly
            Assert.Equal("NEW_EXE_V1.1", File.ReadAllText(Path.Combine(installDir, "DiceChaosDisplay.exe")));
            Assert.Equal("NEW_DLL_V1.1", File.ReadAllText(Path.Combine(installDir, "DiceChaosDisplay.dll")));
            Assert.Equal("NEW_RUNTIME", File.ReadAllText(Path.Combine(installDir, "sub", "new_runtime.dll")));

            // User's campaign & map files 100% preserved!
            Assert.Equal("USER_CAMPAIGN_DATA", File.ReadAllText(Path.Combine(installDir, "MyCampaign.dicechaos")));
            Assert.Equal("USER_MAP_DATA", File.ReadAllText(Path.Combine(installDir, "maps", "Berlin.dcvtt")));

            // Staging directory & zip cleaned up; no error log written!
            Assert.False(Directory.Exists(stagedDir));
            Assert.False(File.Exists(zipPath));
            Assert.False(File.Exists(logPath));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void UpdateDialog_AndMainViewModel_HandleBetaNotificationAndSkipCleanly()
    {
        RunOnStaAsync(async () =>
        {
            const string betaJson = """
            [
              {
                "tag_name": "v9.8.7-beta.99",
                "name": "Beta 99",
                "body": "Exciting beta features!",
                "draft": false,
                "prerelease": true,
                "html_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/tag/v9.8.7-beta.99",
                "assets": [
                  {
                    "name": "DiceChaosDisplay-v9.8.7-beta.99-win-x64.zip",
                    "browser_download_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v9.8.7-beta.99/DiceChaosDisplay-v9.8.7-beta.99-win-x64.zip",
                    "size": 50000000
                  }
                ]
              }
            ]
            """;

            using var handler = new MockHttpHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(betaJson, Encoding.UTF8, "application/json") });
            using var svc = new GitHubUpdateService(handler);

            using var vm = new MainViewModel();
            vm.SetIncludePrereleaseUpdates(true, persist: false);

            await vm.CheckForUpdatesBackgroundAsync(
                ignoreThrottle: true,
                serviceOverride: svc,
                currentVersionOverride: new AppSemVer(1, 0, 0));

            Assert.True(vm.HasAvailableUpdate);
            Assert.Equal("⬆ Beta v9.8.7-beta.99", vm.UpdateAvailableBadgeText);

            // Instantiate dark UpdateDialog with preloaded beta release on STA
            var dlg = new UpdateDialog(includePrereleases: true, preloadedRelease: vm.AvailableUpdateRelease, customService: svc);
            Assert.Null(dlg.ReadyStagedUpdate);
            dlg.Close();

            // Skipping that beta (without polluting user settings.json!) suppresses re-alerting for the same version
            vm.SkipUpdateVersion("v9.8.7-beta.99", persist: false);
            Assert.False(vm.HasAvailableUpdate);

            await vm.CheckForUpdatesBackgroundAsync(
                ignoreThrottle: true,
                serviceOverride: svc,
                currentVersionOverride: new AppSemVer(1, 0, 0));
            Assert.False(vm.HasAvailableUpdate);
        });
    }

    [Fact]
    public async Task GitHubUpdateService_Hardening_FailClosedSha256_Utf8Bom_DeElevatedScript_AndRecursiveCleanup()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"DiceChaosUpdateHarden_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            byte[] validZip = CreateZipBytes(new Dictionary<string, string>
            {
                ["DiceChaosDisplay.exe"] = "PAYLOAD"
            });
            string validSha = Convert.ToHexString(SHA256.HashData(validZip)).ToLowerInvariant();
            string zipUrl = "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.2.0/DiceChaosDisplay-v1.2.0-win-x64.zip";

            // 1. UTF-8 BOM on line 1 of SHA256SUMS.txt MUST still parse cleanly!
            string bomChecksums = $"\uFEFF{validSha}  DiceChaosDisplay-v1.2.0-win-x64.zip\r\n";
            Assert.Equal(validSha, GitHubUpdateService.ParseExpectedSha256(bomChecksums, "DiceChaosDisplay-v1.2.0-win-x64.zip"));

            // 2. Fail-closed SHA-256: missing digest AND missing/empty SHA256SUMS.txt MUST reject and clean up ZIP!
            using var noShaHandler = new MockHttpHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validZip) });
            using var noShaSvc = new GitHubUpdateService(noShaHandler);
            var releaseNoSha = new GitHubReleaseInfo(
                "v1.2.0", new AppSemVer(1, 2, 0), "v1.2.0", "Notes", GitHubUpdateService.ReleasesPageUrl,
                false, DateTimeOffset.UtcNow, "DiceChaosDisplay-v1.2.0-win-x64.zip", zipUrl, validZip.Length, null, null);

            string failRoot = Path.Combine(tempRoot, "no_sha");
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                noShaSvc.DownloadAndStageUpdateAsync(releaseNoSha, customUpdatesRoot: failRoot));
            Assert.False(File.Exists(Path.Combine(failRoot, "v1.2.0", "DiceChaosDisplay-v1.2.0-win-x64.zip")));

            // 3. Checksum redirect to untrusted host MUST be blocked!
            string sumUrl = "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.2.0/SHA256SUMS.txt";
            using var evilRedirectHandler = new MockHttpHandler(req =>
            {
                if (req.RequestUri!.ToString() == sumUrl)
                {
                    var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(bomChecksums) };
                    resp.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example.com/SHA256SUMS.txt");
                    return resp;
                }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validZip) };
            });
            using var evilSvc = new GitHubUpdateService(evilRedirectHandler);
            var releaseWithSum = releaseNoSha with { ChecksumsAssetUrl = sumUrl };
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                evilSvc.DownloadAndStageUpdateAsync(releaseWithSum, customUpdatesRoot: Path.Combine(tempRoot, "evil_redir")));

            // 4. apply_update.ps1 includes de-elevated relaunch ($RelaunchUnelevated -> explorer.exe) & wrapped staged cleanup
            string scriptPath = GitHubUpdateService.WriteApplyUpdateScript(Path.Combine(tempRoot, "script_out"));
            string scriptBody = File.ReadAllText(scriptPath);
            Assert.Contains("$RelaunchUnelevated", scriptBody);
            Assert.Contains("explorer.exe", scriptBody);
            Assert.Contains("-ieq 'staged'", scriptBody);

            // 5. CleanupResidualUpdateFiles recursively prunes nested empty <tag>\staged\ while keeping non-empty dirs
            string cleanupRoot = Path.Combine(tempRoot, "cleanup_root");
            string emptyNested = Path.Combine(cleanupRoot, "v1.2.0", "staged");
            string keepDir = Path.Combine(cleanupRoot, "v1.3.0");
            Directory.CreateDirectory(emptyNested);
            Directory.CreateDirectory(keepDir);
            File.WriteAllText(Path.Combine(keepDir, "keep.txt"), "ok");

            GitHubUpdateService.CleanupResidualUpdateFiles(cleanupRoot);
            Assert.False(Directory.Exists(Path.Combine(cleanupRoot, "v1.2.0")));
            Assert.True(File.Exists(Path.Combine(keepDir, "keep.txt")));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task GitHubUpdateService_MultiAssetRelease_SelectsPortableZipOverSetupExe_AndValidatesInstallerScript()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"DiceChaosMultiAsset_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            byte[] validZip = CreateZipBytes(new Dictionary<string, string>
            {
                ["DiceChaosDisplay.exe"] = "PORTABLE_PAYLOAD"
            });
            string zipSha = Convert.ToHexString(SHA256.HashData(validZip)).ToLowerInvariant();
            string fakeSetupSha = new string('a', 64);

            string setupName = "DiceChaosDisplay-v1.1.0-beta.3-setup.exe";
            string zipName = "DiceChaosDisplay-v1.1.0-beta.3-win-x64.zip";
            string setupUrl = $"https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.3/{setupName}";
            string zipUrl = $"https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.3/{zipName}";
            string sumUrl = "https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.3/SHA256SUMS.txt";

            string multiAssetReleasesJson = $$"""
            [
              {
                "tag_name": "v1.1.0-beta.3",
                "name": "Dice Chaos Display v1.1.0-beta.3",
                "body": "Windows Inno Setup installer + portable ZIP",
                "draft": false,
                "prerelease": true,
                "html_url": "https://github.com/dicechaos/DiceChaosDisplay/releases/tag/v1.1.0-beta.3",
                "assets": [
                  {
                    "name": "{{setupName}}",
                    "browser_download_url": "{{setupUrl}}",
                    "size": 190000000
                  },
                  {
                    "name": "{{zipName}}",
                    "browser_download_url": "{{zipUrl}}",
                    "size": {{validZip.Length}}
                  },
                  {
                    "name": "SHA256SUMS.txt",
                    "browser_download_url": "{{sumUrl}}",
                    "size": 220
                  }
                ]
              }
            ]
            """;

            string twoLineSums = $"{fakeSetupSha}  {setupName}\n{zipSha}  {zipName}\n";

            using var handler = new MockHttpHandler(req =>
            {
                string url = req.RequestUri!.ToString();
                if (url == sumUrl)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(twoLineSums, Encoding.UTF8, "text/plain") };
                if (url == zipUrl)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validZip) };
                if (url.Contains("/releases"))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(multiAssetReleasesJson, Encoding.UTF8, "application/json") };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var svc = new GitHubUpdateService(handler);
            var check = await svc.CheckForUpdateAsync(includePrereleases: true, currentVersionOverride: new AppSemVer(1, 1, 0, "beta.2"));
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, check.Status);
            Assert.NotNull(check.AvailableRelease);
            Assert.Equal(zipName, check.AvailableRelease!.AssetName);
            Assert.Equal(zipUrl, check.AvailableRelease.AssetDownloadUrl);

            var staged = await svc.DownloadAndStageUpdateAsync(check.AvailableRelease, customUpdatesRoot: tempRoot);
            Assert.True(staged.Sha256WasVerified);
            Assert.Equal(zipSha, staged.VerifiedSha256);
            Assert.True(File.Exists(Path.Combine(staged.StagedRootDirectory, "DiceChaosDisplay.exe")));

            // Validate installer/DiceChaosDisplay.iss contract
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            string issPath = Path.Combine(repoRoot, "installer", "DiceChaosDisplay.iss");
            Assert.True(File.Exists(issPath), $"Expected Inno Setup script at {issPath}");
            string issText = await File.ReadAllTextAsync(issPath);
            Assert.Contains("AppId={{8E4C7D2B-4A19-4F3B-9C6E-2D5A8B1F3E74}", issText);
            Assert.Contains("VersionInfoVersion={#MyAsmVersion}", issText);
            Assert.Contains("OutputBaseFilename=DiceChaosDisplay-{#MyAppTag}-setup", issText);
            Assert.Contains("Root: HKA;", issText);
            Assert.Contains(".dicechaos", issText);
            Assert.Contains(".dcvtt", issText);
            Assert.DoesNotContain("DM Studio", issText, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static byte[] CreateZipBytes(Dictionary<string, string> entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var kv in entries)
            {
                var entry = zip.CreateEntry(kv.Key);
                using var sw = new StreamWriter(entry.Open(), Encoding.UTF8);
                sw.Write(kv.Value);
            }
        }
        return ms.ToArray();
    }

    private sealed class MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private static void RunOnStaAsync(Func<Task> asyncAction)
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));

            var frame = new System.Windows.Threading.DispatcherFrame();
            _ = ExecuteAsync();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            async Task ExecuteAsync()
            {
                try { await asyncAction(); }
                catch (Exception ex) { caught = ex; }
                finally { frame.Continue = false; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (caught is not null) throw new AggregateException(caught);
    }
}
