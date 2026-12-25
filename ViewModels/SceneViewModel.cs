using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;

namespace DiceChaosDisplay.ViewModels;

public sealed record SceneHistoryEntry(
    bool IsFogStep,
    string Description,
    Action? UndoAction = null,
    Action? RedoAction = null,
    FogEngine? TargetFogEngine = null);

public sealed record CompositeLayerRenderItem(
    DcvttFloorRuntime Floor,
    LoadedMapAsset Asset,
    bool IsTransparent);

public sealed class SceneViewModel : ObservableObject, IDisposable
{
    private BitmapSource? _thumbnail;
    private LoadedMapAsset? _loadedAsset;
    private VideoMapInstance? _videoInstance;
    private FogEngine? _fogEngine;
    private bool _isLoading;
    private bool _isStaged;
    private bool _isLiveOnTv;
    private bool _isTvPowerOn;
    private string? _loadError;

    // Multi-floor .dcvtt state
    private DcvttManifestV1? _dcvttManifest;
    private DcvttFloorRuntime? _dmActiveFloor;
    private DcvttFloorRuntime? _tvActiveFloor;
    private bool _syncTvFloor = true;
    private bool _useDaylightPlate;
    private bool _useDmReferencePlate;
    private bool _isDynamicLightingEnabled;
    private bool _useDynamicLosFog;
    private DcvttLightingPreset? _activeLightingPreset;
    private string _worldLabelSearchQuery = "";

    private PerformanceBudget _performanceBudget =
        PerformanceProfileService.BuildBudget(PerformanceMode.Balanced, staticLightsEnabled: false);
    private int _maxPlateDimension;

    private readonly Stack<SceneHistoryEntry> _undoHistory = new();
    private readonly Stack<SceneHistoryEntry> _redoHistory = new();
    private readonly SemaphoreSlim _floorLoadLock = new(1, 1);

    public MapScene Model { get; }

    public ObservableCollection<FogRoomRegion> Rooms { get; }
    public ObservableCollection<TokenMarkerModel> Tokens { get; }
    public ObservableCollection<AoeTemplateModel> AoeTemplates { get; }
    public ObservableCollection<DmPinModel> DmPins { get; }
    public ObservableCollection<PencilStrokeModel> PencilStrokes { get; }

    public ObservableCollection<DcvttFloorRuntime> Floors { get; } = new();
    public ObservableCollection<DcvttFloorRuntime> FloorsTopDown { get; } = new();
    public ObservableCollection<DcvttLightingPreset> LightingPresets { get; } = new();
    public ObservableCollection<DcvttWorldLabel> WorldLabels { get; } = new();
    public ObservableCollection<DcvttWorldLabel> FilteredWorldLabels { get; } = new();
    public ObservableCollection<DcvttSubMapPin> WorldSubMapPins { get; } = new();

    public Guid Id => Model.Id;

    public string Name
    {
        get => Model.Name;
        set
        {
            if (Model.Name != value)
            {
                Model.Name = value;
                OnPropertyChanged();
            }
        }
    }

    public SceneMediaType MediaType => Model.MediaType;
    public GridSettings Grid => Model.Grid;

    public int PixelWidth => Model.PixelWidth > 0 ? Model.PixelWidth : (_loadedAsset?.PixelWidth ?? _videoInstance?.PixelWidth ?? 1920);
    public int PixelHeight => Model.PixelHeight > 0 ? Model.PixelHeight : (_loadedAsset?.PixelHeight ?? _videoInstance?.PixelHeight ?? 1080);

    public string DimensionsBadge
    {
        get
        {
            string dim = $"{PixelWidth}×{PixelHeight}";
            return MediaType switch
            {
                SceneMediaType.VideoMap => dim + " • VIDEO",
                SceneMediaType.UvttBundle => dim + " • UVTT",
                SceneMediaType.DcvttBundle => IsWorldMode
                    ? dim + " • ATLAS"
                    : dim + (Floors.Count > 1 ? $" • {Floors.Count}F DCVTT" : " • DCVTT"),
                _ => dim
            };
        }
    }

    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    public LoadedMapAsset? LoadedAsset
    {
        get => _loadedAsset;
        private set => SetProperty(ref _loadedAsset, value);
    }

    public VideoMapInstance? VideoInstance
    {
        get => _videoInstance;
        private set => SetProperty(ref _videoInstance, value);
    }

    /// <summary>
    /// Returns the active FogEngine for the DM's currently active floor (or single-floor FogEngine).
    /// Guarantees existing Fog tools &amp; Undo/Redo remain isolated per `.dcvtt` floor!
    /// </summary>
    public FogEngine? FogEngine
    {
        get => IsDcvttScene ? _dmActiveFloor?.FogEngine : _fogEngine;
        private set
        {
            _fogEngine = value;
            OnPropertyChanged();
        }
    }

    public bool IsDcvttScene => Model.MediaType == SceneMediaType.DcvttBundle;
    public bool IsMultiFloor => Floors.Count > 1;
    public bool IsWorldMode => string.Equals(_dcvttManifest?.Mode, "world", StringComparison.OrdinalIgnoreCase);

    public DcvttManifestV1? DcvttManifest
    {
        get => _dcvttManifest;
        private set
        {
            if (SetProperty(ref _dcvttManifest, value))
            {
                OnPropertyChanged(nameof(IsWorldMode));
                OnPropertyChanged(nameof(DimensionsBadge));
                OnPropertyChanged(nameof(CalibrationBadgeText));
                OnPropertyChanged(nameof(HasCalibrationBadge));
                OnPropertyChanged(nameof(WorldScaleSummary));
            }
        }
    }

