using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using DiceChaosDisplay.Models;

namespace DiceChaosDisplay.Services;

public sealed record DcvttArchiveSummary(
    MapScene Scene,
    DcvttManifestV1 Manifest,
    BitmapSource? Thumbnail);

public static partial class DcvttImportService
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [GeneratedRegex(@"^1\.\d+\.\d+$", RegexOptions.Compiled)]
    private static partial Regex SemVerV1Regex();

    public static string NormalizeZipPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            throw new InvalidDataException("Empty ZIP entry path in .dcvtt manifest.");

        string cleaned = rawPath.Replace('\\', '/').Trim().TrimStart('/');
        if (string.IsNullOrWhiteSpace(cleaned))
            throw new InvalidDataException("Invalid blank ZIP entry path in .dcvtt manifest.");

        foreach (string seg in cleaned.Split('/'))
        {
            if (seg == ".." || seg == ".")
                throw new InvalidDataException($"Unsafe relative path segment '{seg}' in .dcvtt archive: '{rawPath}'.");
        }

        return cleaned;
    }

    public static DcvttManifestV1 ValidateManifest(DcvttManifestV1? manifest)
    {
        if (manifest is null)
            throw new InvalidDataException("Invalid .dcvtt: manifest.json deserialized to null.");

        if (!string.Equals(manifest.Format, "dcvtt", StringComparison.Ordinal))
            throw new InvalidDataException($"Unsupported .dcvtt format identifier: '{manifest.Format}'. Expected 'dcvtt'.");

        if (string.IsNullOrWhiteSpace(manifest.SchemaVersion) || !SemVerV1Regex().IsMatch(manifest.SchemaVersion))
            throw new InvalidDataException($"Unsupported .dcvtt schemaVersion '{manifest.SchemaVersion}'. Expected SemVer 1.x.");

        if (string.IsNullOrWhiteSpace(manifest.Thumbnail))
            throw new InvalidDataException("Invalid .dcvtt manifest: missing required thumbnail path.");
        _ = NormalizeZipPath(manifest.Thumbnail);

        if (manifest.Canvas is null)
            throw new InvalidDataException("Invalid .dcvtt manifest: missing required canvas object.");

        if (manifest.Canvas.WidthCells <= 0 || manifest.Canvas.HeightCells <= 0)
            throw new InvalidDataException("Invalid .dcvtt manifest: canvas widthCells and heightCells must be > 0.");

        if (manifest.Canvas.PixelWidth < 1 || manifest.Canvas.PixelHeight < 1)
            throw new InvalidDataException("Invalid .dcvtt manifest: canvas pixelWidth and pixelHeight must be >= 1.");

        if (manifest.Levels is null || manifest.Levels.Count == 0)
            throw new InvalidDataException("Invalid .dcvtt manifest: levels[] must contain at least one floor or realm.");

        foreach (var lv in manifest.Levels)
        {
            if (string.IsNullOrWhiteSpace(lv.Id))
                throw new InvalidDataException("Invalid .dcvtt manifest: level entry missing required 'id'.");
            if (lv.Images is null || string.IsNullOrWhiteSpace(lv.Images.Player))
                throw new InvalidDataException($"Invalid .dcvtt manifest: level '{lv.Id}' missing required images.player path.");

            _ = NormalizeZipPath(lv.Images.Player);
            if (!string.IsNullOrWhiteSpace(lv.Images.Daylight)) _ = NormalizeZipPath(lv.Images.Daylight);
            if (!string.IsNullOrWhiteSpace(lv.Images.DmReference)) _ = NormalizeZipPath(lv.Images.DmReference);
            if (!string.IsNullOrWhiteSpace(lv.Images.Ghost)) _ = NormalizeZipPath(lv.Images.Ghost);
        }

        return manifest;
    }

    public static async Task<DcvttArchiveSummary> InspectBundleAsync(string filePath, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var zip = ZipFile.OpenRead(filePath);

            var manifestEntry = FindEntry(zip, "manifest.json")
                ?? throw new InvalidDataException("Invalid .dcvtt archive: missing root manifest.json.");

            DcvttManifestV1? parsed;
            using (var ms = ReadEntryBytesToStream(manifestEntry))
            {
                parsed = JsonSerializer.Deserialize<DcvttManifestV1>(ms, ManifestJsonOptions);
            }

            var manifest = ValidateManifest(parsed);
            manifest.Levels = SortLevelsBottomUp(manifest.Levels);

            ct.ThrowIfCancellationRequested();
            BitmapSource? thumbBmp = null;
            string thumbPath = NormalizeZipPath(manifest.Thumbnail);
            if (FindEntry(zip, thumbPath) is { } thumbEntry)
            {
                byte[] thumbBytes = ReadEntryBytes(thumbEntry);
                thumbBmp = MapAssetService.LoadFrozenBitmapFromBytes(thumbBytes, 512);
            }

            int pw = manifest.Canvas!.PixelWidth;
            int ph = manifest.Canvas.PixelHeight;
            double wc = manifest.Canvas.WidthCells;
            double hc = manifest.Canvas.HeightCells;
            double scaleX = pw / Math.Max(0.0001, wc);
            double scaleY = ph / Math.Max(0.0001, hc);
            double ppc = manifest.Canvas.PixelsPerCell > 0.1
                ? manifest.Canvas.PixelsPerCell
                : scaleX;

            string activeId = manifest.Levels.Any(l => l.Id == manifest.ActiveLevelId)
                ? manifest.ActiveLevelId
                : manifest.Levels[0].Id;

            var gridSettings = new GridSettings
            {
                IsVisible = manifest.Canvas.Grid is { Baked: false } g &&
                            !string.Equals(g.Type, "none", StringComparison.OrdinalIgnoreCase),
                GridType = MapGridType(manifest.Canvas.Grid?.Type),
                PixelsPerCell = ppc,
                OffsetX = 0.0,
                OffsetY = 0.0,
                ColorHex = string.IsNullOrWhiteSpace(manifest.Canvas.Grid?.ColorHex) ? "#FFFFFF" : manifest.Canvas.Grid!.ColorHex,
                Opacity = Math.Clamp(manifest.Canvas.Grid?.Opacity ?? 0.25, 0.05, 1.0),
                FeetPerCell = manifest.Canvas.CellScaleValue > 0 ? manifest.Canvas.CellScaleValue : 5.0,
                CellScaleUnit = string.IsNullOrWhiteSpace(manifest.Canvas.CellScaleUnit) ? "ft" : manifest.Canvas.CellScaleUnit
            };

            string sceneName = !string.IsNullOrWhiteSpace(manifest.Title)
                ? manifest.Title
                : Path.GetFileNameWithoutExtension(filePath);

            var scene = new MapScene
            {
                Name = sceneName,
                MediaFilePath = filePath,
                MediaType = SceneMediaType.DcvttBundle,
                PixelWidth = pw,
                PixelHeight = ph,
                TvCenterX = pw * 0.5,
                TvCenterY = ph * 0.5,
                Grid = gridSettings,
                ActiveDcvttLevelId = activeId,
                ActiveLightingPresetId = manifest.Lighting?.ActivePresetId,
                // Per approved design decision: default Light to OFF on already-lit player plates so they aren't double-darkened!
                UseDynamicLighting = false,
                UseDaylightPlate = false,
                UseDynamicLosFog = false
            };

            // Populate DM encounter pins cleanly with sub-pixel coordinate mapping per level
            foreach (var lv in manifest.Levels)
            {
                if (lv.DmNotes is null) continue;
                foreach (var n in lv.DmNotes)
                {
                    scene.DmPins.Add(new DmPinModel
                    {
                        SourceNoteId = n.Id,
                        PinNumber = n.PinNumber,
                        FloorNumber = n.FloorNumber,
                        Code = n.PinNumber > 0 ? $"#{n.PinNumber}" : "1",
                        Badge = n.Badge,
                        Title = n.Title,
                        Notes = n.Body ?? "",
                        ReadAloud = n.ReadAloud ?? "",
                        Aliases = n.Aliases is not null ? [.. n.Aliases] : new(),
                        Tags = n.Tags is not null ? [.. n.Tags] : new(),
                        ColorHex = string.IsNullOrWhiteSpace(n.ColorHex) ? "#FFD166" : n.ColorHex,
                        RevealedToPlayers = n.RevealedToPlayers,
                        LevelId = lv.Id,
                        LinkedDocId = n.LinkedDocId,
                        MapX = n.X * scaleX,
                        MapY = n.Y * scaleY
                    });
                }
            }

            return new DcvttArchiveSummary(scene, manifest, thumbBmp);
        }, ct);
    }

    public static async Task<LoadedMapAsset?> DecodeFloorPlateAsync(
        string filePath,
        string? zipRelPath,
        CancellationToken ct = default,
        int maxPlateDimension = 0)
    {
        if (string.IsNullOrWhiteSpace(zipRelPath))
            return null;

        string normalized = NormalizeZipPath(zipRelPath);
        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var zip = ZipFile.OpenRead(filePath);
            var entry = FindEntry(zip, normalized)
                ?? throw new FileNotFoundException($"Missing plate '{normalized}' inside .dcvtt archive '{filePath}'.");

            int cap = entry.Length > 0 && entry.Length < 128 * 1024 * 1024 ? (int)entry.Length : 0;
            using var ms = cap > 0 ? new MemoryStream(cap) : new MemoryStream();
            using (var es = entry.Open())
            {
                es.CopyTo(ms);
            }
            ms.Position = 0;

            return MapAssetService.LoadFromStreamSync(ms, ct, maxPlateDimension, createThumbnail: false);
        }, ct);
    }

    public static IReadOnlyList<DcvttLevelEntry> ResolveCompositeStack(
        DcvttManifestV1 manifest,
        DcvttLevelEntry target)
    {
        if (string.Equals(manifest.PlateMode, "stacked", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(manifest.Mode, "world", StringComparison.OrdinalIgnoreCase))
        {
            return [target];
        }

        var ordered = SortLevelsBottomUp(manifest.Levels);
        string kind = (target.Kind ?? "ground").ToLowerInvariant();

        if (kind == "underground")
        {
            return [target];
        }

        if (kind == "ground")
        {
            var stack = ordered
                .Where(l => string.Equals(l.Kind, "ground", StringComparison.OrdinalIgnoreCase) && l.Order <= target.Order)
                .ToList();
            if (!stack.Contains(target)) stack.Add(target);
            return stack;
        }

        if (kind == "upper")
        {
            var stack = ordered
                .Where(l =>
                    string.Equals(l.Kind, "ground", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(l.Kind, "upper", StringComparison.OrdinalIgnoreCase) &&
                     (l.ElevationFt < target.ElevationFt || l.Id == target.Id ||
                      (Math.Abs(l.ElevationFt - target.ElevationFt) < 0.001 && l.Order <= target.Order))))
                .ToList();
            if (!stack.Contains(target)) stack.Add(target);
            return stack;
        }

        if (kind == "roof")
        {
            var stack = ordered
                .Where(l =>
                    string.Equals(l.Kind, "ground", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(l.Kind, "upper", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(l.Kind, "roof", StringComparison.OrdinalIgnoreCase) && l.Order <= target.Order))
                .ToList();
            if (!stack.Contains(target)) stack.Add(target);
            return stack;
        }

        // sky (e.g., Sky 1, Sky 2, Sky 3) -> composite ground + upper + roof + lower/active sky decks
        var skyStack = ordered
            .Where(l =>
                string.Equals(l.Kind, "ground", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(l.Kind, "upper", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(l.Kind, "roof", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(l.Kind, "sky", StringComparison.OrdinalIgnoreCase) &&
                 (l.ElevationFt < target.ElevationFt || l.Id == target.Id ||
                  (Math.Abs(l.ElevationFt - target.ElevationFt) < 0.001 && l.Order <= target.Order))))
            .ToList();
        if (!skyStack.Contains(target)) skyStack.Add(target);
        return skyStack;
    }

    public static (List<RuntimeWallSegment> Walls, List<RuntimePortalModel> Portals, List<RuntimeLightModel> Lights)
        ConvertLevelVttToPixels(
            DcvttManifestV1 manifest,
            DcvttLevelEntry level,
            int plateWidthPx,
            int plateHeightPx)
    {
        var walls = new List<RuntimeWallSegment>();
        var portals = new List<RuntimePortalModel>();
        var lights = new List<RuntimeLightModel>();

        if (level.Vtt is null || manifest.Canvas is null)
            return (walls, portals, lights);

        double scaleX = plateWidthPx / Math.Max(0.0001, manifest.Canvas.WidthCells);
        double scaleY = plateHeightPx / Math.Max(0.0001, manifest.Canvas.HeightCells);
        double avgScale = (scaleX + scaleY) * 0.5;

        foreach (var w in level.Vtt.Walls)
        {
            walls.Add(new RuntimeWallSegment(
                new Point2D(w.A.X * scaleX, w.A.Y * scaleY),
                new Point2D(w.B.X * scaleX, w.B.Y * scaleY),
                w.BlocksLight,
                w.BlocksMove,
                string.IsNullOrWhiteSpace(w.Source) ? "wall" : w.Source));
        }

        foreach (var p in level.Vtt.Portals)
        {
            Point2D pos = new(p.Position.X * scaleX, p.Position.Y * scaleY);
            Point2D b0 = p.Bounds.Count >= 1
                ? new Point2D(p.Bounds[0].X * scaleX, p.Bounds[0].Y * scaleY)
                : pos;
            Point2D b1 = p.Bounds.Count >= 2
                ? new Point2D(p.Bounds[1].X * scaleX, p.Bounds[1].Y * scaleY)
                : pos;

            portals.Add(new RuntimePortalModel
            {
                Id = string.IsNullOrWhiteSpace(p.Id) ? Guid.NewGuid().ToString("N") : p.Id,
                Kind = string.IsNullOrWhiteSpace(p.Kind) ? "door" : p.Kind,
                Position = pos,
                BoundA = b0,
                BoundB = b1,
                RotationRad = p.RotationRad,
                WidthPx = Math.Max(8.0, p.WidthCells * avgScale),
                Closed = p.Closed,
                Locked = p.Locked,
                BlocksLightWhenClosed = p.BlocksLightWhenClosed,
                SwingInvert = p.SwingInvert ?? false,
                HingeFlip = p.HingeFlip ?? false
            });
        }

        foreach (var lt in level.Vtt.Lights)
        {
            lights.Add(new RuntimeLightModel
            {
                Id = string.IsNullOrWhiteSpace(lt.Id) ? Guid.NewGuid().ToString("N") : lt.Id,
                Name = string.IsNullOrWhiteSpace(lt.Name) ? "Light" : lt.Name,
                Position = new Point2D(lt.Position.X * scaleX, lt.Position.Y * scaleY),
                RangeCells = Math.Max(0.1, lt.Range),
                RangePx = Math.Max(8.0, lt.Range * avgScale),
                Intensity = Math.Clamp(lt.Intensity, 0.0, 2.5),
                ColorHex = string.IsNullOrWhiteSpace(lt.ColorHex) ? "#FFB854" : lt.ColorHex,
                CastShadows = lt.CastShadows,
                ConeAngleDeg = Math.Clamp(lt.ConeAngleDeg, 1.0, 360.0),
                DirectionRad = lt.DirectionRad,
                Flicker = lt.Flicker
            });
        }

        return (walls, portals, lights);
    }

    public static List<DcvttLevelEntry> SortLevelsBottomUp(IEnumerable<DcvttLevelEntry> levels)
    {
        static int KindRank(string? k) => (k ?? "").ToLowerInvariant() switch
        {
            "underground" => 0,
            "ground" => 1,
            "upper" => 2,
            "roof" => 3,
            "sky" => 4,
            _ => 1
        };

        return levels
            .OrderBy(l => l.Order)
            .ThenBy(l => KindRank(l.Kind))
            .ThenBy(l => l.ElevationFt)
            .ToList();
    }

    public static GridType MapGridType(string? rawType) => (rawType ?? "").ToLowerInvariant() switch
    {
        "hex_flat" => GridType.HexFlatTop,
        "hex_pointy" => GridType.HexPointyTop,
        "lat_lon" => GridType.LatLon,
        _ => GridType.Square
    };

    private static ZipArchiveEntry? FindEntry(ZipArchive zip, string normalizedPath)
    {
        var exact = zip.GetEntry(normalizedPath);
        if (exact is not null) return exact;

        return zip.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), normalizedPath, StringComparison.OrdinalIgnoreCase));
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static MemoryStream ReadEntryBytesToStream(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        return ms;
    }
}
