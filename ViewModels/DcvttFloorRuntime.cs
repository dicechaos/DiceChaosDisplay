using System.Collections.ObjectModel;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;

namespace DiceChaosDisplay.ViewModels;

/// <summary>
/// Isolated runtime state for a single floor/realm inside a `.dcvtt` multi-floor bundle.
/// Owns its own FogEngine, DynamicLightingEngine, walls, interactive portals, lights, and lazy plate caches.
/// </summary>
public sealed class DcvttFloorRuntime : ObservableObject
{
    private bool _isDmActive;
    private bool _isTvActive;
    private bool _isDecodingPlate;
    private bool _includeExteriorInLos;

    public DcvttLevelEntry Entry { get; }
    public string Id => Entry.Id;
    public int Order => Entry.Order;
    public string ShortCode => Entry.ShortCode;
    public string Name => Entry.Name;
    public string Kind => Entry.Kind;
    public double ElevationFt => Entry.ElevationFt;
    public double ElevationTopFt => Entry.ElevationTopFt;
    public bool IsTransparent => Entry.IsTransparent;
    public string AccentColorHex => string.IsNullOrWhiteSpace(Entry.AccentColorHex) ? "#F59E0B" : Entry.AccentColorHex!;

    public string ElevationBadge =>
        Entry.ElevationFt > 0 ? $"+{Entry.ElevationFt:0}ft"
        : (Entry.ElevationFt < 0 ? $"{Entry.ElevationFt:0}ft" : "0ft");

    public bool HasDaylightPlate => !string.IsNullOrWhiteSpace(Entry.Images?.Daylight);
    public bool HasDmReferencePlate => !string.IsNullOrWhiteSpace(Entry.Images?.DmReference);

    public LoadedMapAsset? PlayerAsset { get; set; }
    public LoadedMapAsset? DaylightAsset { get; set; }
    public LoadedMapAsset? DmReferenceAsset { get; set; }

    public FogEngine? FogEngine { get; set; }
    public DynamicLightingEngine? LightingEngine { get; set; }

    public List<RuntimeWallSegment> Walls { get; } = new();
    public ObservableCollection<RuntimePortalModel> Portals { get; } = new();
    public List<RuntimeLightModel> Lights { get; } = new();
    public bool HasFlickerLights { get; private set; }
    public int PortalStateVersion { get; private set; }

    public DateTime LastAccessedUtc { get; set; } = DateTime.UtcNow;

    public bool IsDmActive
    {
        get => _isDmActive;
        set => SetProperty(ref _isDmActive, value);
    }

    public bool IsTvActive
    {
        get => _isTvActive;
        set => SetProperty(ref _isTvActive, value);
    }

    public bool IsDecodingPlate
    {
        get => _isDecodingPlate;
        set => SetProperty(ref _isDecodingPlate, value);
    }

    public bool IncludeExteriorInLos
    {
        get => _includeExteriorInLos;
        set => SetProperty(ref _includeExteriorInLos, value);
    }

    public bool HasAnyDecodedPlate =>
        PlayerAsset is not null || DaylightAsset is not null || DmReferenceAsset is not null;

    public DcvttFloorRuntime(
        DcvttLevelEntry entry,
        DcvttManifestV1 manifest,
        DcvttFloorStatePersistence? savedFloorState = null)
    {
        Entry = entry;
        int pw = Math.Max(1, manifest.Canvas?.PixelWidth ?? 1920);
        int ph = Math.Max(1, manifest.Canvas?.PixelHeight ?? 1080);

        var (walls, portals, lights) = DcvttImportService.ConvertLevelVttToPixels(manifest, entry, pw, ph);
        Walls.AddRange(walls);

        foreach (var p in portals)
        {
            if (savedFloorState is not null)
            {
                if (savedFloorState.PortalClosedStates.TryGetValue(p.Id, out bool savedClosed))
                    p.Closed = savedClosed;
                if (savedFloorState.PortalLockedStates.TryGetValue(p.Id, out bool savedLocked))
                    p.Locked = savedLocked;
                if (savedFloorState.PortalBlocksLightStates.TryGetValue(p.Id, out bool savedBlocksLight))
                    p.BlocksLightWhenClosed = savedBlocksLight;
            }
            Portals.Add(p);
        }

        Lights.AddRange(lights);
        HasFlickerLights = Lights.Any(l => l.Flicker);
        _includeExteriorInLos = savedFloorState?.IncludeExteriorInLos
            ?? !string.Equals(entry.Kind, "underground", StringComparison.OrdinalIgnoreCase);
    }

    public void NotifyPortalGeometryChanged()
    {
        PortalStateVersion++;
    }

    public LoadedMapAsset? GetBestAssetForView(bool isDmView, bool useDaylightPlate, bool useDmReferencePlate)
    {
        if (isDmView && useDmReferencePlate && DmReferenceAsset is not null)
            return DmReferenceAsset;
        if (useDaylightPlate && DaylightAsset is not null)
            return DaylightAsset;
        return PlayerAsset ?? DaylightAsset ?? (isDmView ? DmReferenceAsset : null);
    }

    public string? GetTargetZipPath(bool preferDaylight, bool preferDmReference)
    {
        if (preferDmReference && !string.IsNullOrWhiteSpace(Entry.Images?.DmReference))
            return Entry.Images.DmReference;
        if (preferDaylight && !string.IsNullOrWhiteSpace(Entry.Images?.Daylight))
            return Entry.Images.Daylight;
        return Entry.Images?.Player;
    }

    public void ReleasePlateAssets()
    {
        PlayerAsset = null;
        DaylightAsset = null;
        DmReferenceAsset = null;
    }

    public void DisposeAll()
    {
        ReleasePlateAssets();
        FogEngine = null;
        LightingEngine?.Dispose();
        LightingEngine = null;
    }
}