    public DcvttFloorRuntime? DmActiveFloor
    {
        get => _dmActiveFloor;
        private set
        {
            if (ReferenceEquals(_dmActiveFloor, value)) return;
            if (_dmActiveFloor is not null) _dmActiveFloor.IsDmActive = false;
            _dmActiveFloor = value;
            if (_dmActiveFloor is not null)
            {
                _dmActiveFloor.IsDmActive = true;
                _dmActiveFloor.LastAccessedUtc = DateTime.UtcNow;
                Model.ActiveDcvttLevelId = _dmActiveFloor.Id;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(FogEngine));
            OnPropertyChanged(nameof(ActiveFloorHasPortals));
            OnPropertyChanged(nameof(HasVttWalls));
            OnPropertyChanged(nameof(DynamicLosIncludeExterior));
            RaiseVisualInvalidated(_syncTvFloor ? ViewportRepaintTarget.Both : ViewportRepaintTarget.Dm);
        }
    }

    public DcvttFloorRuntime? TvActiveFloor
    {
        get => _tvActiveFloor;
        private set
        {
            if (ReferenceEquals(_tvActiveFloor, value)) return;
            if (_tvActiveFloor is not null) _tvActiveFloor.IsTvActive = false;
            _tvActiveFloor = value;
            if (_tvActiveFloor is not null)
            {
                _tvActiveFloor.IsTvActive = true;
                _tvActiveFloor.LastAccessedUtc = DateTime.UtcNow;
            }
            OnPropertyChanged();
            RaiseVisualInvalidated();
        }
    }

    public bool SyncTvFloor
    {
        get => _syncTvFloor;
        set
        {
            if (SetProperty(ref _syncTvFloor, value) && value && _dmActiveFloor is not null)
            {
                _ = SelectFloorAsync(_dmActiveFloor.Id, affectDm: true, affectTv: true);
            }
        }
    }

    public bool HasAnyDaylightPlate => Floors.Any(f => f.HasDaylightPlate);
    public bool HasAnyDmReferencePlate => Floors.Any(f => f.HasDmReferencePlate);

    public bool UseDaylightPlate
    {
        get => _useDaylightPlate;
        set
        {
            if (SetProperty(ref _useDaylightPlate, value))
            {
                Model.UseDaylightPlate = value;
                if (value && !_isDynamicLightingEnabled && HasAnyDaylightPlate)
                {
                    IsDynamicLightingEnabled = true;
                }
                _ = EnsureActiveStacksLoadedAsync();
                RaiseVisualInvalidated();
            }
        }
    }

    public bool UseDmReferencePlate
    {
        get => _useDmReferencePlate;
        set
        {
            if (SetProperty(ref _useDmReferencePlate, value))
            {
                _ = EnsureActiveStacksLoadedAsync();
                RaiseVisualInvalidated(ViewportRepaintTarget.Dm);
            }
        }
    }

    public bool IsDynamicLightingEnabled
    {
        get => _isDynamicLightingEnabled;
        set
        {
            if (SetProperty(ref _isDynamicLightingEnabled, value))
            {
                Model.UseDynamicLighting = value;
                if (value)
                {
                    EnsureLightingEnginesInitialized();
                }
                OnPropertyChanged(nameof(HasActiveLightingPresets));
                RaiseVisualInvalidated();
            }
        }
    }

    public bool UseDynamicLosFog
    {
        get => _useDynamicLosFog;
        set
        {
            if (SetProperty(ref _useDynamicLosFog, value))
            {
                Model.UseDynamicLosFog = value;
                if (value)
                {
                    EnsureLightingEnginesInitialized();
                }
                RaiseVisualInvalidated();
            }
        }
    }

    public bool HasLightingPresets => IsDcvttScene && LightingPresets.Count > 0;
    public bool ActiveFloorHasPortals => IsDcvttScene && (DmActiveFloor?.Portals.Count ?? 0) > 0;
    public bool HasVttWalls => IsDcvttScene && (DmActiveFloor?.Walls.Count ?? 0) > 0;

    public bool DynamicLosIncludeExterior
    {
        get => DmActiveFloor?.IncludeExteriorInLos ?? false;
        set
        {
            if (DmActiveFloor is not { } floor || floor.IncludeExteriorInLos == value) return;
            floor.IncludeExteriorInLos = value;
            floor.LightingEngine?.InvalidateCache();
            OnPropertyChanged();
            RaiseVisualInvalidated();
        }
    }

    public bool GetEffectiveLosIncludeExterior(bool isDmView) =>
        GetActiveFloorForView(isDmView)?.IncludeExteriorInLos ?? false;

    public bool HasActiveLightingPresets =>
        IsDcvttScene && _isDynamicLightingEnabled && LightingPresets.Count > 0;

    public DcvttLightingPreset? ActiveLightingPreset
    {
        get => _activeLightingPreset;
        set
        {
            if (SetProperty(ref _activeLightingPreset, value) && value is not null)
            {
                Model.ActiveLightingPresetId = value.Id;
                if (!_isDynamicLightingEnabled)
                {
                    IsDynamicLightingEnabled = true;
                }
                RaiseVisualInvalidated();
            }
        }
    }

    public string CalibrationBadgeText
    {
        get
        {
            if (_dcvttManifest?.Canvas?.TvCalibration is not { } cal) return "";
            string resTag = cal.ResolutionWidth >= 3800 ? "4K"
                : cal.ResolutionWidth >= 2500 ? "1440p"
                : "1080p";
            return $"{cal.DiagonalInches:0.#}\" {resTag} · 1\" ({cal.ExactPpi:0.##} PPI)";
        }
    }

    public bool HasCalibrationBadge => !string.IsNullOrWhiteSpace(CalibrationBadgeText);

