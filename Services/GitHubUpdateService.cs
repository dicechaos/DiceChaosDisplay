using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DiceChaosDisplay.Services;

public sealed record AppSemVer(int Major, int Minor, int Patch, string? Prerelease = null) : IComparable<AppSemVer>
{
    private static readonly Regex SemVerPattern = new(
        @"^v?(?<maj>\d+)\.(?<min>\d+)(?:\.(?<pat>\d+))?(?:\.\d+)?(?:-(?<pre>[0-9A-Za-z\.-]+))?(?:\+[0-9A-Za-z\.-]+)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public bool IsPrerelease => !string.IsNullOrWhiteSpace(Prerelease);

    public string ToTagString() =>
        IsPrerelease ? $"v{Major}.{Minor}.{Patch}-{Prerelease}" : $"v{Major}.{Minor}.{Patch}";

    public string ToVersionString() =>
        IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";

    public override string ToString() => ToTagString();

    public static bool TryParse(string? raw, out AppSemVer? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var m = SemVerPattern.Match(raw.Trim());
        if (!m.Success) return false;

        int maj = int.Parse(m.Groups["maj"].Value);
        int min = int.Parse(m.Groups["min"].Value);
        int pat = m.Groups["pat"].Success ? int.Parse(m.Groups["pat"].Value) : 0;
        string? pre = m.Groups["pre"].Success && !string.IsNullOrWhiteSpace(m.Groups["pre"].Value)
            ? m.Groups["pre"].Value
            : null;

        result = new AppSemVer(maj, min, pat, pre);
        return true;
    }

    public int CompareTo(AppSemVer? other)
    {
        if (other is null) return 1;
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        // SemVer 2.0: stable release has higher precedence than prerelease of same major.minor.patch
        if (!IsPrerelease && !other.IsPrerelease) return 0;
        if (!IsPrerelease && other.IsPrerelease) return 1;
        if (IsPrerelease && !other.IsPrerelease) return -1;

        string[] aParts = Prerelease!.Split('.');
        string[] bParts = other.Prerelease!.Split('.');
        int len = Math.Min(aParts.Length, bParts.Length);
        for (int i = 0; i < len; i++)
        {
            bool aNum = int.TryParse(aParts[i], out int ai);
            bool bNum = int.TryParse(bParts[i], out int bi);
            if (aNum && bNum)
            {
                c = ai.CompareTo(bi);
                if (c != 0) return c;
            }
            else if (aNum != bNum)
            {
                // SemVer 2.0: numeric identifiers always have lower precedence than non-numeric
                return aNum ? -1 : 1;
            }
            else
            {
                c = string.CompareOrdinal(aParts[i], bParts[i]);
                if (c != 0) return c;
            }
        }
        return aParts.Length.CompareTo(bParts.Length);
    }

    public static bool operator >(AppSemVer left, AppSemVer right) => left.CompareTo(right) > 0;
    public static bool operator <(AppSemVer left, AppSemVer right) => left.CompareTo(right) < 0;
    public static bool operator >=(AppSemVer left, AppSemVer right) => left.CompareTo(right) >= 0;
    public static bool operator <=(AppSemVer left, AppSemVer right) => left.CompareTo(right) <= 0;
}

public sealed record GitHubReleaseInfo(
    string TagName,
    AppSemVer Version,
    string Name,
    string Body,
    string HtmlUrl,
    bool IsPrerelease,
    DateTimeOffset? PublishedAtUtc,
    string? AssetName,
    string? AssetDownloadUrl,
    long AssetSizeBytes,
    string? ChecksumsAssetUrl,
    string? NativeSha256Digest)
{
    public bool CanAutoInstall => !string.IsNullOrWhiteSpace(AssetDownloadUrl);
    public string DisplayBadge => IsPrerelease ? $"BETA {TagName}" : TagName;

    public string FormattedAssetSize =>
        AssetSizeBytes >= 1024 * 1024
            ? $"{AssetSizeBytes / (1024.0 * 1024.0):0.0} MB"
            : (AssetSizeBytes > 0 ? $"{AssetSizeBytes / 1024.0:0} KB" : "Unknown size");
}

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Error
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    AppSemVer CurrentVersion,
    GitHubReleaseInfo? AvailableRelease = null,
    string? ErrorMessage = null);

