using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DiceChaosDisplay.Models;

namespace DiceChaosDisplay.Services;

public sealed class AppUserSettings
{
    public TvDisplayProfile DefaultTvProfile { get; set; } = new();
    public List<string> RecentCampaignFiles { get; set; } = new();
    public bool TouchModeEnabled { get; set; }
    public PerformanceMode PerformanceMode { get; set; } = PerformanceMode.Auto;
    public bool StaticLightsEnabled { get; set; }
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public bool IncludePrereleaseUpdates { get; set; } = true;
    public string? SkippedUpdateVersion { get; set; }
    public DateTime? LastUpdateCheckUtc { get; set; }
}

public static class CampaignStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string SettingsFilePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiceChaosDisplay",
            "settings.json");

    public static async Task SaveCampaignAsync(CampaignProject project, string filePath, CancellationToken ct = default)
    {
        string fullPath = Path.GetFullPath(filePath);
        string? campaignDir = Path.GetDirectoryName(fullPath);
        var normalized = CreateNormalizedShallowCopy(project, campaignDir, makeRelative: true);

        Directory.CreateDirectory(campaignDir ?? ".");
        string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fs, normalized, JsonOptions, ct);
                await fs.FlushAsync(ct);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // Best-effort cleanup of incomplete temp write
            }
            throw;
        }
    }

    public static async Task<CampaignProject> LoadCampaignAsync(string filePath, CancellationToken ct = default)
    {
        string fullPath = Path.GetFullPath(filePath);
        string? campaignDir = Path.GetDirectoryName(fullPath);

        await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var project = await JsonSerializer.DeserializeAsync<CampaignProject>(fs, JsonOptions, ct)
            ?? throw new InvalidDataException("Failed to deserialize .dicechaos campaign file.");

        NormalizeProjectPathsInPlace(project, campaignDir, makeRelative: false);
        return project;
    }

    public static AppUserSettings LoadUserSettings(string? customPath = null)
    {
        string targetPath = string.IsNullOrWhiteSpace(customPath) ? SettingsFilePath : Path.GetFullPath(customPath);
        try
        {
            if (File.Exists(targetPath))
            {
                string json = File.ReadAllText(targetPath);
                return JsonSerializer.Deserialize<AppUserSettings>(json, JsonOptions) ?? new AppUserSettings();
            }
        }
        catch
        {
            // Ignore malformed settings
        }
        return new AppUserSettings();
    }

    public static void SaveUserSettings(AppUserSettings settings, string? customPath = null)
    {
        string targetPath = string.IsNullOrWhiteSpace(customPath) ? SettingsFilePath : Path.GetFullPath(customPath);
        string? tempPath = null;
        try
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, targetPath, overwrite: true);
            tempPath = null;
        }
        catch
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of incomplete temp write
                }
            }
            // Non-critical persistence
        }
    }

    public static void RecordRecentCampaign(string filePath)
    {
        string full = Path.GetFullPath(filePath);
        var settings = LoadUserSettings();
        settings.RecentCampaignFiles.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        settings.RecentCampaignFiles.Insert(0, full);
        if (settings.RecentCampaignFiles.Count > 10)
            settings.RecentCampaignFiles.RemoveRange(10, settings.RecentCampaignFiles.Count - 10);
        SaveUserSettings(settings);
    }

    private static CampaignProject CreateNormalizedShallowCopy(CampaignProject src, string? baseDir, bool makeRelative)
    {
        // Lightweight copy avoiding redundant double JSON serialization of large base64 fog masks!
        var tvCopy = new TvDisplayProfile
        {
            PreferredMonitorDeviceName = src.TvProfile.PreferredMonitorDeviceName,
            DiagonalInches = src.TvProfile.DiagonalInches,
            ManualPhysicalPpi = src.TvProfile.ManualPhysicalPpi,
            RotationAngle = src.TvProfile.RotationAngle,
            SyncMode = src.TvProfile.SyncMode,
            StandbyImagePath = string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(src.TvProfile.StandbyImagePath)
                ? src.TvProfile.StandbyImagePath
                : NormalizePath(src.TvProfile.StandbyImagePath, baseDir, makeRelative),
            StandbyTitle = src.TvProfile.StandbyTitle
        };

        var copy = new CampaignProject
        {
            SchemaVersion = src.SchemaVersion,
            Name = src.Name,
            TvProfile = tvCopy,
            DmFogOpacity = src.DmFogOpacity,
            AutoPushSceneOnSelect = src.AutoPushSceneOnSelect,
            ActiveTvSceneId = src.ActiveTvSceneId,
            ActiveStagedSceneId = src.ActiveStagedSceneId,
            Scenes = new List<MapScene>(src.Scenes.Count),
            Handouts = new List<HandoutItemModel>(src.Handouts.Count)
        };

        foreach (var s in src.Scenes)
        {
            copy.Scenes.Add(new MapScene
            {
                Id = s.Id,
                Name = s.Name,
                MediaFilePath = string.IsNullOrWhiteSpace(baseDir) ? s.MediaFilePath : NormalizePath(s.MediaFilePath, baseDir, makeRelative),
                MediaType = s.MediaType,
                PixelWidth = s.PixelWidth,
                PixelHeight = s.PixelHeight,
                Grid = s.Grid,
                FogMaskPngBase64 = s.FogMaskPngBase64,
                IsVideoMuted = s.IsVideoMuted,
                VideoVolume = s.VideoVolume,
                TvCenterX = s.TvCenterX,
                TvCenterY = s.TvCenterY,
                TvZoom = s.TvZoom,
                Rooms = s.Rooms,
                Tokens = s.Tokens,
                AoeTemplates = s.AoeTemplates,
                DmPins = s.DmPins,
                PencilStrokes = s.PencilStrokes,
                UvttWalls = s.UvttWalls,
                UvttPortals = s.UvttPortals,
                ActiveDcvttLevelId = s.ActiveDcvttLevelId,
                ActiveLightingPresetId = s.ActiveLightingPresetId,
                UseDaylightPlate = s.UseDaylightPlate,
                UseDynamicLighting = s.UseDynamicLighting,
                UseDynamicLosFog = s.UseDynamicLosFog,
                DcvttFloorStates = s.DcvttFloorStates
            });
        }

        foreach (var h in src.Handouts)
        {
            copy.Handouts.Add(new HandoutItemModel
            {
                Id = h.Id,
                Title = h.Title,
                ImageFilePath = string.IsNullOrWhiteSpace(baseDir) ? h.ImageFilePath : NormalizePath(h.ImageFilePath, baseDir, makeRelative)
            });
        }

        return copy;
    }

    private static void NormalizeProjectPathsInPlace(CampaignProject project, string? baseDir, bool makeRelative)
    {
        if (string.IsNullOrWhiteSpace(baseDir)) return;

        foreach (var scene in project.Scenes)
        {
            scene.MediaFilePath = NormalizePath(scene.MediaFilePath, baseDir, makeRelative);
        }

        foreach (var handout in project.Handouts)
        {
            handout.ImageFilePath = NormalizePath(handout.ImageFilePath, baseDir, makeRelative);
        }

        if (!string.IsNullOrWhiteSpace(project.TvProfile.StandbyImagePath))
        {
            project.TvProfile.StandbyImagePath = NormalizePath(project.TvProfile.StandbyImagePath, baseDir, makeRelative);
        }
    }

    private static string NormalizePath(string path, string baseDir, bool makeRelative)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try
        {
            if (makeRelative)
            {
                if (Path.IsPathRooted(path))
                {
                    string rel = Path.GetRelativePath(baseDir, path);
                    // Only store relative if on the same volume/root and doesn't climb excessively
                    if (!Path.IsPathRooted(rel) && !rel.StartsWith("..\\..\\..", StringComparison.Ordinal))
                        return rel;
                }
                return path;
            }
            else
            {
                if (!Path.IsPathRooted(path))
                {
                    return Path.GetFullPath(Path.Combine(baseDir, path));
                }
                return path;
            }
        }
        catch
        {
            return path;
        }
    }
}