    public string WorldScaleSummary
    {
        get
        {
            if (!IsWorldMode || _dcvttManifest?.World is not { } w) return "";
            string scaleStr = w.ScaleBar is { } sb
                ? $"1 cell = {sb.MilesPerCell:0.#} {sb.Unit}"
                : $"{Grid.FeetPerCell:0.#} {Grid.CellScaleUnit}/cell";
            double mpDay = ViewportMath.GetMilesPerDay(w.TravelMode, w.TravelCustomMilesPerDay);
            string paceStr = string.IsNullOrWhiteSpace(w.TravelMode) ? "walk" : w.TravelMode;
            return $"{scaleStr} • {paceStr} ({mpDay:0.#} mi/day)";
        }
    }

    public string WorldLabelSearchQuery
    {
        get => _worldLabelSearchQuery;
        set
        {
            if (SetProperty(ref _worldLabelSearchQuery, value))
                RebuildFilteredWorldLabels();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public bool IsStaged
    {
        get => _isStaged;
        set => SetProperty(ref _isStaged, value);
    }

    public bool IsLiveOnTv
    {
        get => _isLiveOnTv;
        set
        {
            if (SetProperty(ref _isLiveOnTv, value))
            {
                OnPropertyChanged(nameof(IsActivelyBroadcasting));
                OnPropertyChanged(nameof(IsQueuedWhileTvOff));
            }
        }
    }

    public bool IsTvPowerOn
    {
        get => _isTvPowerOn;
        set
        {
            if (SetProperty(ref _isTvPowerOn, value))
            {
                OnPropertyChanged(nameof(IsActivelyBroadcasting));
                OnPropertyChanged(nameof(IsQueuedWhileTvOff));
            }
        }
    }

    public bool IsActivelyBroadcasting => _isLiveOnTv && _isTvPowerOn;
    public bool IsQueuedWhileTvOff => _isLiveOnTv && !_isTvPowerOn;

    public string? LoadError
    {
        get => _loadError;
        private set => SetProperty(ref _loadError, value);
    }

    public bool CanUndo => _undoHistory.Count > 0;
    public bool CanRedo => _redoHistory.Count > 0;

    public bool IsHydrated
    {
        get
        {
            if (IsDcvttScene)
            {
                return _dcvttManifest is not null &&
                       DmActiveFloor?.FogEngine is not null &&
                       GetCompositeStackForView(isDmView: true).Count > 0;
            }
            return (_loadedAsset is not null || _videoInstance is not null) && _fogEngine is not null;
        }
    }

    public event EventHandler<ViewportRepaintTarget>? VisualContentInvalidated;
    public event EventHandler? HistoryChanged;

    public void ApplyPerformanceBudget(PerformanceBudget budget, int maxPlateDimension)
    {
        bool capChanged = _maxPlateDimension != maxPlateDimension;
        _performanceBudget = budget;
        _maxPlateDimension = maxPlateDimension;

        _videoInstance?.ConfigurePerformance(budget.MaxVideoFps, budget.MaxLibVlcDecodeDimension);

        if (IsDcvttScene && _dcvttManifest is not null)
        {
            var protectedIds = new HashSet<string>(StringComparer.Ordinal);
            void CollectIds(DcvttFloorRuntime? active)
            {
                if (active is null) return;
                foreach (var entry in DcvttImportService.ResolveCompositeStack(_dcvttManifest, active.Entry))
                    protectedIds.Add(entry.Id);
            }
            CollectIds(DmActiveFloor);
            CollectIds(TvActiveFloor);
            EvictDistantFloorPlates(protectedIds);

            // Resize active floor lighting engines symmetrically across portrait & landscape maps
            // when switching Balanced <-> Eco (handles BOTH 1024->640 shrink AND 640->1024 recovery!)
            int targetMax = Math.Clamp(budget.LightmapMaxDimension, 256, DynamicLightingEngine.MaxLightmapDimension);
            int desiredLongEdge = Math.Min(Math.Max(PixelWidth, PixelHeight), targetMax);
            foreach (var f in Floors)
            {
                if (f.LightingEngine is not null)
                {
                    int currentLongEdge = Math.Max(f.LightingEngine.LightmapWidth, f.LightingEngine.LightmapHeight);
                    if (Math.Abs(currentLongEdge - desiredLongEdge) > 2)
                    {
                        f.LightingEngine.Dispose();
                        f.LightingEngine = null;
                    }
                }
            }
            if (_isDynamicLightingEnabled || _useDynamicLosFog)
            {
                EnsureLightingEnginesInitialized();
            }

            if (capChanged)
            {
                // Release inactive floor assets so future loads use the new TV display cap
                foreach (var f in Floors)
                {
                    if (!protectedIds.Contains(f.Id))
                        f.ReleasePlateAssets();
                }
            }
        }
    }

    public SceneViewModel(MapScene model, LoadedMapAsset? preloadedAsset = null, DcvttArchiveSummary? dcvttSummary = null)
    {
        Model = model;
        Rooms = new ObservableCollection<FogRoomRegion>(model.Rooms);
        Tokens = new ObservableCollection<TokenMarkerModel>(model.Tokens);
        AoeTemplates = new ObservableCollection<AoeTemplateModel>(model.AoeTemplates);
        DmPins = new ObservableCollection<DmPinModel>(model.DmPins);
        PencilStrokes = new ObservableCollection<PencilStrokeModel>(model.PencilStrokes);

        Rooms.CollectionChanged += (_, _) => OnPropertyChanged(nameof(RoomsCountText));
        Tokens.CollectionChanged += (_, _) => OnPropertyChanged(nameof(TokensCountText));
        AoeTemplates.CollectionChanged += (_, _) => OnPropertyChanged(nameof(AoeCountText));
        DmPins.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PinsCountText));
        PencilStrokes.CollectionChanged += (_, _) => OnPropertyChanged(nameof(SketchesCountText));

        Model.Grid.PropertyChanged += (_, _) => RaiseVisualInvalidated();

        if (dcvttSummary is not null)
        {
            Thumbnail = dcvttSummary.Thumbnail;
            InitializeDcvttStructure(dcvttSummary.Manifest);
        }
        else if (preloadedAsset is not null)
        {
            ApplyLoadedAsset(preloadedAsset);
        }
    }