public sealed record UpdateDownloadProgress(
    string Stage,
    long BytesReceived,
    long TotalBytes)
{
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)BytesReceived / TotalBytes, 0.0, 1.0) : 0.0;
}

public sealed record StagedUpdateInfo(
    GitHubReleaseInfo Release,
    string ZipFilePath,
    string StagedRootDirectory,
    string? VerifiedSha256,
    bool Sha256WasVerified);

public sealed class GitHubUpdateService : IDisposable
{
    public const string RepoOwner = "dicechaos";
    public const string RepoName = "DiceChaosDisplay";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";
    private const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    private const string AllReleasesApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=15";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    public static string UpdatesRootDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiceChaosDisplay",
            "Updates");

    public static string UpdateErrorLogPath => Path.Combine(UpdatesRootDirectory, "update_error.log");

    public GitHubUpdateService(HttpMessageHandler? customHandler = null, TimeSpan? timeout = null)
    {
        _ownsHttpClient = customHandler is null;
        _http = customHandler is not null ? new HttpClient(customHandler, disposeHandler: false) : new HttpClient();
        _http.Timeout = timeout ?? TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.UserAgent.Clear();
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DiceChaosDisplay", GetCurrentAppVersion().ToVersionString()));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public static AppSemVer GetCurrentAppVersion()
    {
        var asm = typeof(GitHubUpdateService).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (AppSemVer.TryParse(infoVer, out var parsed) && parsed is not null)
            return parsed;

        var v = asm.GetName().Version;
        if (v is not null)
            return new AppSemVer(v.Major, v.Minor, Math.Max(0, v.Build));

        return new AppSemVer(1, 0, 0);
    }

    public static bool IsTrustedDownloadUri(Uri? uri)
    {
        if (uri is null || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        string host = uri.Host.ToLowerInvariant();
        return host == "github.com" ||
               host == "api.github.com" ||
               host == "objects.githubusercontent.com" ||
               host == "release-assets.githubusercontent.com" ||
               host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(
        bool includePrereleases = true,
        AppSemVer? currentVersionOverride = null,
        CancellationToken ct = default)
    {
        AppSemVer current = currentVersionOverride ?? GetCurrentAppVersion();
        try
        {
            List<GitHubReleaseDto> candidates = [];
            if (includePrereleases)
            {
                using var resp = await _http.GetAsync(AllReleasesApiUrl, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult(
                        UpdateCheckStatus.Error,
                        current,
                        ErrorMessage: FormatHttpError((int)resp.StatusCode, resp.ReasonPhrase));
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                var list = await JsonSerializer.DeserializeAsync<List<GitHubReleaseDto>>(stream, JsonOptions, ct);
                if (list is not null) candidates.AddRange(list);
            }
            else
            {
                using var resp = await _http.GetAsync(LatestReleaseApiUrl, ct);
                if ((int)resp.StatusCode == 404)
                {
                    return new UpdateCheckResult(UpdateCheckStatus.UpToDate, current);
                }
                if (!resp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult(
                        UpdateCheckStatus.Error,
                        current,
                        ErrorMessage: FormatHttpError((int)resp.StatusCode, resp.ReasonPhrase));
                }

                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                var single = await JsonSerializer.DeserializeAsync<GitHubReleaseDto>(stream, JsonOptions, ct);
                if (single is not null) candidates.Add(single);
            }

            GitHubReleaseInfo? best = null;
            foreach (var dto in candidates)
            {
                if (dto.Draft) continue;
                if (!includePrereleases && dto.Prerelease) continue;
                if (!AppSemVer.TryParse(dto.TagName, out var ver) || ver is null) continue;

                var mapped = MapReleaseDto(dto, ver);
                if (best is null || mapped.Version > best.Version)
                {
                    best = mapped;
                }
            }

            if (best is not null && best.Version > current)
            {
                return new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, current, best);
            }

            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, current, best);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, current, ErrorMessage: "Timed out contacting GitHub (offline or slow network).");
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, current, ErrorMessage: $"Could not reach GitHub ({ex.Message}).");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Error, current, ErrorMessage: $"Update check failed: {ex.Message}");
        }
    }

    public async Task<StagedUpdateInfo> DownloadAndStageUpdateAsync(
        GitHubReleaseInfo release,
        IProgress<UpdateDownloadProgress>? progress = null,
        string? customUpdatesRoot = null,
        CancellationToken ct = default,
        bool requireSha256 = true)
    {
        if (string.IsNullOrWhiteSpace(release.AssetDownloadUrl) || string.IsNullOrWhiteSpace(release.AssetName))
            throw new InvalidOperationException("This GitHub release does not contain a downloadable Windows x64 portable .zip package.");

        if (!Uri.TryCreate(release.AssetDownloadUrl, UriKind.Absolute, out var assetUri) || !IsTrustedDownloadUri(assetUri))
            throw new InvalidOperationException($"Refusing to download update from untrusted URL: {release.AssetDownloadUrl}");

        string root = string.IsNullOrWhiteSpace(customUpdatesRoot) ? UpdatesRootDirectory : customUpdatesRoot;
        string safeTag = SanitizePathSegment(release.TagName);
        string workDir = Path.Combine(root, safeTag);
        string zipPath = Path.Combine(workDir, SanitizePathSegment(release.AssetName));
        string extractDir = Path.Combine(workDir, "staged");

        Directory.CreateDirectory(workDir);
        if (Directory.Exists(extractDir))
            Directory.Delete(extractDir, recursive: true);
        if (File.Exists(zipPath))
            File.Delete(zipPath);

        try
        {
            // 1. Stream-download the release ZIP with progress & cancellation
            progress?.Report(new UpdateDownloadProgress("Downloading update...", 0, release.AssetSizeBytes));
            HttpClient? ownedDl = _ownsHttpClient ? CreateDedicatedDownloadClient() : null;
            try
            {
                HttpClient dlClient = ownedDl ?? _http;
                using var resp = await dlClient.GetAsync(assetUri, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                if (resp.RequestMessage?.RequestUri is { } finalUri && !IsTrustedDownloadUri(finalUri))
                    throw new InvalidOperationException($"Blocked redirect to untrusted host: {finalUri.Host}");

                long total = resp.Content.Headers.ContentLength ?? release.AssetSizeBytes;
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);

                byte[] buffer = new byte[65536];
                long received = 0;
                long lastReportTicks = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    received += read;
                    long now = Environment.TickCount64;
                    if (now - lastReportTicks >= 80 || (total > 0 && received >= total))
                    {
                        lastReportTicks = now;
                        progress?.Report(new UpdateDownloadProgress("Downloading update...", received, total));
                    }
                }
                progress?.Report(new UpdateDownloadProgress("Downloading update...", received, Math.Max(received, total)));
            }
            finally
            {
                ownedDl?.Dispose();
            }

            // 2. Verify SHA-256 against SHA256SUMS.txt or GitHub native digest
            progress?.Report(new UpdateDownloadProgress("Verifying SHA-256 checksum...", 1, 1));
            string? expectedSha = NormalizeSha256(release.NativeSha256Digest);

            if (string.IsNullOrWhiteSpace(expectedSha) && !string.IsNullOrWhiteSpace(release.ChecksumsAssetUrl))
            {
                if (Uri.TryCreate(release.ChecksumsAssetUrl, UriKind.Absolute, out var sumUri) && IsTrustedDownloadUri(sumUri))
                {
                    using var sumResp = await _http.GetAsync(sumUri, ct);
                    if (sumResp.RequestMessage?.RequestUri is { } finalSumUri && !IsTrustedDownloadUri(finalSumUri))
                    {
                        throw new InvalidOperationException($"Blocked checksum redirect to untrusted host: {finalSumUri.Host}");
                    }
                    if (sumResp.IsSuccessStatusCode)
                    {
                        string sumText = await sumResp.Content.ReadAsStringAsync(ct);
                        expectedSha = ParseExpectedSha256(sumText, release.AssetName);
                    }
                }
            }

            string actualSha = await ComputeFileSha256Async(zipPath, ct);
            bool verified = false;
            if (!string.IsNullOrWhiteSpace(expectedSha))
            {
                if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"SHA-256 checksum mismatch! Expected {expectedSha[..12]}..., got {actualSha[..12]}.... Update aborted for safety.");
                }
                verified = true;
            }
            else if (requireSha256)
            {
                throw new InvalidDataException(
                    "Could not verify a trusted SHA-256 checksum for this release. Auto-update aborted for safety — please download manually from GitHub Releases.");
            }

            // 3. Extract safely (Zip-Slip protected) and locate DiceChaosDisplay.exe
            progress?.Report(new UpdateDownloadProgress("Extracting update files...", 1, 1));
            string stagedRoot = await Task.Run(() => ExtractZipSafely(zipPath, extractDir, ct), ct);

            progress?.Report(new UpdateDownloadProgress("Ready to install!", 1, 1));
            return new StagedUpdateInfo(release, zipPath, stagedRoot, actualSha, verified);
        }
        catch
        {
            TryDeleteFile(zipPath);
            TryDeleteDirectory(extractDir);
            throw;
        }
    }

    public static string? ParseExpectedSha256(string? checksumsText, string assetFileName)
    {
        if (string.IsNullOrWhiteSpace(checksumsText) || string.IsNullOrWhiteSpace(assetFileName))
            return null;

        string targetName = Path.GetFileName(assetFileName);
        foreach (string rawLine in checksumsText.Split('\n'))
        {
            string line = rawLine.Trim().TrimStart('\uFEFF');
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;

            // Format: "<64-hex>  <filename>" or "<64-hex> *<filename>"
            int splitIdx = line.IndexOfAny([' ', '\t']);
            if (splitIdx < 64) continue;

            string hash = line[..splitIdx].Trim();
            string filePart = line[(splitIdx + 1)..].Trim().TrimStart('*');
            if (hash.Length == 64 && IsHexString(hash) &&
                string.Equals(Path.GetFileName(filePart), targetName, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }
        return null;
    }

    public static string ExtractZipSafely(string zipPath, string extractDir, CancellationToken ct = default)
    {
        Directory.CreateDirectory(extractDir);
        string fullRoot = Path.GetFullPath(extractDir);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.FullName)) continue;

                string normalized = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                string destPath = Path.GetFullPath(Path.Combine(fullRoot, normalized));
                if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Blocked unsafe archive entry path: '{entry.FullName}'.");
                }

                if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                {
                    Directory.CreateDirectory(destPath);
                    continue;
                }

                string? parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);

                entry.ExtractToFile(destPath, overwrite: true);
            }
        }

        // Support both flat root ZIPs (DiceChaosDisplay.exe at root) and single-folder wrapped ZIPs
        string rootExe = Path.Combine(extractDir, "DiceChaosDisplay.exe");
        if (File.Exists(rootExe))
            return extractDir;

        var subDirs = Directory.GetDirectories(extractDir);
        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "DiceChaosDisplay.exe")))
            return subDirs[0];

        throw new InvalidDataException("Downloaded update archive does not contain DiceChaosDisplay.exe.");
    }

    public static bool CanWriteToDirectory(string dirPath)
    {
        try
        {
            string probe = Path.Combine(dirPath, $".update_probe_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsRunningFromDevBuildDirectory(string? baseDir = null)
    {
        try
        {
            string dir = Path.GetFullPath(baseDir ?? AppContext.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (!dir.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                return false;

            var current = new DirectoryInfo(dir);
            for (int i = 0; i < 4 && current is not null; i++)
            {
                if (File.Exists(Path.Combine(current.FullName, "DiceChaosDisplay.csproj")))
                    return true;
                current = current.Parent;
            }
        }
        catch { }
        return false;
    }

    public static string WriteApplyUpdateScript(string? customUpdatesRoot = null)
    {
        string root = string.IsNullOrWhiteSpace(customUpdatesRoot) ? UpdatesRootDirectory : customUpdatesRoot;
        Directory.CreateDirectory(root);
        string scriptPath = Path.Combine(root, "apply_update.ps1");

        const string script = """
param(
    [Parameter(Mandatory=$true)][int]$ProcessId,
    [Parameter(Mandatory=$true)][string]$StagedDir,
    [Parameter(Mandatory=$true)][string]$TargetDir,
    [string]$ZipPath = '',
    [string]$ExeName = 'DiceChaosDisplay.exe',
    [string]$LogPath = '',
    [switch]$NoRelaunch,
    [switch]$RelaunchUnelevated
)

$ErrorActionPreference = 'Continue'

# Wait up to 20 seconds for the running app process to release all DLL/EXE locks
$deadline = (Get-Date).AddSeconds(20)
while ((Get-Date) -lt $deadline) {
    $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if (-not $p) { break }
    Start-Sleep -Milliseconds 250
}
Start-Sleep -Milliseconds 350

# Copy updated files WITHOUT /PURGE so user .dicechaos campaigns & maps in the folder are never deleted!
& robocopy $StagedDir $TargetDir /E /IS /IT /R:8 /W:1 /NFL /NDL /NJH /NJS | Out-Null
$rc = $LASTEXITCODE

if ($rc -ge 8) {
    if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
        "Update copy failed with robocopy exit code $rc at $(Get-Date -Format o)`r`nSource: $StagedDir`r`nTarget: $TargetDir" |
            Set-Content -Path $LogPath -Encoding UTF8
    }
} else {
    if (-not [string]::IsNullOrWhiteSpace($LogPath) -and (Test-Path $LogPath)) {
        Remove-Item -Path $LogPath -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $StagedDir) {
        $stagedParent = Split-Path -Path $StagedDir -Parent
        Remove-Item -Path $StagedDir -Recurse -Force -ErrorAction SilentlyContinue
        # If this was a single-folder wrapped ZIP (...\staged\<wrapper>), remove the now-empty staged\ parent too
        if (-not [string]::IsNullOrWhiteSpace($stagedParent) -and (Split-Path -Path $stagedParent -Leaf) -ieq 'staged' -and (Test-Path $stagedParent)) {
            if (-not (Get-ChildItem -Path $stagedParent -Force -ErrorAction SilentlyContinue)) {
                Remove-Item -Path $stagedParent -Force -ErrorAction SilentlyContinue
            }
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($ZipPath) -and (Test-Path $ZipPath)) {
        Remove-Item -Path $ZipPath -Force -ErrorAction SilentlyContinue
    }
}

if (-not $NoRelaunch) {
    $exePath = Join-Path $TargetDir $ExeName
    if (Test-Path $exePath) {
        if ($RelaunchUnelevated) {
            # Relaunch via Explorer's medium-integrity desktop shell so drag-and-drop works normally (no UIPI block)
            Start-Process -FilePath 'explorer.exe' -ArgumentList "`"$exePath`""
        } else {
            Start-Process -FilePath $exePath -WorkingDirectory $TargetDir
        }
    }
}
""";

        File.WriteAllText(scriptPath, script, Encoding.UTF8);
        return scriptPath;
    }

    public static bool LaunchStagedUpdateInstaller(
        StagedUpdateInfo staged,
        string? targetDirectory = null,
        int? processIdOverride = null,
        bool requestElevationIfReadOnly = true)
    {
        string targetDir = Path.GetFullPath(targetDirectory ?? AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string stagedDir = Path.GetFullPath(staged.StagedRootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        string scriptPath = WriteApplyUpdateScript();
        int pid = processIdOverride ?? Environment.ProcessId;
        bool needsElevation = requestElevationIfReadOnly && !CanWriteToDirectory(targetDir);

        string psExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(psExe)) psExe = "powershell.exe";

        if (needsElevation)
        {
            string args =
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" " +
                $"-ProcessId {pid} -StagedDir \"{stagedDir}\" -TargetDir \"{targetDir}\" " +
                $"-ZipPath \"{staged.ZipFilePath}\" -ExeName \"DiceChaosDisplay.exe\" -LogPath \"{UpdateErrorLogPath}\" -RelaunchUnelevated";

            var psi = new ProcessStartInfo
            {
                FileName = psExe,
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
            return true;
        }
        else
        {
            var psi = new ProcessStartInfo
            {
                FileName = psExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-WindowStyle");
            psi.ArgumentList.Add("Hidden");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add("-ProcessId");
            psi.ArgumentList.Add(pid.ToString());
            psi.ArgumentList.Add("-StagedDir");
            psi.ArgumentList.Add(stagedDir);
            psi.ArgumentList.Add("-TargetDir");
            psi.ArgumentList.Add(targetDir);
            psi.ArgumentList.Add("-ZipPath");
            psi.ArgumentList.Add(staged.ZipFilePath);
            psi.ArgumentList.Add("-ExeName");
            psi.ArgumentList.Add("DiceChaosDisplay.exe");
            psi.ArgumentList.Add("-LogPath");
            psi.ArgumentList.Add(UpdateErrorLogPath);

            Process.Start(psi);
            return true;
        }
    }

    public static void CleanupResidualUpdateFiles(string? customUpdatesRoot = null)
    {
        try
        {
            string root = customUpdatesRoot ?? UpdatesRootDirectory;
            if (!Directory.Exists(root)) return;

            foreach (var dir in Directory.GetDirectories(root))
            {
                PruneEmptyDirectoriesRecursive(dir);
            }
        }
        catch { }
    }

    private static void PruneEmptyDirectoriesRecursive(string dir)
    {
        foreach (var sub in Directory.GetDirectories(dir))
        {
            PruneEmptyDirectoriesRecursive(sub);
        }

        if (!Directory.EnumerateFileSystemEntries(dir).Any())
        {
            TryDeleteDirectory(dir);
        }
    }

    public static string? ConsumeLastUpdateError()
    {
        try
        {
            if (!File.Exists(UpdateErrorLogPath)) return null;
            string text = File.ReadAllText(UpdateErrorLogPath).Trim();
            File.Delete(UpdateErrorLogPath);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static HttpClient CreateDedicatedDownloadClient()
    {
        var dl = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        dl.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DiceChaosDisplay", GetCurrentAppVersion().ToVersionString()));
        return dl;
    }

    private static GitHubReleaseInfo MapReleaseDto(GitHubReleaseDto dto, AppSemVer version)
    {
        var assets = dto.Assets ?? [];

        var zipAsset =
            assets.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(a.Name) &&
                a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                a.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
            ?? assets.FirstOrDefault(a =>
                !string.IsNullOrWhiteSpace(a.Name) &&
                a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

        var sumAsset = assets.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            (a.Name.Contains("SHA256", StringComparison.OrdinalIgnoreCase) ||
             a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)));

        return new GitHubReleaseInfo(
            TagName: dto.TagName ?? version.ToTagString(),
            Version: version,
            Name: string.IsNullOrWhiteSpace(dto.Name) ? $"Dice Chaos Display {version.ToTagString()}" : dto.Name,
            Body: dto.Body ?? "",
            HtmlUrl: string.IsNullOrWhiteSpace(dto.HtmlUrl) ? ReleasesPageUrl : dto.HtmlUrl,
            IsPrerelease: dto.Prerelease || version.IsPrerelease,
            PublishedAtUtc: dto.PublishedAt,
            AssetName: zipAsset?.Name,
            AssetDownloadUrl: zipAsset?.BrowserDownloadUrl,
            AssetSizeBytes: zipAsset?.Size ?? 0,
            ChecksumsAssetUrl: sumAsset?.BrowserDownloadUrl,
            NativeSha256Digest: zipAsset?.Digest);
    }

    private static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken ct)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(fs, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? NormalizeSha256(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string cleaned = raw.Trim();
        if (cleaned.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned["sha256:".Length..].Trim();
        return cleaned.Length == 64 && IsHexString(cleaned) ? cleaned.ToLowerInvariant() : null;
    }

    private static bool IsHexString(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    private static string SanitizePathSegment(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }
        string res = sb.ToString().Trim('.', ' ');
        return string.IsNullOrWhiteSpace(res) ? "update" : res;
    }

    private static string FormatHttpError(int statusCode, string? reason) => statusCode switch
    {
        403 or 429 => "GitHub API rate limit reached — please try again in a few minutes or check GitHub Releases in your browser.",
        404 => "No published releases found on GitHub yet.",
        _ => $"GitHub returned HTTP {statusCode} ({reason ?? "Error"})."
    };

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _http.Dispose();
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("body")] public string? Body { get; set; }
        [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; set; }
        [JsonPropertyName("assets")] public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }
}