    public string RoomsCountText => $"{Rooms.Count}";
    public string TokensCountText => $"{Tokens.Count}";
    public string AoeCountText => $"{AoeTemplates.Count}";
    public string PinsCountText => $"{DmPins.Count}";
    public string SketchesCountText => $"{PencilStrokes.Count}";

    #region .dcvtt Multi-Floor Architecture & Compositing Stack

    private void InitializeDcvttStructure(DcvttManifestV1 manifest)
    {
        DcvttManifest = manifest;

        Floors.Clear();
        FloorsTopDown.Clear();
        LightingPresets.Clear();
        WorldLabels.Clear();
        WorldSubMapPins.Clear();

        var ordered = DcvttImportService.SortLevelsBottomUp(manifest.Levels);
        foreach (var lv in ordered)
        {
            Model.DcvttFloorStates.TryGetValue(lv.Id, out var savedState);
            var runtime = new DcvttFloorRuntime(lv, manifest, savedState);
            Floors.Add(runtime);
        }

        for (int i = Floors.Count - 1; i >= 0; i--)
        {
            FloorsTopDown.Add(Floors[i]);
        }

        if (manifest.Lighting?.Presets is not null)
        {
            foreach (var p in manifest.Lighting.Presets)
                LightingPresets.Add(p);
        }

        string? desiredPresetId = !string.IsNullOrWhiteSpace(Model.ActiveLightingPresetId)
            ? Model.ActiveLightingPresetId
            : manifest.Lighting?.ActivePresetId;
        _activeLightingPreset = LightingPresets.FirstOrDefault(p => p.Id == desiredPresetId) ?? LightingPresets.FirstOrDefault();

        _useDaylightPlate = Model.UseDaylightPlate && HasAnyDaylightPlate;
        _isDynamicLightingEnabled = Model.UseDynamicLighting;
        _useDynamicLosFog = Model.UseDynamicLosFog;

        if (manifest.World is { } w)
        {
            foreach (var lbl in w.Labels) WorldLabels.Add(lbl);
            foreach (var pin in w.SubMapPins) WorldSubMapPins.Add(pin);
        }
        RebuildFilteredWorldLabels();

        string startId = !string.IsNullOrWhiteSpace(Model.ActiveDcvttLevelId)
            ? Model.ActiveDcvttLevelId!
            : manifest.ActiveLevelId;

        var initialFloor = Floors.FirstOrDefault(f => f.Id == startId) ?? Floors.FirstOrDefault();
        DmActiveFloor = initialFloor;
        TvActiveFloor = initialFloor;

        OnPropertyChanged(nameof(ActiveLightingPreset));
        OnPropertyChanged(nameof(IsMultiFloor));
        OnPropertyChanged(nameof(IsDcvttScene));
        OnPropertyChanged(nameof(IsWorldMode));
        OnPropertyChanged(nameof(HasAnyDaylightPlate));
        OnPropertyChanged(nameof(HasAnyDmReferencePlate));
        OnPropertyChanged(nameof(HasLightingPresets));
        OnPropertyChanged(nameof(HasActiveLightingPresets));
        OnPropertyChanged(nameof(ActiveFloorHasPortals));
        OnPropertyChanged(nameof(HasVttWalls));
        OnPropertyChanged(nameof(DynamicLosIncludeExterior));
        OnPropertyChanged(nameof(DimensionsBadge));
        OnPropertyChanged(nameof(CalibrationBadgeText));
        OnPropertyChanged(nameof(HasCalibrationBadge));
        OnPropertyChanged(nameof(WorldScaleSummary));
    }

    public async Task SelectFloorAsync(
        string levelId,
        bool affectDm = true,
        bool affectTv = true,
        CancellationToken ct = default)
    {
        if (!IsDcvttScene || _dcvttManifest is null) return;
        var target = Floors.FirstOrDefault(f => f.Id == levelId);
        if (target is null) return;

        if (affectDm) DmActiveFloor = target;
        if (affectTv || SyncTvFloor) TvActiveFloor = target;

        await EnsureActiveStacksLoadedAsync(ct);

        if (_isDynamicLightingEnabled || _useDynamicLosFog)
        {
            EnsureLightingEnginesInitialized();
        }

        _ = PrefetchAdjacentFloorsAsync(target);
        RaiseVisualInvalidated();
    }

    public async Task EnsureActiveStacksLoadedAsync(CancellationToken ct = default)
    {
        if (!IsDcvttScene || _dcvttManifest is null || !File.Exists(Model.MediaFilePath))
            return;

        await _floorLoadLock.WaitAsync(ct);
        try
        {
            var requiredFloors = new List<(DcvttFloorRuntime Floor, bool NeedDaylight, bool NeedDmRef)>();
            var protectedIds = new HashSet<string>(StringComparer.Ordinal);

            void CollectForView(DcvttFloorRuntime? active, bool isDm)
            {
                if (active is null) return;
                foreach (var entry in DcvttImportService.ResolveCompositeStack(_dcvttManifest, active.Entry))
                {
                    var rt = Floors.FirstOrDefault(f => f.Id == entry.Id);
                    if (rt is null) continue;
                    protectedIds.Add(rt.Id);
                    requiredFloors.Add((rt, _useDaylightPlate && rt.HasDaylightPlate, isDm && _useDmReferencePlate && rt.HasDmReferencePlate));
                }
            }

            CollectForView(DmActiveFloor, true);
            CollectForView(TvActiveFloor, false);

            foreach (var (floor, needDaylight, needDmRef) in requiredFloors)
            {
                ct.ThrowIfCancellationRequested();
                EnsureFloorFogInitialized(floor);
                await EnsureFloorVariantPlateLoadedAsync(floor, needDaylight, needDmRef, ct);
            }

            EvictDistantFloorPlates(protectedIds);
        }
        finally
        {
            _floorLoadLock.Release();
        }
    }

    private async Task EnsureFloorVariantPlateLoadedAsync(
        DcvttFloorRuntime floor,
        bool needDaylight,
        bool needDmRef,
        CancellationToken ct)
    {
        floor.LastAccessedUtc = DateTime.UtcNow;

        if (floor.PlayerAsset is null && !string.IsNullOrWhiteSpace(floor.Entry.Images?.Player))
        {
            floor.IsDecodingPlate = true;
            try
            {
                floor.PlayerAsset = await DcvttImportService.DecodeFloorPlateAsync(
                    Model.MediaFilePath,
                    floor.Entry.Images.Player,
                    ct,
                    _maxPlateDimension);
            }
            finally
            {
                floor.IsDecodingPlate = false;
            }
        }

        if (needDaylight && floor.DaylightAsset is null && !string.IsNullOrWhiteSpace(floor.Entry.Images?.Daylight))
        {
            floor.DaylightAsset = await DcvttImportService.DecodeFloorPlateAsync(
                Model.MediaFilePath,
                floor.Entry.Images.Daylight,
                ct,
                _maxPlateDimension);
        }

        if (needDmRef && floor.DmReferenceAsset is null && !string.IsNullOrWhiteSpace(floor.Entry.Images?.DmReference))
        {
            floor.DmReferenceAsset = await DcvttImportService.DecodeFloorPlateAsync(
                Model.MediaFilePath,
                floor.Entry.Images.DmReference,
                ct,
                _maxPlateDimension);
        }

        if (floor.PlayerAsset is not null)
        {
            Model.PixelWidth = floor.PlayerAsset.PixelWidth;
            Model.PixelHeight = floor.PlayerAsset.PixelHeight;
        }
    }

    private async Task PrefetchAdjacentFloorsAsync(DcvttFloorRuntime activeFloor)
    {
        if (!_performanceBudget.EnableAdjacentFloorPrefetch) return;
        if (!IsDcvttScene || _dcvttManifest is null || !File.Exists(Model.MediaFilePath)) return;

        var candidates = Floors
            .Where(f => Math.Abs(f.Order - activeFloor.Order) == 1 && f.PlayerAsset is null)
            .Take(1)
            .ToList();

        foreach (var neighbor in candidates)
        {
            try
            {
                await _floorLoadLock.WaitAsync();
                try
                {
                    if (neighbor.PlayerAsset is null && !string.IsNullOrWhiteSpace(neighbor.Entry.Images?.Player))
                    {
                        neighbor.PlayerAsset = await DcvttImportService.DecodeFloorPlateAsync(
                            Model.MediaFilePath,
                            neighbor.Entry.Images.Player,
                            default,
                            _maxPlateDimension);
                        neighbor.LastAccessedUtc = DateTime.UtcNow;
                    }
                }
                finally
                {
                    _floorLoadLock.Release();
                }
            }
            catch
            {
                // Best-effort prefetch
            }
        }
    }

    private void EvictDistantFloorPlates(HashSet<string> protectedFloorIds)
    {
        int maxCachedFloors = Math.Max(1, protectedFloorIds.Count + _performanceBudget.MaxExtraCachedFloors);
        var loadedFloors = Floors.Where(f => f.HasAnyDecodedPlate).ToList();
        if (loadedFloors.Count <= maxCachedFloors) return;

        int toEvict = loadedFloors.Count - maxCachedFloors;
        var victims = loadedFloors
            .Where(f => !protectedFloorIds.Contains(f.Id))
            .OrderBy(f => f.LastAccessedUtc)
            .Take(toEvict);

        foreach (var v in victims)
        {
            v.ReleasePlateAssets();
        }
    }

    private void EnsureFloorFogInitialized(DcvttFloorRuntime floor)
    {
        if (floor.FogEngine is not null) return;
        string? savedFog = Model.DcvttFloorStates.TryGetValue(floor.Id, out var st) ? st.FogMaskPngBase64 : null;
        floor.FogEngine = new FogEngine(PixelWidth, PixelHeight, savedFog, _performanceBudget.FogMaxDimension);
        OnPropertyChanged(nameof(FogEngine));
    }

    public void EnsureLightingEnginesInitialized()
    {
        if (!IsDcvttScene) return;
        foreach (var f in Floors)
        {
            if (f == DmActiveFloor || f == TvActiveFloor)
            {
                f.LightingEngine ??= new DynamicLightingEngine(PixelWidth, PixelHeight, _performanceBudget.LightmapMaxDimension);
            }
        }
    }

    public EffectiveLightingParams GetEffectiveLightingParams()
    {
        string color = _activeLightingPreset?.AmbientColorHex
            ?? _dcvttManifest?.Lighting?.AmbientColorHex
            ?? "#162038";
        double intensity = _activeLightingPreset?.AmbientIntensity
            ?? _dcvttManifest?.Lighting?.AmbientIntensity
            ?? 0.45;
        double softness = _dcvttManifest?.Lighting?.ShadowSoftness ?? 0.5;
        return new EffectiveLightingParams(color, intensity, softness);
    }

    public DcvttFloorRuntime? GetActiveFloorForView(bool isDmView) =>
        isDmView ? _dmActiveFloor : _tvActiveFloor;

    public IReadOnlyList<CompositeLayerRenderItem> GetCompositeStackForView(bool isDmView)
    {
        if (!IsDcvttScene || _dcvttManifest is null) return [];
        var active = GetActiveFloorForView(isDmView);
        if (active is null) return [];

        bool allowDmRef = isDmView && _useDmReferencePlate;
        var entries = DcvttImportService.ResolveCompositeStack(_dcvttManifest, active.Entry);
        var items = new List<CompositeLayerRenderItem>(entries.Count);

        foreach (var entry in entries)
        {
            var rt = Floors.FirstOrDefault(f => f.Id == entry.Id);
            if (rt is null) continue;
            var asset = rt.GetBestAssetForView(isDmView, _useDaylightPlate, allowDmRef);
            if (asset is not null)
            {
                items.Add(new CompositeLayerRenderItem(rt, asset, rt.IsTransparent));
            }
        }
        return items;
    }

    public FogEngine? GetFogEngineForView(bool isDmView)
    {
        if (IsDcvttScene)
        {
            return GetActiveFloorForView(isDmView)?.FogEngine;
        }
        return _fogEngine;
    }

    /// <summary>
    /// Strict spoiler isolation: when IsDcvttScene, returns pins ONLY for the active floor,
    /// AND when !isDmView, NEVER includes pins where RevealedToPlayers == false!
    /// </summary>
    public IEnumerable<DmPinModel> GetPinsForView(bool isDmView)
    {
        if (!IsDcvttScene)
        {
            return isDmView ? DmPins : [];
        }

        string? activeId = GetActiveFloorForView(isDmView)?.Id;
        return DmPins.Where(p =>
            (string.IsNullOrEmpty(p.LevelId) || string.Equals(p.LevelId, activeId, StringComparison.Ordinal)) &&
            (isDmView || p.RevealedToPlayers));
    }

    public IEnumerable<DcvttWorldLabel> GetWorldLabelsForView(bool isDmView)
    {
        if (!IsWorldMode) return [];
        string? activeId = GetActiveFloorForView(isDmView)?.Id;
        return WorldLabels.Where(l =>
            (string.IsNullOrEmpty(l.LevelId) || string.Equals(l.LevelId, activeId, StringComparison.Ordinal)) &&
            (isDmView || !l.DmOnly));
    }

    /// <summary>
    /// Strict floor &amp; spoiler isolation for World Atlas sub-map pins:
    /// restricts pins to the active floor for the target view, and hides DmOnly pins from Player TV.
    /// </summary>
    public IEnumerable<DcvttSubMapPin> GetWorldSubMapPinsForView(bool isDmView)
    {
        if (!IsWorldMode) return [];
        string? activeId = GetActiveFloorForView(isDmView)?.Id;
        return WorldSubMapPins.Where(sp =>
            (string.IsNullOrEmpty(sp.LevelId) || string.Equals(sp.LevelId, activeId, StringComparison.Ordinal)) &&
            (isDmView || !sp.DmOnly));
    }

    private void RebuildFilteredWorldLabels()
    {
        FilteredWorldLabels.Clear();
        string q = _worldLabelSearchQuery?.Trim() ?? "";
        foreach (var lbl in WorldLabels)
        {
            if (string.IsNullOrEmpty(q) ||
                lbl.Text.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                lbl.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredWorldLabels.Add(lbl);
            }
        }
    }

    #endregion

    #region Unified Scene Undo / Redo

    public void RecordFogHistoryStep(string description = "Fog Edit")
    {
        var targetFog = FogEngine;
        _undoHistory.Push(new SceneHistoryEntry(IsFogStep: true, description, TargetFogEngine: targetFog));
        if (targetFog is not null) TrimOverflowedFogHistory(targetFog);
        _redoHistory.Clear();
        RaiseHistoryChanged();
    }

    public void RecordCustomHistoryStep(string description, Action undoAction, Action redoAction, FogEngine? targetFogEngine = null)
    {
        _undoHistory.Push(new SceneHistoryEntry(IsFogStep: false, description, undoAction, redoAction, TargetFogEngine: targetFogEngine));
        if (targetFogEngine is not null) TrimOverflowedFogHistory(targetFogEngine);
        _redoHistory.Clear();
        RaiseHistoryChanged();
    }

    /// <summary>
    /// Keeps SceneViewModel._undoHistory 1:1 synchronized with FogEngine.MaxUndoSteps (25) per FogEngine,
    /// dropping the oldest evicted fog-backed history entry so Undo() never desyncs after >25 fog edits.
    /// </summary>
    private void TrimOverflowedFogHistory(FogEngine targetFog)
    {
        var items = _undoHistory.ToArray(); // [0] = newest (top), [^1] = oldest (bottom)
        int fogCount = 0;
        bool overflowed = false;

        for (int i = 0; i < items.Length; i++)
        {
            if (ReferenceEquals(items[i].TargetFogEngine, targetFog) && ++fogCount > FogEngine.MaxUndoSteps)
            {
                overflowed = true;
                break;
            }
        }

        if (!overflowed) return;

        var kept = new List<SceneHistoryEntry>(items.Length - 1);
        fogCount = 0;
        for (int i = 0; i < items.Length; i++)
        {
            if (ReferenceEquals(items[i].TargetFogEngine, targetFog))
            {
                if (++fogCount > FogEngine.MaxUndoSteps)
                    continue;
            }
            kept.Add(items[i]);
        }

        _undoHistory.Clear();
        for (int i = kept.Count - 1; i >= 0; i--)
        {
            _undoHistory.Push(kept[i]);
        }
    }

    public bool Undo()
    {
        if (_undoHistory.Count == 0) return false;
        var entry = _undoHistory.Pop();

        if (entry.IsFogStep)
        {
            var fog = entry.TargetFogEngine ?? FogEngine;
            if (fog?.Undo() != true)
            {
                RaiseHistoryChanged();
                return false;
            }
        }
        else
        {
            entry.UndoAction?.Invoke();
        }

        _redoHistory.Push(entry);
        RaiseHistoryChanged();
        RaiseVisualInvalidated();
        return true;
    }

    public bool Redo()
    {
        if (_redoHistory.Count == 0) return false;
        var entry = _redoHistory.Pop();

        if (entry.IsFogStep)
        {
            var fog = entry.TargetFogEngine ?? FogEngine;
            if (fog?.Redo() != true)
            {
                RaiseHistoryChanged();
                return false;
            }
        }
        else
        {
            entry.RedoAction?.Invoke();
        }

        _undoHistory.Push(entry);
        RaiseHistoryChanged();
        RaiseVisualInvalidated();
        return true;
    }

    private void RaiseHistoryChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    #endregion

    public async Task EnsureHydratedAsync(CancellationToken ct = default)
    {
        if (IsHydrated) return;

        IsLoading = true;
        LoadError = null;
        try
        {
            if (!File.Exists(Model.MediaFilePath))
            {
                throw new FileNotFoundException($"Map media file not found: {Model.MediaFilePath}");
            }

            switch (Model.MediaType)
            {
                case SceneMediaType.DcvttBundle:
                {
                    if (_dcvttManifest is null)
                    {
                        var summary = await DcvttImportService.InspectBundleAsync(Model.MediaFilePath, ct);
                        Thumbnail ??= summary.Thumbnail;

                        // If campaign reload had no DmPins yet, merge imported pins
                        if (DmPins.Count == 0 && summary.Scene.DmPins.Count > 0)
                        {
                            foreach (var p in summary.Scene.DmPins)
                                DmPins.Add(p);
                        }
                        InitializeDcvttStructure(summary.Manifest);
                    }

                    await EnsureActiveStacksLoadedAsync(ct);
                    if (_isDynamicLightingEnabled || _useDynamicLosFog)
                    {
                        EnsureLightingEnginesInitialized();
                    }

                    if (Model.TvCenterX == 0 && Model.TvCenterY == 0)
                    {
                        Model.TvCenterX = PixelWidth * 0.5;
                        Model.TvCenterY = PixelHeight * 0.5;
                    }
                    OnPropertyChanged(nameof(DimensionsBadge));
                    break;
                }
                case SceneMediaType.UvttBundle:
                {
                    var res = await UvttImportService.ImportAsync(Model.MediaFilePath, ct);
                    if (Model.UvttWalls.Count == 0 && res.Scene.UvttWalls.Count > 0)
                        Model.UvttWalls.AddRange(res.Scene.UvttWalls);
                    if (Model.UvttPortals.Count == 0 && res.Scene.UvttPortals.Count > 0)
                        Model.UvttPortals.AddRange(res.Scene.UvttPortals);
                    ApplyLoadedAsset(res.LoadedAsset);
                    break;
                }
                case SceneMediaType.VideoMap:
                {
                    var vid = new VideoMapInstance(Model.MediaFilePath);
                    vid.ConfigurePerformance(_performanceBudget.MaxVideoFps, _performanceBudget.MaxLibVlcDecodeDimension);
                    vid.MediaReady += (_, _) =>
                    {
                        if (vid.Thumbnail is not null) Thumbnail = vid.Thumbnail;
                        Model.PixelWidth = vid.PixelWidth;
                        Model.PixelHeight = vid.PixelHeight;
                        if (_fogEngine is null || _fogEngine.MaskWidth <= 1)
                        {
                            InitializeFog(vid.PixelWidth, vid.PixelHeight);
                        }
                        OnPropertyChanged(nameof(PixelWidth));
                        OnPropertyChanged(nameof(PixelHeight));
                        OnPropertyChanged(nameof(DimensionsBadge));
                        RaiseVisualInvalidated();
                    };
                    VideoInstance = vid;
                    await vid.StartAsync(Model.IsVideoMuted, Model.VideoVolume);
                    Model.PixelWidth = vid.PixelWidth;
                    Model.PixelHeight = vid.PixelHeight;
                    if (Model.TvCenterX == 0 && Model.TvCenterY == 0)
                    {
                        Model.TvCenterX = vid.PixelWidth * 0.5;
                        Model.TvCenterY = vid.PixelHeight * 0.5;
                    }
                    InitializeFog(vid.PixelWidth, vid.PixelHeight);
                    break;
                }
                default:
                {
                    var asset = await MapAssetService.LoadFromFileAsync(Model.MediaFilePath, ct, _maxPlateDimension);
                    ApplyLoadedAsset(asset);
                    break;
                }
            }

            RaiseVisualInvalidated();
        }
        catch (Exception ex)
        {
            LoadError = ex.Message;
            if (!IsDcvttScene && _fogEngine is null)
            {
                InitializeFog(Math.Max(100, Model.PixelWidth), Math.Max(100, Model.PixelHeight));
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task LoadThumbnailOnlyAsync()
    {
        if (Thumbnail is not null || !File.Exists(Model.MediaFilePath)) return;
        try
        {
            if (Model.MediaType == SceneMediaType.DcvttBundle)
            {
                var summary = await DcvttImportService.InspectBundleAsync(Model.MediaFilePath);
                Thumbnail = summary.Thumbnail;
                Model.PixelWidth = summary.Scene.PixelWidth;
                Model.PixelHeight = summary.Scene.PixelHeight;
                if (_dcvttManifest is null)
                    InitializeDcvttStructure(summary.Manifest);
                OnPropertyChanged(nameof(DimensionsBadge));
            }
            else if (Model.MediaType == SceneMediaType.StaticImage)
            {
                Thumbnail = await Task.Run(() => MapAssetService.LoadSimpleFrozenBitmap(Model.MediaFilePath, 256));
            }
            else if (Model.MediaType == SceneMediaType.UvttBundle)
            {
                var res = await UvttImportService.ImportAsync(Model.MediaFilePath);
                Thumbnail = res.LoadedAsset.Thumbnail;
                Model.PixelWidth = res.LoadedAsset.PixelWidth;
                Model.PixelHeight = res.LoadedAsset.PixelHeight;
                OnPropertyChanged(nameof(DimensionsBadge));
            }
        }
        catch { }
    }

    public void DehydrateIfInactive()
    {
        if (IsStaged || IsLiveOnTv) return;

        PersistRuntimeStateToModel();
        _undoHistory.Clear();
        _redoHistory.Clear();
        _videoInstance?.Dispose();
        VideoInstance = null;
        LoadedAsset = null;
        FogEngine = null;

        foreach (var floor in Floors)
        {
            floor.DisposeAll();
        }

        RaiseHistoryChanged();
    }

    public void PersistRuntimeStateToModel()
    {
        if (IsDcvttScene)
        {
            Model.ActiveDcvttLevelId = DmActiveFloor?.Id ?? Model.ActiveDcvttLevelId;
            Model.ActiveLightingPresetId = ActiveLightingPreset?.Id ?? Model.ActiveLightingPresetId;
            Model.UseDaylightPlate = _useDaylightPlate;
            Model.UseDynamicLighting = _isDynamicLightingEnabled;
            Model.UseDynamicLosFog = _useDynamicLosFog;

            foreach (var floor in Floors)
            {
                if (!Model.DcvttFloorStates.TryGetValue(floor.Id, out var persisted))
                {
                    persisted = new DcvttFloorStatePersistence();
                    Model.DcvttFloorStates[floor.Id] = persisted;
                }

                if (floor.FogEngine is not null)
                {
                    persisted.FogMaskPngBase64 = floor.FogEngine.ExportPngBase64();
                }
                persisted.IncludeExteriorInLos = floor.IncludeExteriorInLos;

                persisted.PortalClosedStates.Clear();
                persisted.PortalLockedStates.Clear();
                persisted.PortalBlocksLightStates.Clear();
                foreach (var p in floor.Portals)
                {
                    persisted.PortalClosedStates[p.Id] = p.Closed;
                    persisted.PortalLockedStates[p.Id] = p.Locked;
                    persisted.PortalBlocksLightStates[p.Id] = p.BlocksLightWhenClosed;
                }
            }
        }
        else if (_fogEngine is not null)
        {
            Model.FogMaskPngBase64 = _fogEngine.ExportPngBase64();
        }

        Model.Rooms.Clear();
        Model.Rooms.AddRange(Rooms);

        Model.Tokens.Clear();
        Model.Tokens.AddRange(Tokens);

        Model.AoeTemplates.Clear();
        Model.AoeTemplates.AddRange(AoeTemplates);

        Model.DmPins.Clear();
        Model.DmPins.AddRange(DmPins);

        Model.PencilStrokes.Clear();
        Model.PencilStrokes.AddRange(PencilStrokes);
    }

    public void ToggleRoomReveal(FogRoomRegion room, double softness = 0.06)
    {
        var activeFog = FogEngine;
        if (activeFog is null) return;
        bool prev = room.IsRevealed;
        bool next = !prev;
        bool prevLos = UseDynamicLosFog;

        if (UseDynamicLosFog)
        {
            UseDynamicLosFog = false;
        }
        room.IsRevealed = next;

        activeFog.ApplyPolygon(
            room.Points,
            next ? FogPaintOperation.Reveal : FogPaintOperation.Hide,
            softness,
            recordUndo: true);

        RecordCustomHistoryStep(
            $"Toggle {room.Name}",
            undoAction: () =>
            {
                room.IsRevealed = prev;
                UseDynamicLosFog = prevLos;
                activeFog.Undo();
            },
            redoAction: () =>
            {
                UseDynamicLosFog = false;
                room.IsRevealed = next;
                activeFog.Redo();
            },
            targetFogEngine: activeFog);
        RaiseVisualInvalidated();
    }

    public void RaiseVisualInvalidated(ViewportRepaintTarget target = ViewportRepaintTarget.Both) =>
        VisualContentInvalidated?.Invoke(this, target);

    private void ApplyLoadedAsset(LoadedMapAsset asset)
    {
        LoadedAsset = asset;
        Thumbnail = asset.Thumbnail;
        Model.PixelWidth = asset.PixelWidth;
        Model.PixelHeight = asset.PixelHeight;

        if (Model.TvCenterX == 0 && Model.TvCenterY == 0)
        {
            Model.TvCenterX = asset.PixelWidth * 0.5;
            Model.TvCenterY = asset.PixelHeight * 0.5;
        }

        InitializeFog(asset.PixelWidth, asset.PixelHeight);
        OnPropertyChanged(nameof(PixelWidth));
        OnPropertyChanged(nameof(PixelHeight));
        OnPropertyChanged(nameof(DimensionsBadge));
    }

    private void InitializeFog(int width, int height)
    {
        _fogEngine = new FogEngine(width, height, Model.FogMaskPngBase64, _performanceBudget.FogMaxDimension);
        _undoHistory.Clear();
        _redoHistory.Clear();
        OnPropertyChanged(nameof(FogEngine));
        RaiseHistoryChanged();
    }

    public void Dispose()
    {
        _videoInstance?.Dispose();
        _videoInstance = null;
        foreach (var floor in Floors)
        {
            floor.DisposeAll();
        }
        _floorLoadLock.Dispose();
    }
}
