using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiceChaosDisplay.Controls;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;

namespace DiceChaosDisplay.ViewModels;

public sealed record WikiLinkChip(string Target, string DisplayText);

[Flags]
public enum ViewportRepaintTarget
{
    None = 0,
    Dm = 1,
    Tv = 2,
    Both = Dm | Tv
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private CampaignProject _campaign = new();
    private string? _currentCampaignFilePath;
    private bool _hasUnsavedChanges;

    private SceneViewModel? _stagedScene;
    private SceneViewModel? _liveTvScene;

    private MonitorDescriptor? _selectedTvMonitor;
    private bool _isPlayerWindowOpen;
    private bool _isPlayerWindowPreviewMode;
    private bool _forceFullscreenOnSameMonitor;
    private bool _isTvBlackedOut;
    private BitmapSource? _standbyArtworkBitmap;

    private BitmapSource? _activeHandoutBitmap;
    private string _activeHandoutTitle = "";
    private HandoutItemModel? _liveHandoutItem;

    private bool _isTvCalibrationRulerVisible;
    private double _calibrationRulerDips = 96.0;

    private CameraState _dmCamera = new(960, 540, 0.5, 0);
    private CameraState _tvCamera = new(960, 540, 0.5, 0);
    private Size _dmViewportSize = new(800, 600);
    private Size _tvViewportSize = new(1920, 1080);

    private bool _isRightInspectorExpanded = true;
    private bool _isSceneStripExpanded = true;
    private bool _isFlrRailCollapsed;
    private bool _isTouchMode;
    private PerformanceMode _performanceMode = PerformanceMode.Auto;
    private bool _staticLightsEnabled;
    private PerformanceBudget _activePerformanceBudget =
        PerformanceProfileService.BuildBudget(PerformanceMode.Auto, staticLightsEnabled: false);
    private bool _checkForUpdatesOnStartup = true;
    private bool _includePrereleaseUpdates = true;
    private string? _skippedUpdateVersion;
    private GitHubReleaseInfo? _availableUpdateRelease;
    private int _polygonDraftPointCount;
    private bool _cachedBlackoutBanner;
    private bool _cachedFogWarning;
    private string _cachedPreviewTitle = "Dice Chaos Display — Player TV Preview (Press F12 or Esc to Close)";

    private DmToolMode _activeTool = DmToolMode.FogBrush;
    private FogPaintOperation _fogOperation = FogPaintOperation.Reveal;
    private double _fogBrushRadius = 80.0;
    private double _fogFeatherSoftness = 0.25;
    private double _dmFogOpacity = 0.55;
    private bool _autoRevealRoomOnDoorOpen = true;

    // Layer Visibility & Display Toggles
    private bool _showFogOnDm = true;
    private bool _showUvttWallGuides = true;
    private bool _showDmRoomBadges = true;
    private bool _showTokensLayer = true;
    private bool _showAoeLayer = true;
    private bool _showPencilLayer = true;
    private bool _showDmPinsLayer = true;
    private bool _showTvFrameGuide = true;
    private bool _showAoeLabelsAlways;

    private string _pencilColorHex = "#FF4757";
    private double _pencilThickness = 6.0;

    private bool _showRulerOnTv = true;
    private bool _isRulerActive;
    private Point _rulerStartMapPt;
    private Point _rulerEndMapPt;

    private AoeShape _newAoeShape = AoeShape.Sphere;
    private double _newAoeSizeFeet = 20.0;
    private double _newAoeWidthFeet = 5.0;
    private string _newAoeColorHex = "#FF6B35";
    private AoeTemplateModel? _selectedAoeTemplate;

    private TokenMarkerKind _newTokenKind = TokenMarkerKind.ConditionRing;
    private double _newTokenSizeCells = 1.0;
    private double _newTokenAuraFeet;
    private string _newTokenLabel = ""; // Default: Clean Glow-Only Ring without colliding text boxes!
    private string _newTokenColorHex = "#00E5FF";
    private bool _snapTokensToGrid = true;
    private int _monsterAutoNumber = 1;
    private TokenMarkerModel? _selectedToken;

    private DmPinModel? _selectedDmPin;
    private bool _isSuppressingDirtyTracking;
    private bool _isUpdatingTvProfile;
    private bool _suppressTvProfileSave;

    private string _statusMessage = "Ready — Drop a .dcvtt bundle, 4K/8K map, .dd2vtt/.uvtt, or MP4/WEBM battlemap onto the workspace.";

    private readonly List<ActivePingAnimation> _activePings = new();

    public ObservableCollection<SceneViewModel> Scenes { get; } = new();
    public ObservableCollection<HandoutItemModel> Handouts { get; } = new();
    public ObservableCollection<MonitorDescriptor> AvailableMonitors { get; } = new();
    public ObservableCollection<string> RecentCampaignFiles { get; } = new();
    public ObservableCollection<WikiLinkChip> SelectedPinWikiLinks { get; } = new();

    public IReadOnlyList<ActivePingAnimation> ActivePings => _activePings;

    public event EventHandler<ViewportRepaintTarget>? ViewportRepaintRequested;
    public event EventHandler? RequestFitDmCamera;
    public event EventHandler? RequestFinishPolygonDraft;
    public event EventHandler? RequestUndoPolygonDraftPoint;
    public event EventHandler? RequestCancelPolygonDraft;

    public string CampaignName
    {
        get => _campaign.Name;
        set
        {
            if (_campaign.Name != value)
            {
                _campaign.Name = value;
                HasUnsavedChanges = true;
                OnPropertyChanged();
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    public string? CurrentCampaignFilePath
    {
        get => _currentCampaignFilePath;
        private set
        {
            if (SetProperty(ref _currentCampaignFilePath, value))
                OnPropertyChanged(nameof(WindowTitle));
        }
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        set
        {
            if (SetProperty(ref _hasUnsavedChanges, value))
                OnPropertyChanged(nameof(WindowTitle));
        }
    }

    public string WindowTitle =>
        $"Dice Chaos Display — {CampaignName}{(HasUnsavedChanges ? " *" : "")}";

    public TvDisplayProfile TvProfile => _campaign.TvProfile;

    public SceneViewModel? StagedScene
    {
        get => _stagedScene;
        private set
        {
            if (ReferenceEquals(_stagedScene, value)) return;
            if (_stagedScene is not null)
            {
                _stagedScene.IsStaged = false;
                _stagedScene.HistoryChanged -= OnSceneHistoryChanged;
                _stagedScene.PropertyChanged -= OnStagedScenePropertyChanged;
            }
            _stagedScene = value;
            if (_stagedScene is not null)
            {
                _stagedScene.IsStaged = true;
                _stagedScene.HistoryChanged += OnSceneHistoryChanged;
                _stagedScene.PropertyChanged += OnStagedScenePropertyChanged;
            }

            SelectedToken = null;
            SelectedAoeTemplate = null;
            SelectedDmPin = null;

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStagedScene));
            OnPropertyChanged(nameof(IsStagedDifferentFromLive));
            OnPropertyChanged(nameof(IsSceneActivelyBroadcasting));
            OnPropertyChanged(nameof(IsSceneQueuedWhileTvOff));
            OnPropertyChanged(nameof(IsAmbientTopRightVisible));
            NotifyUndoRedoChanged();
            CleanupInactiveScenes();
            RequestViewportRepaint();
        }
    }

    public SceneViewModel? LiveTvScene
    {
        get => _liveTvScene;
        private set
        {
            if (ReferenceEquals(_liveTvScene, value)) return;
            if (_liveTvScene is not null) _liveTvScene.IsLiveOnTv = false;
            _liveTvScene = value;
            if (_liveTvScene is not null) _liveTvScene.IsLiveOnTv = true;

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLiveTvScene));
            OnPropertyChanged(nameof(IsStagedDifferentFromLive));
            OnPropertyChanged(nameof(IsSceneActivelyBroadcasting));
            OnPropertyChanged(nameof(IsSceneQueuedWhileTvOff));
            CleanupInactiveScenes();
            UpdateTvCameraSync();
            RequestViewportRepaint();
        }
    }

    public bool HasStagedScene => _stagedScene is not null;
    public bool HasLiveTvScene => _liveTvScene is not null;
    public bool IsStagedDifferentFromLive => _stagedScene is not null && !ReferenceEquals(_stagedScene, _liveTvScene);
    public bool IsSceneActivelyBroadcasting => _stagedScene is not null && ReferenceEquals(_stagedScene, _liveTvScene) && _isPlayerWindowOpen;
    public bool IsSceneQueuedWhileTvOff => _stagedScene is not null && ReferenceEquals(_stagedScene, _liveTvScene) && !_isPlayerWindowOpen;

    public bool IsFlrRailCollapsed
    {
        get => _isFlrRailCollapsed;
        set => SetProperty(ref _isFlrRailCollapsed, value);
    }

    public bool IsTouchMode
    {
        get => _isTouchMode;
        set => SetTouchMode(value, persist: true);
    }

    public void SetTouchMode(bool enabled, bool persist = true)
    {
        if (!SetProperty(ref _isTouchMode, enabled, nameof(IsTouchMode))) return;
        TouchThemeService.ApplyTouchDensity(Application.Current?.Resources, enabled);
        if (persist)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            settings.TouchModeEnabled = enabled;
            CampaignStorageService.SaveUserSettings(settings);
        }
        StatusMessage = enabled
            ? "Touch-Friendly UI Mode ON — Enlarged buttons, menus, sliders & fingertip hit targets (2-finger pinch/pan always active)."
            : "Desktop UI Density restored (2-finger pinch/pan & long-press touch gestures remain active).";
        RequestViewportRepaint(ViewportRepaintTarget.Dm);
    }

    public PerformanceMode PerformanceMode
    {
        get => _performanceMode;
        set => SetPerformanceMode(value, persist: true);
    }

    public bool IsEcoModeActive
    {
        get => _activePerformanceBudget.IsEcoEffective;
        set => SetPerformanceMode(value ? PerformanceMode.LowPowerEco : PerformanceMode.Balanced, persist: true);
    }

    public bool StaticLightsEnabled
    {
        get => _staticLightsEnabled;
        set => SetStaticLightsEnabled(value, persist: true);
    }

    public PerformanceBudget ActivePerformanceBudget => _activePerformanceBudget;

    public int EffectiveMaxPlateDimension
    {
        get
        {
            var mon = _selectedTvMonitor ?? AvailableMonitors.FirstOrDefault();
            int tvW = mon?.PhysicalBounds.Width ?? 3840;
            int tvH = mon?.PhysicalBounds.Height ?? 2160;
            return _activePerformanceBudget.ResolveMaxPlateDimension(tvW, tvH);
        }
    }

    public string PerformanceStatusBadge
    {
        get
        {
            string modeStr = _performanceMode switch
            {
                PerformanceMode.LowPowerEco => "⚡ Eco",
                PerformanceMode.Balanced => "Balanced",
                _ => _activePerformanceBudget.IsEcoEffective ? "⚡ Auto-Eco" : "Auto (Balanced)"
            };
            return _staticLightsEnabled ? $"{modeStr} · Static Lights" : modeStr;
        }
    }

    public void SetPerformanceMode(PerformanceMode mode, bool persist = true)
    {
        bool modeChanged = SetProperty(ref _performanceMode, mode, nameof(PerformanceMode));
        var nextBudget = PerformanceProfileService.BuildBudget(_performanceMode, _staticLightsEnabled);
        bool budgetChanged = !Equals(_activePerformanceBudget, nextBudget);
        _activePerformanceBudget = nextBudget;

        if (!modeChanged && !budgetChanged) return;

        if (persist)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            settings.PerformanceMode = mode;
            CampaignStorageService.SaveUserSettings(settings);
        }

        ApplyPerformanceBudgetToScenes();
        OnPropertyChanged(nameof(IsEcoModeActive));
        OnPropertyChanged(nameof(ActivePerformanceBudget));
        OnPropertyChanged(nameof(EffectiveMaxPlateDimension));
        OnPropertyChanged(nameof(PerformanceStatusBadge));

        StatusMessage = _activePerformanceBudget.IsEcoEffective
            ? $"Low-Power Eco Mode ON ({PerformanceStatusBadge}) — Reduced RAM/VRAM, gentle flicker & display-matched 4K/1080p scaling."
            : $"Balanced Performance Mode ({PerformanceStatusBadge}) — Full 4K/8K detail with isolated DM/TV repaints.";
        RequestViewportRepaint(ViewportRepaintTarget.Both);
    }

    public void SetStaticLightsEnabled(bool enabled, bool persist = true)
    {
        if (!SetProperty(ref _staticLightsEnabled, enabled, nameof(StaticLightsEnabled))) return;

        _activePerformanceBudget = PerformanceProfileService.BuildBudget(_performanceMode, _staticLightsEnabled);

        if (persist)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            settings.StaticLightsEnabled = enabled;
            CampaignStorageService.SaveUserSettings(settings);
        }

        ApplyPerformanceBudgetToScenes();
        OnPropertyChanged(nameof(ActivePerformanceBudget));
        OnPropertyChanged(nameof(PerformanceStatusBadge));
        StatusMessage = enabled
            ? "Static Lights ON — Light flicker disabled (0% idle CPU/GPU when paused)."
            : "Dynamic Light Flicker ON — Animated candle/torch glow restored.";
        RequestViewportRepaint(ViewportRepaintTarget.Both);
    }

    public string CurrentAppVersionDisplay => GitHubUpdateService.GetCurrentAppVersion().ToTagString();

    public bool SuppressUserSettingsPersistence { get; set; }

    public bool CheckForUpdatesOnStartup
    {
        get => _checkForUpdatesOnStartup;
        set => SetCheckForUpdatesOnStartup(value, persist: true);
    }

    public void SetCheckForUpdatesOnStartup(bool enabled, bool persist = true)
    {
        if (!SetProperty(ref _checkForUpdatesOnStartup, enabled, nameof(CheckForUpdatesOnStartup))) return;
        if (persist && !SuppressUserSettingsPersistence)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            settings.CheckForUpdatesOnStartup = enabled;
            CampaignStorageService.SaveUserSettings(settings);
        }
    }

    public bool IncludePrereleaseUpdates
    {
        get => _includePrereleaseUpdates;
        set => SetIncludePrereleaseUpdates(value, persist: true);
    }

    public void SetIncludePrereleaseUpdates(bool enabled, bool persist = true)
    {
        if (!SetProperty(ref _includePrereleaseUpdates, enabled, nameof(IncludePrereleaseUpdates))) return;
        if (persist && !SuppressUserSettingsPersistence)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            settings.IncludePrereleaseUpdates = enabled;
            CampaignStorageService.SaveUserSettings(settings);
        }
    }

    public GitHubReleaseInfo? AvailableUpdateRelease
    {
        get => _availableUpdateRelease;
        set
        {
            if (SetProperty(ref _availableUpdateRelease, value))
            {
                OnPropertyChanged(nameof(HasAvailableUpdate));
                OnPropertyChanged(nameof(UpdateAvailableBadgeText));
            }
        }
    }

    public bool HasAvailableUpdate => _availableUpdateRelease is not null;

    public string UpdateAvailableBadgeText => _availableUpdateRelease is { } rel
        ? (rel.IsPrerelease ? $"⬆ Beta {rel.TagName}" : $"⬆ Update {rel.TagName}")
        : "";

    public void SkipUpdateVersion(string tagName, bool persist = true)
    {
        _skippedUpdateVersion = tagName;
        if (persist)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            settings.SkippedUpdateVersion = tagName;
            CampaignStorageService.SaveUserSettings(settings);
        }

        if (_availableUpdateRelease is not null &&
            string.Equals(_availableUpdateRelease.TagName, tagName, StringComparison.OrdinalIgnoreCase))
        {
            AvailableUpdateRelease = null;
        }
        StatusMessage = $"Skipped update notification for {tagName} (you can still check anytime under Help → Check for Updates).";
    }

    public async Task CheckForUpdatesBackgroundAsync(
        bool ignoreThrottle = false,
        GitHubUpdateService? serviceOverride = null,
        AppSemVer? currentVersionOverride = null,
        CancellationToken ct = default)
    {
        if (!_checkForUpdatesOnStartup && !ignoreThrottle)
            return;

        if (!ignoreThrottle)
        {
            var settings = CampaignStorageService.LoadUserSettings();
            if (settings.LastUpdateCheckUtc is DateTime lastCheck &&
                (DateTime.UtcNow - lastCheck).TotalHours < 12.0)
            {
                return;
            }
        }

        GitHubUpdateService? ownedService = serviceOverride is null ? new GitHubUpdateService() : null;
        try
        {
            var svc = serviceOverride ?? ownedService!;
            var result = await svc.CheckForUpdateAsync(_includePrereleaseUpdates, currentVersionOverride, ct);

            if (serviceOverride is null)
            {
                var settings = CampaignStorageService.LoadUserSettings();
                settings.LastUpdateCheckUtc = DateTime.UtcNow;
                CampaignStorageService.SaveUserSettings(settings);
            }

            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.AvailableRelease is { } rel)
            {
                if (!string.Equals(rel.TagName, _skippedUpdateVersion, StringComparison.OrdinalIgnoreCase))
                {
                    AvailableUpdateRelease = rel;
                    string kind = rel.IsPrerelease ? "beta version" : "update";
                    StatusMessage = $"New {kind} {rel.TagName} available on GitHub — click '{UpdateAvailableBadgeText}' to install.";
                }
            }
        }
        catch
        {
            // Background startup checks are strictly silent offline / on transient network errors
        }
        finally
        {
            ownedService?.Dispose();
        }
    }

    private void ApplyPerformanceBudgetToScenes()
    {
        int maxPlate = EffectiveMaxPlateDimension;
        foreach (var s in Scenes)
        {
            s.ApplyPerformanceBudget(_activePerformanceBudget, maxPlate);
        }
        UpdateVideoSuspensionState();
    }

    private void UpdateVideoSuspensionState()
    {
        bool suspendLiveVideo = _activePerformanceBudget.IsEcoEffective &&
                                (_isTvBlackedOut || IsHandoutVisible);
        foreach (var s in Scenes)
        {
            if (s.VideoInstance is not null)
            {
                bool shouldSuspend = suspendLiveVideo || (!s.IsStaged && !s.IsLiveOnTv);
                s.VideoInstance.SetSuspended(shouldSuspend);
            }
        }
    }

    public int PolygonDraftPointCount => _polygonDraftPointCount;
    public bool HasPolygonDraft => _polygonDraftPointCount > 0;
    public bool CanFinishPolygonDraft => _polygonDraftPointCount >= 3;
    public string PolygonDraftFinishLabel => ActiveTool == DmToolMode.RoomPrep
        ? $"✓ Save Room ({_polygonDraftPointCount} pts)"
        : $"✓ Apply Fog ({_polygonDraftPointCount} pts)";

    public void UpdatePolygonDraftCount(int count)
    {
        int clamped = Math.Max(0, count);
        if (_polygonDraftPointCount == clamped) return;
        _polygonDraftPointCount = clamped;
        OnPropertyChanged(nameof(PolygonDraftPointCount));
        OnPropertyChanged(nameof(HasPolygonDraft));
        OnPropertyChanged(nameof(CanFinishPolygonDraft));
        OnPropertyChanged(nameof(PolygonDraftFinishLabel));
    }

    public void TriggerFinishPolygonDraft() => RequestFinishPolygonDraft?.Invoke(this, EventArgs.Empty);
    public void TriggerUndoPolygonDraftPoint() => RequestUndoPolygonDraftPoint?.Invoke(this, EventArgs.Empty);
    public void TriggerCancelPolygonDraft() => RequestCancelPolygonDraft?.Invoke(this, EventArgs.Empty);

    public bool IsAmbientTopRightVisible =>
        !_isRightInspectorExpanded && (_stagedScene?.HasActiveLightingPresets ?? false);

    public bool IsTvBlackoutBannerVisible => _isPlayerWindowOpen && _isTvBlackedOut;

    public bool IsTvFullyFoggedWarningVisible =>
        _isPlayerWindowOpen
        && !_isTvBlackedOut
        && _liveTvScene is { UseDynamicLosFog: false } live
        && (live.GetFogEngineForView(isDmView: false)?.IsCompletelyHidden == true);

    public string PlayerPreviewWindowTitle =>
        IsTvBlackoutBannerVisible
            ? "Dice Chaos Display — Player TV Preview [BLACKED OUT — Press B to Show]"
            : (IsTvFullyFoggedWarningVisible
                ? "Dice Chaos Display — Player TV Preview [100% FOGGED — Use Reveal All / Outside / Brush / LoS]"
                : "Dice Chaos Display — Player TV Preview (Press F12 or Esc to Close)");

    public void RefreshTvVisibilityBannerState()
    {
        bool blackout = IsTvBlackoutBannerVisible;
        if (blackout != _cachedBlackoutBanner)
        {
            _cachedBlackoutBanner = blackout;
            OnPropertyChanged(nameof(IsTvBlackoutBannerVisible));
        }

        bool fogWarn = IsTvFullyFoggedWarningVisible;
        if (fogWarn != _cachedFogWarning)
        {
            _cachedFogWarning = fogWarn;
            OnPropertyChanged(nameof(IsTvFullyFoggedWarningVisible));
        }

        string title = PlayerPreviewWindowTitle;
        if (!string.Equals(title, _cachedPreviewTitle, StringComparison.Ordinal))
        {
            _cachedPreviewTitle = title;
            OnPropertyChanged(nameof(PlayerPreviewWindowTitle));
        }
    }

    public bool IsRightInspectorExpanded
    {
        get => _isRightInspectorExpanded;
        set
        {
            if (SetProperty(ref _isRightInspectorExpanded, value))
                OnPropertyChanged(nameof(IsAmbientTopRightVisible));
        }
    }

    public bool IsSceneStripExpanded
    {
        get => _isSceneStripExpanded;
        set => SetProperty(ref _isSceneStripExpanded, value);
    }

    public void ToggleFocusMode()
    {
        bool anyOpen = _isRightInspectorExpanded || _isSceneStripExpanded;
        IsRightInspectorExpanded = !anyOpen;
        IsSceneStripExpanded = !anyOpen;
    }

    public bool AutoPushSceneOnSelect
    {
        get => _campaign.AutoPushSceneOnSelect;
        set
        {
            if (_campaign.AutoPushSceneOnSelect != value)
            {
                _campaign.AutoPushSceneOnSelect = value;
                OnPropertyChanged();
                if (value && _stagedScene is not null)
                {
                    _ = PushStagedSceneToTvAsync();
                }
            }
        }
    }

    public MonitorDescriptor? SelectedTvMonitor
    {
        get => _selectedTvMonitor;
        set
        {
            if (SetProperty(ref _selectedTvMonitor, value) && value is not null)
            {
                TvProfile.PreferredMonitorDeviceName = value.DeviceName;
                SaveDefaultTvProfile();
                SyncOfflineTvViewportSizeFromMonitor();
                ApplyPerformanceBudgetToScenes();
                UpdateTvCameraSync();
                OnPropertyChanged(nameof(ComputedPhysicalPpiDisplay));
                OnPropertyChanged(nameof(EffectiveMaxPlateDimension));
            }
        }
    }

    public bool IsPlayerWindowOpen
    {
        get => _isPlayerWindowOpen;
        set
        {
            if (SetProperty(ref _isPlayerWindowOpen, value))
            {
                foreach (var s in Scenes)
                    s.IsTvPowerOn = value;

                if (!value)
                {
                    IsPlayerWindowPreviewMode = false;
                    SyncOfflineTvViewportSizeFromMonitor();
                }

                OnPropertyChanged(nameof(TvPowerButtonText));
                OnPropertyChanged(nameof(TvPowerToolTip));
                OnPropertyChanged(nameof(IsSceneActivelyBroadcasting));
                OnPropertyChanged(nameof(IsSceneQueuedWhileTvOff));
                RequestViewportRepaint();
            }
        }
    }

    public bool IsPlayerWindowPreviewMode
    {
        get => _isPlayerWindowPreviewMode;
        set
        {
            if (SetProperty(ref _isPlayerWindowPreviewMode, value))
            {
                OnPropertyChanged(nameof(TvPowerButtonText));
                OnPropertyChanged(nameof(TvPowerToolTip));
                RefreshTvVisibilityBannerState();
            }
        }
    }

    public bool ForceFullscreenOnSameMonitor
    {
        get => _forceFullscreenOnSameMonitor;
        set => SetProperty(ref _forceFullscreenOnSameMonitor, value);
    }

    public string TvPowerButtonText =>
        !_isPlayerWindowOpen ? "TV Off" : (_isPlayerWindowPreviewMode ? "● TV Preview" : "● TV Live");

    public string TvPowerToolTip =>
        !_isPlayerWindowOpen
            ? "Player TV Screen is OFF — Click or press F12 to turn ON"
            : (_isPlayerWindowPreviewMode
                ? "Player TV is ON in Floating Preview Mode (same display as Dice Chaos Display) — Click or press F12 / Esc to turn OFF"
                : "Player TV Screen is LIVE on Secondary Display — Click or press F12 to turn OFF");

    public void PrepareForPlayerWindowOpen()
    {
        // Spoiler safety: auto-engage Blackout if turned ON before any scene has been pushed/queued.
        // Once a scene is queued/live, preserve the exact prior Blackout & camera state across toggles.
        if (_liveTvScene is null)
        {
            IsTvBlackedOut = true;
        }
    }

    public void SyncOfflineTvViewportSizeFromMonitor()
    {
        if (!_isPlayerWindowOpen && _selectedTvMonitor is not null)
        {
            TvViewportSize = DisplayCalibrationService.GetEstimatedDipViewportSize(_selectedTvMonitor);
        }
    }

    public bool IsTvBlackedOut
    {
        get => _isTvBlackedOut;
        set
        {
            if (SetProperty(ref _isTvBlackedOut, value))
            {
                UpdateVideoSuspensionState();
                RequestViewportRepaint(ViewportRepaintTarget.Both);
            }
        }
    }

    public BitmapSource? StandbyArtworkBitmap
    {
        get => _standbyArtworkBitmap;
        private set
        {
            if (SetProperty(ref _standbyArtworkBitmap, value))
                OnPropertyChanged(nameof(HasStandbyArtwork));
        }
    }

    public bool HasStandbyArtwork => _standbyArtworkBitmap is not null;

    public BitmapSource? ActiveHandoutBitmap
    {
        get => _activeHandoutBitmap;
        private set
        {
            if (SetProperty(ref _activeHandoutBitmap, value))
            {
                OnPropertyChanged(nameof(IsHandoutVisible));
                UpdateVideoSuspensionState();
            }
        }
    }

    public string ActiveHandoutTitle
    {
        get => _activeHandoutTitle;
        private set => SetProperty(ref _activeHandoutTitle, value);
    }

    public bool IsHandoutVisible => _activeHandoutBitmap is not null;

    public bool IsTvCalibrationRulerVisible
    {
        get => _isTvCalibrationRulerVisible;
        set => SetProperty(ref _isTvCalibrationRulerVisible, value);
    }

    public double CalibrationRulerDips
    {
        get => _calibrationRulerDips;
        set => SetProperty(ref _calibrationRulerDips, Math.Clamp(value, 24.0, 400.0));
    }

    public CameraState DmCamera
    {
        get => _dmCamera;
        set
        {
            if (SetProperty(ref _dmCamera, value))
            {
                if (TvProfile.SyncMode == TvSyncMode.MirrorDm && ReferenceEquals(_stagedScene, _liveTvScene))
                {
                    UpdateTvCameraSync();
                }
                OnPropertyChanged(nameof(DmZoomPercentText));
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
            }
        }
    }

    public CameraState TvCamera
    {
        get => _tvCamera;
        set
        {
            if (SetProperty(ref _tvCamera, value))
            {
                if (_liveTvScene is not null)
                {
                    _liveTvScene.Model.TvCenterX = value.CenterMapX;
                    _liveTvScene.Model.TvCenterY = value.CenterMapY;
                    _liveTvScene.Model.TvZoom = value.Zoom;
                }
                RequestViewportRepaint(ViewportRepaintTarget.Both);
            }
        }
    }

    public Size DmViewportSize
    {
        get => _dmViewportSize;
        set
        {
            if (SetProperty(ref _dmViewportSize, value))
            {
                if (TvProfile.SyncMode == TvSyncMode.MirrorDm) UpdateTvCameraSync();
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
            }
        }
    }

    public Size TvViewportSize
    {
        get => _tvViewportSize;
        set
        {
            if (SetProperty(ref _tvViewportSize, value))
            {
                UpdateTvCameraSync();
                RequestViewportRepaint(ViewportRepaintTarget.Both);
            }
        }
    }

    public string DmZoomPercentText => $"{_dmCamera.Zoom * 100.0:0}%";

    public double EffectiveTvPhysicalPpi
    {
        get
        {
            if (TvProfile.ManualPhysicalPpi > 5.0)
                return TvProfile.ManualPhysicalPpi;

            var mon = _selectedTvMonitor ?? AvailableMonitors.FirstOrDefault();
            int pw = mon?.PhysicalBounds.Width ?? 3840;
            int ph = mon?.PhysicalBounds.Height ?? 2160;
            return DisplayCalibrationService.CalculatePhysicalPpi(pw, ph, TvProfile.DiagonalInches);
        }
    }

    public string ComputedPhysicalPpiDisplay =>
        TvProfile.ManualPhysicalPpi > 5.0
            ? $"{EffectiveTvPhysicalPpi:0.1} PPI (Ruler Calibrated)"
            : $"{EffectiveTvPhysicalPpi:0.1} PPI ({TvProfile.DiagonalInches:0.#}\" TV)";

    public DmToolMode ActiveTool
    {
        get => _activeTool;
        set
        {
            if (SetProperty(ref _activeTool, value))
            {
                IsRulerActive = false;
                OnPropertyChanged(nameof(PolygonDraftFinishLabel));
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
            }
        }
    }

    public FogPaintOperation FogOperation
    {
        get => _fogOperation;
        set
        {
            if (SetProperty(ref _fogOperation, value))
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
        }
    }

    public double FogBrushRadius
    {
        get => _fogBrushRadius;
        set
        {
            if (SetProperty(ref _fogBrushRadius, Math.Clamp(value, 8.0, 800.0)))
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
        }
    }

    public double FogFeatherSoftness
    {
        get => _fogFeatherSoftness;
        set => SetProperty(ref _fogFeatherSoftness, Math.Clamp(value, 0.0, 1.0));
    }

    public double DmFogOpacity
    {
        get => _dmFogOpacity;
        set
        {
            double clamped = Math.Clamp(value, 0.1, 0.9);
            if (SetProperty(ref _dmFogOpacity, clamped))
            {
                _campaign.DmFogOpacity = clamped;
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
            }
        }
    }

    public bool AutoRevealRoomOnDoorOpen
    {
        get => _autoRevealRoomOnDoorOpen;
        set => SetProperty(ref _autoRevealRoomOnDoorOpen, value);
    }

    // Layer Visibility Properties
    public bool ShowFogOnDm
    {
        get => _showFogOnDm;
        set { if (SetProperty(ref _showFogOnDm, value)) RequestViewportRepaint(ViewportRepaintTarget.Dm); }
    }

    public bool ShowUvttWallGuides
    {
        get => _showUvttWallGuides;
        set { if (SetProperty(ref _showUvttWallGuides, value)) RequestViewportRepaint(ViewportRepaintTarget.Dm); }
    }

    public bool ShowDmRoomBadges
    {
        get => _showDmRoomBadges;
        set { if (SetProperty(ref _showDmRoomBadges, value)) RequestViewportRepaint(ViewportRepaintTarget.Dm); }
    }

    public bool ShowTokensLayer
    {
        get => _showTokensLayer;
        set { if (SetProperty(ref _showTokensLayer, value)) RequestViewportRepaint(ViewportRepaintTarget.Both); }
    }

    public bool ShowAoeLayer
    {
        get => _showAoeLayer;
        set { if (SetProperty(ref _showAoeLayer, value)) RequestViewportRepaint(ViewportRepaintTarget.Both); }
    }

    public bool ShowPencilLayer
    {
        get => _showPencilLayer;
        set { if (SetProperty(ref _showPencilLayer, value)) RequestViewportRepaint(ViewportRepaintTarget.Both); }
    }

    public bool ShowDmPinsLayer
    {
        get => _showDmPinsLayer;
        set { if (SetProperty(ref _showDmPinsLayer, value)) RequestViewportRepaint(ViewportRepaintTarget.Dm); }
    }

    public bool ShowTvFrameGuide
    {
        get => _showTvFrameGuide;
        set { if (SetProperty(ref _showTvFrameGuide, value)) RequestViewportRepaint(ViewportRepaintTarget.Dm); }
    }

    public bool ShowAoeLabelsAlways
    {
        get => _showAoeLabelsAlways;
        set { if (SetProperty(ref _showAoeLabelsAlways, value)) RequestViewportRepaint(ViewportRepaintTarget.Dm); }
    }

    public bool CanUndo => _stagedScene?.CanUndo ?? false;
    public bool CanRedo => _stagedScene?.CanRedo ?? false;

    public string PencilColorHex
    {
        get => _pencilColorHex;
        set => SetProperty(ref _pencilColorHex, value);
    }

    public double PencilThickness
    {
        get => _pencilThickness;
        set => SetProperty(ref _pencilThickness, Math.Clamp(value, 2.0, 30.0));
    }

    public bool ShowRulerOnTv
    {
        get => _showRulerOnTv;
        set { if (SetProperty(ref _showRulerOnTv, value)) RequestViewportRepaint(); }
    }

    public bool IsRulerActive
    {
        get => _isRulerActive;
        set { if (SetProperty(ref _isRulerActive, value)) RequestViewportRepaint(_showRulerOnTv ? ViewportRepaintTarget.Both : ViewportRepaintTarget.Dm); }
    }

    public Point RulerStartMapPt
    {
        get => _rulerStartMapPt;
        set { _rulerStartMapPt = value; RequestViewportRepaint(_showRulerOnTv ? ViewportRepaintTarget.Both : ViewportRepaintTarget.Dm); }
    }

    public Point RulerEndMapPt
    {
        get => _rulerEndMapPt;
        set { _rulerEndMapPt = value; RequestViewportRepaint(_showRulerOnTv ? ViewportRepaintTarget.Both : ViewportRepaintTarget.Dm); }
    }

    public AoeShape NewAoeShape
    {
        get => _newAoeShape;
        set
        {
            if (SetProperty(ref _newAoeShape, value) && _selectedAoeTemplate is not null)
            {
                _selectedAoeTemplate.Shape = value;
                _selectedAoeTemplate.Label = $"{_selectedAoeTemplate.SizeFeet:0}ft {value}";
                RequestViewportRepaint();
            }
        }
    }

    public double NewAoeSizeFeet
    {
        get => _newAoeSizeFeet;
        set
        {
            double clamped = Math.Clamp(value, 5.0, 300.0);
            if (SetProperty(ref _newAoeSizeFeet, clamped) && _selectedAoeTemplate is not null)
            {
                _selectedAoeTemplate.SizeFeet = clamped;
                _selectedAoeTemplate.Label = $"{clamped:0}ft {_selectedAoeTemplate.Shape}";
                RequestViewportRepaint();
            }
        }
    }

    public double NewAoeWidthFeet
    {
        get => _newAoeWidthFeet;
        set
        {
            double clamped = Math.Clamp(value, 5.0, 60.0);
            if (SetProperty(ref _newAoeWidthFeet, clamped) && _selectedAoeTemplate is not null)
            {
                _selectedAoeTemplate.WidthFeet = clamped;
                RequestViewportRepaint();
            }
        }
    }

    public string NewAoeColorHex
    {
        get => _newAoeColorHex;
        set => SetProperty(ref _newAoeColorHex, value);
    }

    public AoeTemplateModel? SelectedAoeTemplate
    {
        get => _selectedAoeTemplate;
        set
        {
            if (SetProperty(ref _selectedAoeTemplate, value))
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
        }
    }

    public TokenMarkerKind NewTokenKind
    {
        get => _newTokenKind;
        set => SetProperty(ref _newTokenKind, value);
    }

    public double NewTokenSizeCells
    {
        get => _newTokenSizeCells;
        set => SetProperty(ref _newTokenSizeCells, Math.Clamp(value, 0.5, 8.0));
    }

    public double NewTokenAuraFeet
    {
        get => _newTokenAuraFeet;
        set => SetProperty(ref _newTokenAuraFeet, Math.Clamp(value, 0.0, 120.0));
    }

    public string NewTokenLabel
    {
        get => _newTokenLabel;
        set => SetProperty(ref _newTokenLabel, value);
    }

    public string NewTokenColorHex
    {
        get => _newTokenColorHex;
        set => SetProperty(ref _newTokenColorHex, value);
    }

    public bool SnapTokensToGrid
    {
        get => _snapTokensToGrid;
        set => SetProperty(ref _snapTokensToGrid, value);
    }

    public TokenMarkerModel? SelectedToken
    {
        get => _selectedToken;
        set
        {
            if (SetProperty(ref _selectedToken, value))
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
        }
    }

    public DmPinModel? SelectedDmPin
    {
        get => _selectedDmPin;
        set
        {
            if (SetProperty(ref _selectedDmPin, value))
            {
                RebuildSelectedPinWikiLinks();
                RequestViewportRepaint(ViewportRepaintTarget.Dm);
            }
        }
    }

    public void RebuildSelectedPinWikiLinks()
    {
        SelectedPinWikiLinks.Clear();
        if (_selectedDmPin is null) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void ExtractFrom(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (Match m in Regex.Matches(text, @"\[\[([^\]|]+)(?:\|([^\]]+))?\]\]"))
            {
                string target = m.Groups[1].Value.Trim();
                string display = m.Groups[2].Success ? m.Groups[2].Value.Trim() : target;
                if (!string.IsNullOrEmpty(target) && seen.Add(target))
                {
                    SelectedPinWikiLinks.Add(new WikiLinkChip(target, display));
                }
            }
        }

        ExtractFrom(_selectedDmPin.ReadAloud);
        ExtractFrom(_selectedDmPin.Notes);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public MainViewModel()
    {
        var userSettings = CampaignStorageService.LoadUserSettings();
        _campaign.TvProfile = userSettings.DefaultTvProfile;
        _isTouchMode = userSettings.TouchModeEnabled;
        _performanceMode = userSettings.PerformanceMode;
        _staticLightsEnabled = userSettings.StaticLightsEnabled;
        _checkForUpdatesOnStartup = userSettings.CheckForUpdatesOnStartup;
        _includePrereleaseUpdates = userSettings.IncludePrereleaseUpdates;
        _skippedUpdateVersion = userSettings.SkippedUpdateVersion;
        _activePerformanceBudget = PerformanceProfileService.BuildBudget(_performanceMode, _staticLightsEnabled);
        TouchThemeService.ApplyTouchDensity(Application.Current?.Resources, _isTouchMode);
        RefreshRecentCampaigns(userSettings);
        HookTvProfileEvents();
        RefreshMonitors();
        ReloadStandbyArtwork();
    }

    public void RefreshRecentCampaigns(AppUserSettings? preloaded = null)
    {
        var settings = preloaded ?? CampaignStorageService.LoadUserSettings();
        RecentCampaignFiles.Clear();
        foreach (var path in settings.RecentCampaignFiles.Where(File.Exists))
        {
            RecentCampaignFiles.Add(path);
        }
    }

    public void RefreshMonitors()
    {
        var list = DisplayCalibrationService.GetMonitors();
        AvailableMonitors.Clear();
        foreach (var m in list)
            AvailableMonitors.Add(m);

        bool prevSuppress = _suppressTvProfileSave;
        _suppressTvProfileSave = true;
        try
        {
            SelectedTvMonitor = DisplayCalibrationService.SelectTargetTvMonitor(TvProfile.PreferredMonitorDeviceName);
        }
        finally
        {
            _suppressTvProfileSave = prevSuppress;
        }
    }

    #region Condition Presets

    public void ApplyConditionPreset(string presetKey)
    {
        (string color, string label, double aura) = presetKey switch
        {
            "GlowOnly" => ("#00E5FF", "", 0.0),
            "Concentrating" => ("#00E5FF", "Concentrating", 0.0),
            "Bloodied" => ("#FF4757", "Bloodied", 0.0),
            "Blessed" => ("#FFD166", "Blessed", 0.0),
            "Hexed" => ("#9B5DE5", "Hexed", 0.0),
            "Poisoned" => ("#2ED573", "Poisoned", 0.0),
            "Prone" => ("#FFA502", "Prone", 0.0),
            "Aura10" => ("#FFD166", "", 10.0),
            "Aura15" => ("#00F5D4", "", 15.0),
            _ => ("#00E5FF", "", 0.0)
        };

        NewTokenKind = TokenMarkerKind.ConditionRing;
        NewTokenColorHex = color;
        NewTokenLabel = label;
        NewTokenAuraFeet = aura;

        if (_selectedToken is not null)
        {
            _selectedToken.ColorHex = color;
            _selectedToken.Label = label;
            _selectedToken.AuraRadiusFeet = aura;
            HasUnsavedChanges = true;
            RequestViewportRepaint();
        }
    }

    #endregion

    #region Scenes & Stage-and-Push

    public async Task AddScenesFromFilesAsync(IEnumerable<string> filePaths)
    {
        SceneViewModel? firstAdded = null;

        foreach (string path in filePaths)
        {
            if (!File.Exists(path)) continue;

            string ext = Path.GetExtension(path).ToLowerInvariant();
            SceneMediaType mediaType = ext switch
            {
                ".dcvtt" => SceneMediaType.DcvttBundle,
                ".uvtt" or ".dd2vtt" or ".df2vtt" => SceneMediaType.UvttBundle,
                ".mp4" or ".webm" or ".mkv" or ".avi" or ".mov" => SceneMediaType.VideoMap,
                _ => SceneMediaType.StaticImage
            };

            SceneViewModel svm;
            if (mediaType == SceneMediaType.DcvttBundle)
            {
                StatusMessage = $"Importing multi-floor .dcvtt bundle '{Path.GetFileName(path)}'...";
                var dcvtt = await DcvttImportService.InspectBundleAsync(path);
                svm = AttachSceneViewModel(dcvtt.Scene, dcvttSummary: dcvtt);

                // Automatically apply 1-inch TV calibration to THIS campaign session if user hasn't locked physical-ruler PPI,
                // without overwriting the user's saved global TV diagonal in settings.json!
                if (dcvtt.Manifest.Canvas?.TvCalibration is { } cal && TvProfile.ManualPhysicalPpi <= 0.01)
                {
                    _suppressTvProfileSave = true;
                    try
                    {
                        if (cal.DiagonalInches >= 10.0 && cal.DiagonalInches <= 150.0)
                        {
                            TvProfile.DiagonalInches = cal.DiagonalInches;
                        }
                        TvProfile.SyncMode = TvSyncMode.PhysicalOneInch;
                    }
                    finally
                    {
                        _suppressTvProfileSave = false;
                    }
                }
            }
            else if (mediaType == SceneMediaType.UvttBundle)
            {
                StatusMessage = $"Importing Universal VTT map '{Path.GetFileName(path)}'...";
                var uvtt = await UvttImportService.ImportAsync(path);
                svm = AttachSceneViewModel(uvtt.Scene, uvtt.LoadedAsset);
            }
            else
            {
                var sceneModel = new MapScene
                {
                    Name = Path.GetFileNameWithoutExtension(path),
                    MediaFilePath = path,
                    MediaType = mediaType
                };
                svm = AttachSceneViewModel(sceneModel);
                _ = svm.LoadThumbnailOnlyAsync();
            }

            _campaign.Scenes.Add(svm.Model);
            Scenes.Add(svm);
            firstAdded ??= svm;
            HasUnsavedChanges = true;
        }

        if (firstAdded is not null)
        {
            await SelectAndStageSceneAsync(firstAdded, pushIfFirstOrAuto: LiveTvScene is null || AutoPushSceneOnSelect);
            StatusMessage = $"Loaded '{firstAdded.Name}' ({firstAdded.DimensionsBadge}).";
        }
    }

    public async Task SelectAndStageSceneAsync(SceneViewModel scene, bool pushIfFirstOrAuto = false)
    {
        StatusMessage = $"Loading '{scene.Name}'...";
        await scene.EnsureHydratedAsync();

        StagedScene = scene;
        _campaign.ActiveStagedSceneId = scene.Id;
        RequestFitDmCamera?.Invoke(this, EventArgs.Empty);

        if (pushIfFirstOrAuto || AutoPushSceneOnSelect)
        {
            await PushStagedSceneToTvAsync();
        }
        else
        {
            StatusMessage = $"Staged '{scene.Name}' privately on DM screen. Click 'Push to TV' when ready.";
        }
    }

    public async Task PushStagedSceneToTvAsync()
    {
        if (_stagedScene is null) return;
        await _stagedScene.EnsureHydratedAsync();

        LiveTvScene = _stagedScene;
        _campaign.ActiveTvSceneId = _stagedScene.Id;

        if (TvProfile.SyncMode == TvSyncMode.IndependentTv)
        {
            TvCamera = ViewportMath.FitMapToViewport(
                _stagedScene.PixelWidth,
                _stagedScene.PixelHeight,
                _tvViewportSize,
                TvProfile.RotationAngle,
                0.98);
        }
        else
        {
            UpdateTvCameraSync();
        }

        StatusMessage = _isPlayerWindowOpen
            ? $"LIVE on TV: '{_stagedScene.Name}'."
            : $"Queued '{_stagedScene.Name}' for TV (Player TV is OFF — press F12 or click 'TV Off' when ready).";
    }

    public async Task DuplicateSceneAsync(SceneViewModel source)
    {
        source.PersistRuntimeStateToModel();
        string raw = JsonSerializer.Serialize(source.Model);
        var clonedModel = JsonSerializer.Deserialize<MapScene>(raw)!;
        clonedModel.Id = Guid.NewGuid();
        clonedModel.Name = $"{source.Name} (Copy)";

        var svm = AttachSceneViewModel(clonedModel);
        await svm.LoadThumbnailOnlyAsync();

        int idx = Scenes.IndexOf(source);
        int insertAt = idx >= 0 ? idx + 1 : Scenes.Count;
        Scenes.Insert(insertAt, svm);
        _campaign.Scenes.Insert(insertAt, clonedModel);
        HasUnsavedChanges = true;
        StatusMessage = $"Duplicated scene '{clonedModel.Name}'.";
    }

    public void MoveScene(SceneViewModel scene, int direction)
    {
        int oldIdx = Scenes.IndexOf(scene);
        if (oldIdx < 0) return;
        int newIdx = Math.Clamp(oldIdx + direction, 0, Scenes.Count - 1);
        if (newIdx == oldIdx) return;

        Scenes.Move(oldIdx, newIdx);
        _campaign.Scenes.RemoveAt(oldIdx);
        _campaign.Scenes.Insert(newIdx, scene.Model);
        HasUnsavedChanges = true;
    }

    public void RemoveScene(SceneViewModel scene) => _ = RemoveSceneAsync(scene);

    public async Task RemoveSceneAsync(SceneViewModel scene)
    {
        int idx = Scenes.IndexOf(scene);
        if (idx < 0) return;

        bool wasLive = ReferenceEquals(_liveTvScene, scene);
        bool wasStaged = ReferenceEquals(_stagedScene, scene);

        // 1. Remove from collections first so CleanupInactiveScenes never touches the dying scene
        Scenes.RemoveAt(idx);
        _campaign.Scenes.Remove(scene.Model);
        HasUnsavedChanges = true;

        // 2. Atomically detach BOTH live and staged pointers BEFORE emitting notifications/repaints or disposing
        if (wasStaged)
        {
            scene.IsStaged = false;
            scene.HistoryChanged -= OnSceneHistoryChanged;
            scene.PropertyChanged -= OnStagedScenePropertyChanged;
            _stagedScene = null;
            _campaign.ActiveStagedSceneId = null;
        }

        if (wasLive)
        {
            scene.IsLiveOnTv = false;
            _liveTvScene = null;
            _campaign.ActiveTvSceneId = null;
        }

        if (wasStaged)
        {
            SelectedToken = null;
            SelectedAoeTemplate = null;
            SelectedDmPin = null;
            OnPropertyChanged(nameof(StagedScene));
            OnPropertyChanged(nameof(HasStagedScene));
            OnPropertyChanged(nameof(IsAmbientTopRightVisible));
            NotifyUndoRedoChanged();
        }

        if (wasLive)
        {
            OnPropertyChanged(nameof(LiveTvScene));
            OnPropertyChanged(nameof(HasLiveTvScene));
            if (IsPlayerWindowOpen)
            {
                IsTvBlackedOut = true;
            }
        }

        if (wasStaged || wasLive)
        {
            OnPropertyChanged(nameof(IsStagedDifferentFromLive));
            OnPropertyChanged(nameof(IsSceneActivelyBroadcasting));
            OnPropertyChanged(nameof(IsSceneQueuedWhileTvOff));
            CleanupInactiveScenes();
            RequestViewportRepaint();
        }

        // 3. Now safe to dispose unmanaged, Skia, and LibVLC resources with zero active viewport references
        scene.Dispose();

        // 4. Hydrate and stage the neighbor scene cleanly on DM (spoiler-safe: never flashes another scene to TV)
        if (wasStaged && Scenes.Count > 0)
        {
            var next = Scenes[Math.Clamp(idx, 0, Scenes.Count - 1)];
            await SelectAndStageSceneAsync(next, pushIfFirstOrAuto: false);
        }

        if (wasLive)
        {
            StatusMessage = IsPlayerWindowOpen
                ? $"Removed live scene '{scene.Name}' — Player TV blacked out until you Push a new scene."
                : $"Removed scene '{scene.Name}'.";
        }
    }

    #endregion

    #region TV Sync & Centering

    public void CenterTvAtMapPoint(Point mapPt)
    {
        var scene = _stagedScene;
        if (scene is null) return;

        // If currently mirroring DM, switch cleanly to Independent or keep PhysicalOneInch so centering TV holds!
        if (TvProfile.SyncMode == TvSyncMode.MirrorDm)
        {
            TvProfile.SyncMode = TvSyncMode.IndependentTv;
        }

        if (!ReferenceEquals(scene, _liveTvScene))
        {
            scene.Model.TvCenterX = Math.Clamp(mapPt.X, 0, scene.PixelWidth);
            scene.Model.TvCenterY = Math.Clamp(mapPt.Y, 0, scene.PixelHeight);
            StatusMessage = "Updated staged TV target position.";
            return;
        }

        TvCamera = TvCamera with
        {
            CenterMapX = Math.Clamp(mapPt.X, 0, scene.PixelWidth),
            CenterMapY = Math.Clamp(mapPt.Y, 0, scene.PixelHeight)
        };
        HasUnsavedChanges = true;
        StatusMessage = $"Centered TV view at ({mapPt.X:0}, {mapPt.Y:0}).";
    }

    public void UpdateTvCameraSync()
    {
        var tvScene = _liveTvScene;
        if (tvScene is null) return;

        double rot = TvProfile.RotationAngle;

        switch (TvProfile.SyncMode)
        {
            case TvSyncMode.PhysicalOneInch:
            {
                uint effDpi = _selectedTvMonitor?.EffectiveDpiX ?? 96;
                double zoom = DisplayCalibrationService.CalculateOneInchZoom(
                    EffectiveTvPhysicalPpi,
                    effDpi,
                    tvScene.Grid.PixelsPerCell);

                double cx = tvScene.Model.TvCenterX > 0 ? tvScene.Model.TvCenterX : tvScene.PixelWidth * 0.5;
                double cy = tvScene.Model.TvCenterY > 0 ? tvScene.Model.TvCenterY : tvScene.PixelHeight * 0.5;
                TvCamera = new CameraState(cx, cy, zoom, rot);
                break;
            }
            case TvSyncMode.MirrorDm:
            {
                if (ReferenceEquals(_stagedScene, _liveTvScene) && _dmViewportSize.Width > 10 && _tvViewportSize.Width > 10)
                {
                    bool swapped = Math.Abs(rot - 90) < 1 || Math.Abs(rot - 270) < 1;
                    double effTvW = swapped ? _tvViewportSize.Height : _tvViewportSize.Width;
                    double effTvH = swapped ? _tvViewportSize.Width : _tvViewportSize.Height;

                    double ratio = Math.Min(effTvW / _dmViewportSize.Width, effTvH / _dmViewportSize.Height);
                    double mirroredZoom = Math.Clamp(_dmCamera.Zoom * ratio, ViewportMath.MinZoom, ViewportMath.MaxZoom);
                    TvCamera = new CameraState(_dmCamera.CenterMapX, _dmCamera.CenterMapY, mirroredZoom, rot);
                }
                else
                {
                    TvCamera = _tvCamera with { RotationDegrees = rot };
                }
                break;
            }
            case TvSyncMode.IndependentTv:
            {
                double zoom = tvScene.Model.TvZoom > 0.01 ? tvScene.Model.TvZoom : _tvCamera.Zoom;
                double cx = tvScene.Model.TvCenterX > 0 ? tvScene.Model.TvCenterX : tvScene.PixelWidth * 0.5;
                double cy = tvScene.Model.TvCenterY > 0 ? tvScene.Model.TvCenterY : tvScene.PixelHeight * 0.5;
                TvCamera = new CameraState(cx, cy, zoom, rot);
                break;
            }
        }
    }

    public void ApplyOnTvRulerCalibration()
    {
        uint effDpi = _selectedTvMonitor?.EffectiveDpiX ?? 96;
        double dpiScale = effDpi / 96.0;
        TvProfile.ManualPhysicalPpi = Math.Clamp(_calibrationRulerDips * dpiScale, 20.0, 600.0);
        IsTvCalibrationRulerVisible = false;
        SaveDefaultTvProfile();
        UpdateTvCameraSync();
        OnPropertyChanged(nameof(ComputedPhysicalPpiDisplay));
        StatusMessage = $"Calibrated 1-inch physical TV scale to {TvProfile.ManualPhysicalPpi:0.1} PPI.";
    }

    public void ResetToDiagonalInchesCalibration()
    {
        TvProfile.ManualPhysicalPpi = 0;
        SaveDefaultTvProfile();
        UpdateTvCameraSync();
        OnPropertyChanged(nameof(ComputedPhysicalPpiDisplay));
    }

    public void SetStandbyImage(string? imagePath)
    {
        TvProfile.StandbyImagePath = imagePath;
        ReloadStandbyArtwork();
        SaveDefaultTvProfile();
        HasUnsavedChanges = true;
    }

    #endregion

    #region Pre-Staged Handouts Gallery & Projection

    public async Task AddHandoutsFromFilesAsync(IEnumerable<string> filePaths)
    {
        foreach (string path in filePaths)
        {
            if (!File.Exists(path)) continue;
            var item = new HandoutItemModel
            {
                Title = Path.GetFileNameWithoutExtension(path),
                ImageFilePath = path,
                Thumbnail = await Task.Run(() => MapAssetService.LoadSimpleFrozenBitmap(path, 256))
            };
            _campaign.Handouts.Add(item);
            Handouts.Add(item);
            HasUnsavedChanges = true;
        }
        StatusMessage = $"Added handouts to gallery ({Handouts.Count} total).";
    }

    public void ProjectHandoutItem(HandoutItemModel item)
    {
        if (_liveHandoutItem is not null)
            _liveHandoutItem.IsLiveOnTv = false;

        var bmp = MapAssetService.LoadSimpleFrozenBitmap(item.ImageFilePath, 3840);
        if (bmp is not null)
        {
            _liveHandoutItem = item;
            item.IsLiveOnTv = true;
            ActiveHandoutTitle = item.Title;
            ActiveHandoutBitmap = bmp;
            StatusMessage = _isPlayerWindowOpen
                ? $"Projecting handout '{item.Title}' on TV."
                : $"Queued handout '{item.Title}' (Player TV is OFF — press F12 to display).";
        }
    }

    public void ShowAdHocHandoutOnTv(string imagePath)
    {
        if (_liveHandoutItem is not null)
        {
            _liveHandoutItem.IsLiveOnTv = false;
            _liveHandoutItem = null;
        }

        var bmp = MapAssetService.LoadSimpleFrozenBitmap(imagePath, 3840);
        if (bmp is not null)
        {
            ActiveHandoutTitle = Path.GetFileNameWithoutExtension(imagePath);
            ActiveHandoutBitmap = bmp;
            StatusMessage = _isPlayerWindowOpen
                ? $"Showing handout '{ActiveHandoutTitle}' on TV."
                : $"Queued handout '{ActiveHandoutTitle}' (Player TV is OFF — press F12 to display).";
        }
    }

    public void RemoveHandout(HandoutItemModel item)
    {
        if (ReferenceEquals(_liveHandoutItem, item))
            DismissHandout();

        Handouts.Remove(item);
        _campaign.Handouts.Remove(item);
        HasUnsavedChanges = true;
    }

    public void DismissHandout()
    {
        if (_liveHandoutItem is not null)
        {
            _liveHandoutItem.IsLiveOnTv = false;
            _liveHandoutItem = null;
        }
        ActiveHandoutBitmap = null;
        ActiveHandoutTitle = "";
        StatusMessage = "Dismissed TV handout.";
    }

    #endregion

    #region Unified Undo/Redo, Fog, & Tactical Layer Operations

    public void TriggerPing(Point mapPoint)
    {
        Color c = GridRenderer.ParseColorOrDefault(PencilColorHex, Colors.Cyan);
        _activePings.RemoveAll(p => (DateTime.UtcNow - p.StartedUtc).TotalSeconds > p.DurationSeconds);
        _activePings.Add(new ActivePingAnimation(mapPoint, c, DateTime.UtcNow));
        RequestViewportRepaint();
    }

    public void Undo()
    {
        if (_stagedScene?.Undo() == true)
        {
            HasUnsavedChanges = true;
            NotifyUndoRedoChanged();
            RequestViewportRepaint();
        }
    }

    public void Redo()
    {
        if (_stagedScene?.Redo() == true)
        {
            HasUnsavedChanges = true;
            NotifyUndoRedoChanged();
            RequestViewportRepaint();
        }
    }

    public void RevealAllFog()
    {
        if (_stagedScene?.FogEngine is null) return;
        var scene = _stagedScene;
        var targetFog = scene.FogEngine;
        bool prevLos = scene.UseDynamicLosFog;
        var prevRoomStates = scene.Rooms.ToDictionary(r => r, r => r.IsRevealed);

        scene.UseDynamicLosFog = false;
        targetFog.RevealAll();
        foreach (var r in scene.Rooms) r.IsRevealed = true;

        scene.RecordCustomHistoryStep(
            "Reveal All Fog",
            undoAction: () =>
            {
                targetFog.Undo();
                scene.UseDynamicLosFog = prevLos;
                foreach (var kv in prevRoomStates) kv.Key.IsRevealed = kv.Value;
            },
            redoAction: () =>
            {
                scene.UseDynamicLosFog = false;
                targetFog.Redo();
                foreach (var kv in prevRoomStates) kv.Key.IsRevealed = true;
            },
            targetFogEngine: targetFog);

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        RequestViewportRepaint();
        StatusMessage = "Revealed all Fog of War on active floor.";
    }

    public void HideAllFog() => HideAllFogForScene(_stagedScene);

    public void HideAllFogForScene(SceneViewModel? scene)
    {
        if (scene?.FogEngine is null) return;
        var targetFog = scene.FogEngine;
        bool prevLos = scene.UseDynamicLosFog;
        var prevRoomStates = scene.Rooms.ToDictionary(r => r, r => r.IsRevealed);

        scene.UseDynamicLosFog = false;
        targetFog.HideAll();
        foreach (var r in scene.Rooms) r.IsRevealed = false;

        scene.RecordCustomHistoryStep(
            "Hide All Fog",
            undoAction: () =>
            {
                targetFog.Undo();
                scene.UseDynamicLosFog = prevLos;
                foreach (var kv in prevRoomStates) kv.Key.IsRevealed = kv.Value;
            },
            redoAction: () =>
            {
                scene.UseDynamicLosFog = false;
                targetFog.Redo();
                foreach (var kv in prevRoomStates) kv.Key.IsRevealed = false;
            },
            targetFogEngine: targetFog);

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        RequestViewportRepaint();
        StatusMessage = ReferenceEquals(scene, _stagedScene)
            ? "Reset Fog of War to hidden on active floor."
            : $"Reset Fog of War to hidden on '{scene.Name}'.";
    }

    public void RevealExteriorFog()
    {
        var scene = _stagedScene;
        if (scene is not { IsDcvttScene: true } || scene.DmActiveFloor is not { } floor || floor.FogEngine is not { } targetFog)
            return;

        if (floor.Walls.Count == 0)
        {
            RevealAllFog();
            return;
        }

        var mask = WallAwareFogService.ComputeExteriorMask(floor.Walls, floor.Portals, scene.PixelWidth, scene.PixelHeight);
        bool prevLos = scene.UseDynamicLosFog;
        var prevRoomStates = scene.Rooms.ToDictionary(r => r, r => r.IsRevealed);

        scene.UseDynamicLosFog = false;
        targetFog.ApplyExteriorReveal(mask, FogFeatherSoftness);

        scene.RecordCustomHistoryStep(
            $"Reveal Outside ({floor.ShortCode})",
            undoAction: () =>
            {
                targetFog.Undo();
                scene.UseDynamicLosFog = prevLos;
                foreach (var kv in prevRoomStates) kv.Key.IsRevealed = kv.Value;
            },
            redoAction: () =>
            {
                scene.UseDynamicLosFog = false;
                targetFog.Redo();
            },
            targetFogEngine: targetFog);

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        RequestViewportRepaint();
        StatusMessage = $"Revealed outside on {floor.ShortCode} while keeping closed rooms hidden in Fog of War (click any door to reveal its room).";
    }

    public void RevealOrHideEnclosedRoomAt(SceneViewModel scene, Point mapPt, FogPaintOperation op)
    {
        if (!scene.IsDcvttScene || scene.DmActiveFloor is not { } floor || floor.FogEngine is not { } targetFog)
            return;

        var mask = WallAwareFogService.ComputeConnectedRegionMask(
            floor.Walls,
            floor.Portals,
            scene.PixelWidth,
            scene.PixelHeight,
            [mapPt]);

        bool prevLos = scene.UseDynamicLosFog;
        scene.UseDynamicLosFog = false;
        targetFog.ApplyFloodMask(mask, op, FogFeatherSoftness, recordUndo: true);

        scene.RecordCustomHistoryStep(
            $"{(op == FogPaintOperation.Reveal ? "Reveal" : "Hide")} Enclosed Room ({floor.ShortCode})",
            undoAction: () =>
            {
                targetFog.Undo();
                scene.UseDynamicLosFog = prevLos;
            },
            redoAction: () =>
            {
                scene.UseDynamicLosFog = false;
                targetFog.Redo();
            },
            targetFogEngine: targetFog);

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        RequestViewportRepaint();
        StatusMessage = $"{(op == FogPaintOperation.Reveal ? "Revealed" : "Hid")} enclosed room on {floor.ShortCode} (Ctrl+Z to undo).";
    }

    public void AddPencilStrokeWithHistory(PencilStrokeModel stroke)
    {
        var scene = _stagedScene;
        if (scene is null) return;

        scene.PencilStrokes.Add(stroke);
        scene.RecordCustomHistoryStep(
            "Pencil Sketch",
            undoAction: () => scene.PencilStrokes.Remove(stroke),
            redoAction: () => scene.PencilStrokes.Add(stroke));

        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public void ClearPencilDrawings()
    {
        var scene = _stagedScene;
        if (scene is null || scene.PencilStrokes.Count == 0) return;

        var snapshot = scene.PencilStrokes.ToList();
        scene.PencilStrokes.Clear();
        scene.RecordCustomHistoryStep(
            "Clear Sketches",
            undoAction: () => { foreach (var s in snapshot) scene.PencilStrokes.Add(s); },
            redoAction: () => scene.PencilStrokes.Clear());

        HasUnsavedChanges = true;
        RequestViewportRepaint();
        StatusMessage = "Cleared pencil sketches (Ctrl+Z to undo).";
    }

    public void ClearAllAoes()
    {
        var scene = _stagedScene;
        if (scene is null || scene.AoeTemplates.Count == 0) return;

        var snapshot = scene.AoeTemplates.ToList();
        SelectedAoeTemplate = null;
        scene.AoeTemplates.Clear();

        scene.RecordCustomHistoryStep(
            "Clear All Spell AoEs",
            undoAction: () => { foreach (var a in snapshot) scene.AoeTemplates.Add(a); },
            redoAction: () => { SelectedAoeTemplate = null; scene.AoeTemplates.Clear(); });

        HasUnsavedChanges = true;
        RequestViewportRepaint();
        StatusMessage = $"Cleared {snapshot.Count} spell templates (Ctrl+Z to undo).";
    }

    public void ClearAllTokens()
    {
        var scene = _stagedScene;
        if (scene is null || scene.Tokens.Count == 0) return;

        var snapshot = scene.Tokens.ToList();
        SelectedToken = null;
        scene.Tokens.Clear();

        scene.RecordCustomHistoryStep(
            "Clear All Rings & Tokens",
            undoAction: () => { foreach (var t in snapshot) scene.Tokens.Add(t); },
            redoAction: () => { SelectedToken = null; scene.Tokens.Clear(); });

        HasUnsavedChanges = true;
        RequestViewportRepaint();
        StatusMessage = $"Cleared {snapshot.Count} rings/tokens (Ctrl+Z to undo).";
    }

    public void ClearAllRooms()
    {
        var scene = _stagedScene;
        if (scene is null || scene.Rooms.Count == 0) return;

        var snapshot = scene.Rooms.ToList();
        scene.Rooms.Clear();

        scene.RecordCustomHistoryStep(
            "Clear Fog Rooms",
            undoAction: () => { foreach (var r in snapshot) scene.Rooms.Add(r); },
            redoAction: () => scene.Rooms.Clear());

        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public void ClearAllDmPins()
    {
        var scene = _stagedScene;
        if (scene is null || scene.DmPins.Count == 0) return;

        var snapshot = scene.DmPins.ToList();
        SelectedDmPin = null;
        scene.DmPins.Clear();

        scene.RecordCustomHistoryStep(
            "Clear DM Pins",
            undoAction: () => { foreach (var p in snapshot) scene.DmPins.Add(p); },
            redoAction: () => { SelectedDmPin = null; scene.DmPins.Clear(); });

        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public TokenMarkerModel PlaceNewTokenAt(Point mapPoint)
    {
        var scene = _stagedScene ?? throw new InvalidOperationException("No active staged scene.");

        Point pos = _snapTokensToGrid ? SnapPointToCellCenter(mapPoint, scene.Grid, _newTokenSizeCells) : mapPoint;
        string label = _newTokenKind == TokenMarkerKind.NumberedToken
            ? (string.IsNullOrWhiteSpace(_newTokenLabel) ? $"M{_monsterAutoNumber++}" : _newTokenLabel)
            : _newTokenLabel;

        var token = new TokenMarkerModel
        {
            Kind = _newTokenKind,
            MapX = pos.X,
            MapY = pos.Y,
            SizeCells = _newTokenSizeCells,
            AuraRadiusFeet = _newTokenAuraFeet,
            Label = label,
            ColorHex = _newTokenColorHex,
            VisibleToPlayers = true
        };

        scene.Tokens.Add(token);
        scene.RecordCustomHistoryStep(
            "Add Ring/Token",
            undoAction: () => { if (ReferenceEquals(SelectedToken, token)) SelectedToken = null; scene.Tokens.Remove(token); },
            redoAction: () => scene.Tokens.Add(token));

        SelectedToken = token;
        HasUnsavedChanges = true;
        RequestViewportRepaint();
        return token;
    }

    public AoeTemplateModel PlaceNewAoeAt(Point mapPoint)
    {
        var scene = _stagedScene ?? throw new InvalidOperationException("No active staged scene.");

        var aoe = new AoeTemplateModel
        {
            Shape = _newAoeShape,
            OriginX = mapPoint.X,
            OriginY = mapPoint.Y,
            SizeFeet = _newAoeSizeFeet,
            WidthFeet = _newAoeWidthFeet,
            DirectionDegrees = 0,
            ColorHex = _newAoeColorHex,
            Label = $"{_newAoeSizeFeet:0}ft {_newAoeShape}"
        };

        scene.AoeTemplates.Add(aoe);
        scene.RecordCustomHistoryStep(
            "Add Spell AoE",
            undoAction: () => { if (ReferenceEquals(SelectedAoeTemplate, aoe)) SelectedAoeTemplate = null; scene.AoeTemplates.Remove(aoe); },
            redoAction: () => scene.AoeTemplates.Add(aoe));

        SelectedAoeTemplate = aoe;
        HasUnsavedChanges = true;
        RequestViewportRepaint();
        return aoe;
    }

    public DmPinModel PlaceNewDmPinAt(Point mapPoint)
    {
        var scene = _stagedScene ?? throw new InvalidOperationException("No active staged scene.");

        int num = scene.DmPins.Count + 1;
        var pin = new DmPinModel
        {
            MapX = mapPoint.X,
            MapY = mapPoint.Y,
            PinNumber = num,
            Code = $"#{num}",
            Title = $"Location {num}",
            Notes = "",
            LevelId = scene.DmActiveFloor?.Id
        };

        scene.DmPins.Add(pin);
        scene.RecordCustomHistoryStep(
            "Add DM Pin",
            undoAction: () => { if (ReferenceEquals(SelectedDmPin, pin)) SelectedDmPin = null; scene.DmPins.Remove(pin); },
            redoAction: () => scene.DmPins.Add(pin));

        SelectedDmPin = pin;
        HasUnsavedChanges = true;
        RequestViewportRepaint(ViewportRepaintTarget.Dm);
        return pin;
    }

    #region Multi-Floor .dcvtt Portals, Spoiler Pin Reveals, Wiki-Links & World Navigation

    public async Task SelectDcvttFloorAsync(DcvttFloorRuntime floor)
    {
        if (_stagedScene is null || !_stagedScene.IsDcvttScene) return;
        await _stagedScene.SelectFloorAsync(floor.Id, affectDm: true, affectTv: _stagedScene.SyncTvFloor);
        StatusMessage = _stagedScene.SyncTvFloor
            ? $"Active Floor (DM & TV): {floor.ShortCode} — {floor.Name} ({floor.ElevationBadge})"
            : $"DM Floor Preview: {floor.ShortCode} — {floor.Name} (TV remains on {_stagedScene.TvActiveFloor?.ShortCode})";
    }

    public async Task StepActiveFloorAsync(int delta)
    {
        if (_stagedScene is not { IsDcvttScene: true } scene || scene.Floors.Count <= 1) return;
        int curIdx = scene.DmActiveFloor is { } cur ? scene.Floors.IndexOf(cur) : 0;
        if (curIdx < 0) curIdx = 0;
        int nextIdx = Math.Clamp(curIdx + delta, 0, scene.Floors.Count - 1);
        if (nextIdx == curIdx) return;
        await SelectDcvttFloorAsync(scene.Floors[nextIdx]);
    }

    public void RotateSelectedAoeBy(double deltaDegrees)
    {
        if (_stagedScene is not { } scene || _selectedAoeTemplate is not { } aoe) return;

        double prevDeg = aoe.DirectionDegrees;
        double nextDeg = ((prevDeg + deltaDegrees + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        aoe.DirectionDegrees = Math.Round(nextDeg, 1);

        scene.RecordCustomHistoryStep(
            "Rotate Spell AoE",
            undoAction: () => aoe.DirectionDegrees = prevDeg,
            redoAction: () => aoe.DirectionDegrees = Math.Round(nextDeg, 1));

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        RequestViewportRepaint();
    }

    public void NudgeFogBrushRadius(double factor)
    {
        FogBrushRadius *= factor;
    }

    public void TogglePortalClosed(SceneViewModel scene, RuntimePortalModel portal)
    {
        var floor = scene.Floors.FirstOrDefault(f => f.Portals.Contains(portal)) ?? scene.DmActiveFloor;
        if (floor is null) return;

        bool prev = portal.Closed;
        bool next = !prev;

        // If opening a closed portal in Manual Fog mode with Auto-Reveal enabled,
        // flood-reveal the enclosed hidden room right behind the doorway in the same Undo step!
        FloodRegionMask? autoRoomMask = null;
        FogEngine? targetFog = floor.FogEngine;
        if (prev && !next && !scene.UseDynamicLosFog && _autoRevealRoomOnDoorOpen &&
            floor.Walls.Count > 0 && targetFog is not null)
        {
            var (rawA, rawB) = WallAwareFogService.GetPortalSideProbePoints(portal, scene.Grid.PixelsPerCell);
            Point sideA = new(Math.Clamp(rawA.X, 2, Math.Max(2, scene.PixelWidth - 3)), Math.Clamp(rawA.Y, 2, Math.Max(2, scene.PixelHeight - 3)));
            Point sideB = new(Math.Clamp(rawB.X, 2, Math.Max(2, scene.PixelWidth - 3)), Math.Clamp(rawB.Y, 2, Math.Max(2, scene.PixelHeight - 3)));

            byte alphaA = targetFog.SampleAlphaAtMapPoint(sideA.X, sideA.Y);
            byte alphaB = targetFog.SampleAlphaAtMapPoint(sideB.X, sideB.Y);

            Point? hiddenSeed = (alphaA < 128 && alphaB >= 128) ? sideB
                : ((alphaB < 128 && alphaA >= 128) ? sideA : null);

            if (hiddenSeed is Point seed)
            {
                // Keep `portal` closed during BFS so flood stops strictly inside the newly entered room!
                autoRoomMask = WallAwareFogService.ComputeConnectedRegionMask(
                    floor.Walls,
                    floor.Portals,
                    scene.PixelWidth,
                    scene.PixelHeight,
                    [seed]);
            }
        }

        void ApplyState(bool state)
        {
            portal.Closed = state;
            floor.NotifyPortalGeometryChanged();
            floor.LightingEngine?.InvalidatePortals([portal]);
            RequestViewportRepaint(ViewportRepaintTarget.Both);
        }

        ApplyState(next);

        if (autoRoomMask is not null && targetFog is not null)
        {
            targetFog.ApplyFloodMask(autoRoomMask, FogPaintOperation.Reveal, FogFeatherSoftness, recordUndo: true);
            RequestViewportRepaint();

            scene.RecordCustomHistoryStep(
                $"Open {portal.Kind} & Reveal Room",
                undoAction: () =>
                {
                    targetFog.Undo();
                    ApplyState(prev);
                },
                redoAction: () =>
                {
                    ApplyState(next);
                    targetFog.Redo();
                },
                targetFogEngine: targetFog);

            HasUnsavedChanges = true;
            NotifyUndoRedoChanged();
            StatusMessage = $"{Capitalize(portal.Kind)} on {floor.ShortCode}: OPEN — auto-revealed enclosed room (Ctrl+Z to undo).";
            return;
        }

        scene.RecordCustomHistoryStep(
            $"{(next ? "Close" : "Open")} {portal.Kind}",
            undoAction: () => ApplyState(prev),
            redoAction: () => ApplyState(next));

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        StatusMessage = $"{Capitalize(portal.Kind)} on {floor.ShortCode}: {(next ? "CLOSED" : "OPEN")}{(portal.Locked ? " (LOCKED)" : "")}";
    }

    public void SetAllFloorPortalsClosed(SceneViewModel scene, bool closed)
    {
        var floor = scene.DmActiveFloor;
        if (floor is null || floor.Portals.Count == 0) return;

        var prevStates = floor.Portals.ToDictionary(p => p, p => p.Closed);
        if (prevStates.Values.All(c => c == closed))
        {
            StatusMessage = $"All {floor.Portals.Count} portals on {floor.ShortCode} are already {(closed ? "CLOSED" : "OPEN")}.";
            return;
        }

        void ApplyAll(bool isClosed)
        {
            foreach (var p in floor.Portals) p.Closed = isClosed;
            floor.NotifyPortalGeometryChanged();
            floor.LightingEngine?.InvalidateCache();
            RequestViewportRepaint();
        }

        ApplyAll(closed);
        scene.RecordCustomHistoryStep(
            $"{(closed ? "Close" : "Open")} All Doors ({floor.ShortCode})",
            undoAction: () =>
            {
                foreach (var kv in prevStates) kv.Key.Closed = kv.Value;
                floor.NotifyPortalGeometryChanged();
                floor.LightingEngine?.InvalidateCache();
                RequestViewportRepaint();
            },
            redoAction: () => ApplyAll(closed));

        HasUnsavedChanges = true;
        NotifyUndoRedoChanged();
        StatusMessage = $"{(closed ? "Closed" : "Opened")} all {floor.Portals.Count} doors on {floor.ShortCode}.";
    }

    public void TogglePortalLocked(SceneViewModel scene, RuntimePortalModel portal)
    {
        var floor = scene.Floors.FirstOrDefault(f => f.Portals.Contains(portal)) ?? scene.DmActiveFloor;
        if (floor is null) return;

        bool prev = portal.Locked;
        bool next = !prev;
        portal.Locked = next;
        HasUnsavedChanges = true;
        RequestViewportRepaint();
        StatusMessage = $"{Capitalize(portal.Kind)} on {floor.ShortCode}: {(next ? "LOCKED" : "UNLOCKED")}";
    }

    public void TogglePortalBlocksLight(SceneViewModel scene, RuntimePortalModel portal)
    {
        var floor = scene.Floors.FirstOrDefault(f => f.Portals.Contains(portal)) ?? scene.DmActiveFloor;
        if (floor is null) return;

        portal.BlocksLightWhenClosed = !portal.BlocksLightWhenClosed;
        floor.NotifyPortalGeometryChanged();
        floor.LightingEngine?.InvalidatePortals([portal]);
        HasUnsavedChanges = true;
        RequestViewportRepaint(ViewportRepaintTarget.Both);
    }

    public void TogglePinRevealedToPlayers(DmPinModel pin)
    {
        pin.RevealedToPlayers = !pin.RevealedToPlayers;
        HasUnsavedChanges = true;
        RequestViewportRepaint();
        StatusMessage = pin.RevealedToPlayers
            ? $"Revealed pin '{pin.Code} {pin.Title}' onto Player TV."
            : $"Hid pin '{pin.Code} {pin.Title}' from Player TV (DM-only).";
    }

    public async Task JumpToWikiLinkTargetAsync(string linkText)
    {
        if (_stagedScene is null || string.IsNullOrWhiteSpace(linkText)) return;
        string q = linkText.Trim();

        // 1. Match DM Pin on current campaign scene (Title, Code, PinNumber, or Aliases)
        var pinMatch = _stagedScene.DmPins.FirstOrDefault(p =>
            string.Equals(p.Title, q, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Code, q, StringComparison.OrdinalIgnoreCase) ||
            (p.PinNumber > 0 && string.Equals($"#{p.PinNumber}", q, StringComparison.OrdinalIgnoreCase)) ||
            p.Aliases.Any(a => string.Equals(a, q, StringComparison.OrdinalIgnoreCase)));

        if (pinMatch is not null)
        {
            if (_stagedScene.IsDcvttScene && !string.IsNullOrEmpty(pinMatch.LevelId) &&
                _stagedScene.DmActiveFloor?.Id != pinMatch.LevelId)
            {
                await _stagedScene.SelectFloorAsync(pinMatch.LevelId, affectDm: true, affectTv: _stagedScene.SyncTvFloor);
            }
            SelectedDmPin = pinMatch;
            DmCamera = DmCamera with { CenterMapX = pinMatch.MapX, CenterMapY = pinMatch.MapY };
            StatusMessage = $"Jumped to [[{q}]] → {pinMatch.Code} {pinMatch.Title}";
            return;
        }

        // 2. Match World SubMapPin or World Label
        var subPin = _stagedScene.WorldSubMapPins.FirstOrDefault(sp =>
            string.Equals(sp.Label, q, StringComparison.OrdinalIgnoreCase) ||
            (sp.Aliases?.Any(a => string.Equals(a, q, StringComparison.OrdinalIgnoreCase)) ?? false));
        if (subPin is not null)
        {
            await JumpToWorldSubMapPinAsync(subPin);
            return;
        }

        var wLbl = _stagedScene.WorldLabels.FirstOrDefault(l =>
            string.Equals(l.Text, q, StringComparison.OrdinalIgnoreCase));
        if (wLbl is not null)
        {
            await JumpToWorldLabelAsync(wLbl);
            return;
        }

        StatusMessage = $"Wiki-Link [[{q}]] — matching encounter dossier or scene not loaded in this workspace.";
    }

    public async Task JumpToWorldLabelAsync(DcvttWorldLabel label)
    {
        if (_stagedScene is null || !_stagedScene.IsDcvttScene || _stagedScene.DcvttManifest?.Canvas is not { } c)
            return;

        if (!string.IsNullOrEmpty(label.LevelId) && _stagedScene.DmActiveFloor?.Id != label.LevelId)
        {
            await _stagedScene.SelectFloorAsync(label.LevelId, affectDm: true, affectTv: _stagedScene.SyncTvFloor);
        }

        double scaleX = _stagedScene.PixelWidth / Math.Max(0.0001, c.WidthCells);
        double scaleY = _stagedScene.PixelHeight / Math.Max(0.0001, c.HeightCells);
        Point target = new(label.X * scaleX, label.Y * scaleY);
        DmCamera = DmCamera with { CenterMapX = target.X, CenterMapY = target.Y };
        StatusMessage = $"Centered on world label '{label.Text}' ({label.Category}){(label.DmOnly ? " [DM Only]" : "")}.";
    }

    public async Task JumpToWorldSubMapPinAsync(DcvttSubMapPin pin)
    {
        if (_stagedScene is null) return;

        // If another loaded scene in the campaign matches the linked map/bundle title, switch to it!
        if (!string.IsNullOrWhiteSpace(pin.LinkedDocTitle) || !string.IsNullOrWhiteSpace(pin.TargetDocId))
        {
            var matchedScene = Scenes.FirstOrDefault(s =>
                !ReferenceEquals(s, _stagedScene) &&
                ((!string.IsNullOrWhiteSpace(pin.TargetDocId) &&
                  string.Equals(s.DcvttManifest?.Id, pin.TargetDocId, StringComparison.OrdinalIgnoreCase)) ||
                 (!string.IsNullOrWhiteSpace(pin.LinkedDocTitle) &&
                  s.Name.Contains(pin.LinkedDocTitle.Replace(".dcmap", "", StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase))));

            if (matchedScene is not null)
            {
                await SelectAndStageSceneAsync(matchedScene, pushIfFirstOrAuto: false);
                StatusMessage = $"Navigated from sub-map pin '{pin.Label}' → '{matchedScene.Name}'.";
                return;
            }
        }

        if (_stagedScene.IsDcvttScene && _stagedScene.DcvttManifest?.Canvas is { } c)
        {
            if (!string.IsNullOrEmpty(pin.LevelId) && _stagedScene.DmActiveFloor?.Id != pin.LevelId)
            {
                await _stagedScene.SelectFloorAsync(pin.LevelId, affectDm: true, affectTv: _stagedScene.SyncTvFloor);
            }

            double scaleX = _stagedScene.PixelWidth / Math.Max(0.0001, c.WidthCells);
            double scaleY = _stagedScene.PixelHeight / Math.Max(0.0001, c.HeightCells);
            DmCamera = DmCamera with { CenterMapX = pin.X * scaleX, CenterMapY = pin.Y * scaleY };
            StatusMessage = $"Sub-Map Pin: '{pin.Label}'{(string.IsNullOrWhiteSpace(pin.Notes) ? "" : $" — {pin.Notes}")}";
        }
    }

    private static string Capitalize(string raw) =>
        string.IsNullOrEmpty(raw) ? raw : char.ToUpperInvariant(raw[0]) + raw[1..];

    #endregion

    public void DeleteToken(TokenMarkerModel tok)
    {
        var scene = _stagedScene;
        if (scene is null || !scene.Tokens.Contains(tok)) return;
        if (ReferenceEquals(SelectedToken, tok)) SelectedToken = null;
        scene.Tokens.Remove(tok);
        scene.RecordCustomHistoryStep("Delete Token", () => scene.Tokens.Add(tok), () => scene.Tokens.Remove(tok));
        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public void DeleteAoe(AoeTemplateModel aoe)
    {
        var scene = _stagedScene;
        if (scene is null || !scene.AoeTemplates.Contains(aoe)) return;
        if (ReferenceEquals(SelectedAoeTemplate, aoe)) SelectedAoeTemplate = null;
        scene.AoeTemplates.Remove(aoe);
        scene.RecordCustomHistoryStep("Delete Spell AoE", () => scene.AoeTemplates.Add(aoe), () => scene.AoeTemplates.Remove(aoe));
        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public void DeleteDmPin(DmPinModel pin)
    {
        var scene = _stagedScene;
        if (scene is null || !scene.DmPins.Contains(pin)) return;
        if (ReferenceEquals(SelectedDmPin, pin)) SelectedDmPin = null;
        scene.DmPins.Remove(pin);
        scene.RecordCustomHistoryStep("Delete DM Pin", () => scene.DmPins.Add(pin), () => scene.DmPins.Remove(pin));
        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public void DeleteRoom(FogRoomRegion room)
    {
        var scene = _stagedScene;
        if (scene is null || !scene.Rooms.Contains(room)) return;
        scene.Rooms.Remove(room);
        scene.RecordCustomHistoryStep("Delete Room", () => scene.Rooms.Add(room), () => scene.Rooms.Remove(room));
        HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    public void DeleteSelectedElement()
    {
        if (_selectedToken is not null) DeleteToken(_selectedToken);
        else if (_selectedAoeTemplate is not null) DeleteAoe(_selectedAoeTemplate);
        else if (_selectedDmPin is not null) DeleteDmPin(_selectedDmPin);
    }

    public Point SnapPointToCellCenter(Point mapPt, GridSettings grid, double tokenSizeCells = 1.0)
    {
        if (grid.GridType != GridType.Square) return mapPt;
        double step = Math.Max(8.0, grid.PixelsPerCell);
        double ox = ((grid.OffsetX % step) + step) % step;
        double oy = ((grid.OffsetY % step) + step) % step;

        bool isEvenSize = Math.Abs((tokenSizeCells % 2.0) - 0.0) < 0.1;
        double halfShift = isEvenSize ? 0.0 : step * 0.5;

        double sx = Math.Round((mapPt.X - ox - halfShift) / step) * step + ox + halfShift;
        double sy = Math.Round((mapPt.Y - oy - halfShift) / step) * step + oy + halfShift;
        return new Point(sx, sy);
    }

    #endregion

    #region Campaign Persistence

    public async Task SaveCampaignAsync(string filePath, bool recordRecent = true)
    {
        foreach (var s in Scenes)
            s.PersistRuntimeStateToModel();

        _campaign.DmFogOpacity = _dmFogOpacity;
        _campaign.ActiveStagedSceneId = _stagedScene?.Id;
        _campaign.ActiveTvSceneId = _liveTvScene?.Id;

        await CampaignStorageService.SaveCampaignAsync(_campaign, filePath);
        if (recordRecent && !SuppressUserSettingsPersistence)
        {
            CampaignStorageService.RecordRecentCampaign(filePath);
            RefreshRecentCampaigns();
        }
        CurrentCampaignFilePath = filePath;
        HasUnsavedChanges = false;
        StatusMessage = $"Saved campaign to '{Path.GetFileName(filePath)}'.";
    }

    public async Task LoadCampaignAsync(string filePath, bool recordRecent = true)
    {
        var loaded = await CampaignStorageService.LoadCampaignAsync(filePath);

        _isSuppressingDirtyTracking = true;
        try
        {
            foreach (var old in Scenes) old.Dispose();
            Scenes.Clear();
            Handouts.Clear();
            DismissHandout();
            StagedScene = null;
            LiveTvScene = null;

            _campaign = loaded;
            _dmFogOpacity = loaded.DmFogOpacity;
            HookTvProfileEvents();
            RefreshMonitors();
            ReloadStandbyArtwork();

            foreach (var model in _campaign.Scenes)
            {
                var svm = AttachSceneViewModel(model);
                Scenes.Add(svm);
                _ = svm.LoadThumbnailOnlyAsync();
            }

            foreach (var h in _campaign.Handouts)
            {
                Handouts.Add(h);
                _ = Task.Run(() =>
                {
                    var thumb = MapAssetService.LoadSimpleFrozenBitmap(h.ImageFilePath, 256);
                    Application.Current?.Dispatcher.InvokeAsync(() => h.Thumbnail = thumb);
                });
            }

            var toStage = Scenes.FirstOrDefault(s => s.Id == _campaign.ActiveStagedSceneId) ?? Scenes.FirstOrDefault();
            var toLive = Scenes.FirstOrDefault(s => s.Id == _campaign.ActiveTvSceneId) ?? toStage;

            if (toLive is not null)
            {
                await toLive.EnsureHydratedAsync();
                LiveTvScene = toLive;
            }

            if (toStage is not null)
            {
                await SelectAndStageSceneAsync(toStage, pushIfFirstOrAuto: false);
            }
        }
        finally
        {
            _isSuppressingDirtyTracking = false;
        }

        if (recordRecent && !SuppressUserSettingsPersistence)
        {
            CampaignStorageService.RecordRecentCampaign(filePath);
            RefreshRecentCampaigns();
        }
        CurrentCampaignFilePath = filePath;
        HasUnsavedChanges = false;

        OnPropertyChanged(nameof(CampaignName));
        OnPropertyChanged(nameof(TvProfile));
        OnPropertyChanged(nameof(DmFogOpacity));
        OnPropertyChanged(nameof(AutoPushSceneOnSelect));
        OnPropertyChanged(nameof(ComputedPhysicalPpiDisplay));
        StatusMessage = $"Opened campaign '{CampaignName}' ({Scenes.Count} scenes, {Handouts.Count} handouts).";
    }

    private static readonly HashSet<string> SupportedStartupMapExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dcvtt", ".dd2vtt", ".uvtt", ".df2vtt",
        ".png", ".jpg", ".jpeg", ".webp", ".bmp",
        ".mp4", ".webm", ".mkv", ".avi", ".mov"
    };

    /// <summary>
    /// Opens a .dicechaos campaign and/or supported map/bundle/video files supplied via Windows file association or CLI args.
    /// </summary>
    public async Task<bool> OpenStartupFilesAsync(IEnumerable<string> args, bool recordRecent = true)
    {
        string? campaignFile = null;
        List<string> mapFiles = [];

        foreach (string raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string cleaned = raw.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(cleaned) || cleaned.StartsWith('-') || cleaned.StartsWith('/'))
                continue;
            if (!File.Exists(cleaned))
                continue;

            string ext = Path.GetExtension(cleaned);
            if (ext.Equals(".dicechaos", StringComparison.OrdinalIgnoreCase))
            {
                campaignFile ??= cleaned;
            }
            else if (SupportedStartupMapExtensions.Contains(ext))
            {
                mapFiles.Add(cleaned);
            }
        }

        if (campaignFile is not null)
        {
            await LoadCampaignAsync(campaignFile, recordRecent: recordRecent);
            if (mapFiles.Count > 0)
            {
                await AddScenesFromFilesAsync(mapFiles);
            }
            return true;
        }

        if (mapFiles.Count > 0)
        {
            await AddScenesFromFilesAsync(mapFiles);
            return true;
        }

        return false;
    }

    public void NewCampaign()
    {
        foreach (var old in Scenes) old.Dispose();
        Scenes.Clear();
        Handouts.Clear();
        DismissHandout();
        StagedScene = null;
        LiveTvScene = null;

        var savedTv = TvProfile;
        _campaign = new CampaignProject { TvProfile = savedTv };
        CurrentCampaignFilePath = null;
        HasUnsavedChanges = false;
        OnPropertyChanged(nameof(CampaignName));
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = "Started new campaign workspace.";
    }

    #endregion

    public void NotifyUndoRedoChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void RequestViewportRepaint(ViewportRepaintTarget target = ViewportRepaintTarget.Both)
    {
        if ((target & ViewportRepaintTarget.Tv) != 0)
        {
            RefreshTvVisibilityBannerState();
        }
        ViewportRepaintRequested?.Invoke(this, target);
    }

    private SceneViewModel AttachSceneViewModel(
        MapScene model,
        LoadedMapAsset? preloaded = null,
        DcvttArchiveSummary? dcvttSummary = null)
    {
        var svm = new SceneViewModel(model, preloaded, dcvttSummary)
        {
            IsTvPowerOn = _isPlayerWindowOpen
        };
        svm.ApplyPerformanceBudget(_activePerformanceBudget, EffectiveMaxPlateDimension);
        svm.VisualContentInvalidated += (_, target) => RequestViewportRepaint(target);

        svm.Model.Grid.PropertyChanged += (_, _) =>
        {
            if (!_isSuppressingDirtyTracking && !svm.IsLoading)
                HasUnsavedChanges = true;
        };

        svm.PropertyChanged += (_, e) =>
        {
            if (!_isSuppressingDirtyTracking && !svm.IsLoading &&
                e.PropertyName is nameof(SceneViewModel.Name)
                    or nameof(SceneViewModel.ActiveLightingPreset)
                    or nameof(SceneViewModel.UseDaylightPlate)
                    or nameof(SceneViewModel.IsDynamicLightingEnabled)
                    or nameof(SceneViewModel.UseDynamicLosFog)
                    or nameof(SceneViewModel.DynamicLosIncludeExterior))
            {
                HasUnsavedChanges = true;
            }
        };

        foreach (var t in svm.Tokens) HookTokenEvents(t);
        foreach (var a in svm.AoeTemplates) HookAoeEvents(a);
        foreach (var p in svm.DmPins) HookDmPinEvents(p);

        svm.Tokens.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null) foreach (TokenMarkerModel t in e.OldItems) t.PropertyChanged -= OnTokenPropertyChanged;
            if (e.NewItems is not null) foreach (TokenMarkerModel t in e.NewItems) HookTokenEvents(t);
        };
        svm.AoeTemplates.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null) foreach (AoeTemplateModel a in e.OldItems) a.PropertyChanged -= OnAoePropertyChanged;
            if (e.NewItems is not null) foreach (AoeTemplateModel a in e.NewItems) HookAoeEvents(a);
        };
        svm.DmPins.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null) foreach (DmPinModel p in e.OldItems) p.PropertyChanged -= OnDmPinPropertyChanged;
            if (e.NewItems is not null) foreach (DmPinModel p in e.NewItems) HookDmPinEvents(p);
        };

        return svm;
    }

    private void HookTokenEvents(TokenMarkerModel t)
    {
        t.PropertyChanged -= OnTokenPropertyChanged;
        t.PropertyChanged += OnTokenPropertyChanged;
    }

    private void HookAoeEvents(AoeTemplateModel a)
    {
        a.PropertyChanged -= OnAoePropertyChanged;
        a.PropertyChanged += OnAoePropertyChanged;
    }

    private void HookDmPinEvents(DmPinModel p)
    {
        p.PropertyChanged -= OnDmPinPropertyChanged;
        p.PropertyChanged += OnDmPinPropertyChanged;
    }

    private void OnTokenPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isSuppressingDirtyTracking) HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    private void OnAoePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isSuppressingDirtyTracking) HasUnsavedChanges = true;
        RequestViewportRepaint();
    }

    private void OnDmPinPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isSuppressingDirtyTracking) HasUnsavedChanges = true;
        if (sender is DmPinModel pin)
        {
            if (ReferenceEquals(SelectedDmPin, pin))
                RebuildSelectedPinWikiLinks();
            bool affectsTv = pin.RevealedToPlayers || e.PropertyName == nameof(DmPinModel.RevealedToPlayers);
            RequestViewportRepaint(affectsTv ? ViewportRepaintTarget.Both : ViewportRepaintTarget.Dm);
        }
        else
        {
            RequestViewportRepaint();
        }
    }

    private void OnSceneHistoryChanged(object? sender, EventArgs e) => NotifyUndoRedoChanged();

    private void OnStagedScenePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SceneViewModel.HasActiveLightingPresets)
            or nameof(SceneViewModel.IsDynamicLightingEnabled)
            or nameof(SceneViewModel.IsDcvttScene))
        {
            OnPropertyChanged(nameof(IsAmbientTopRightVisible));
        }
    }

    private void CleanupInactiveScenes()
    {
        foreach (var s in Scenes)
            s.DehydrateIfInactive();
    }

    private void HookTvProfileEvents()
    {
        TvProfile.PropertyChanged += (_, e) =>
        {
            if (_isUpdatingTvProfile) return;

            if (e.PropertyName is nameof(TvDisplayProfile.DiagonalInches)
                or nameof(TvDisplayProfile.ManualPhysicalPpi)
                or nameof(TvDisplayProfile.RotationAngle)
                or nameof(TvDisplayProfile.SyncMode))
            {
                if (e.PropertyName == nameof(TvDisplayProfile.DiagonalInches) && TvProfile.ManualPhysicalPpi > 0)
                {
                    _isUpdatingTvProfile = true;
                    try
                    {
                        TvProfile.ManualPhysicalPpi = 0;
                    }
                    finally
                    {
                        _isUpdatingTvProfile = false;
                    }
                }

                var prevCam = TvCamera;
                UpdateTvCameraSync();
                if (!_suppressTvProfileSave)
                {
                    SaveDefaultTvProfile();
                }
                OnPropertyChanged(nameof(ComputedPhysicalPpiDisplay));
                if (TvCamera == prevCam)
                {
                    RequestViewportRepaint();
                }
            }
        };
    }

    private void ReloadStandbyArtwork()
    {
        StandbyArtworkBitmap = MapAssetService.LoadSimpleFrozenBitmap(TvProfile.StandbyImagePath, 3840);
        RequestViewportRepaint();
    }

    private void SaveDefaultTvProfile()
    {
        if (_suppressTvProfileSave || SuppressUserSettingsPersistence) return;
        var settings = CampaignStorageService.LoadUserSettings();
        settings.DefaultTvProfile = TvProfile;
        CampaignStorageService.SaveUserSettings(settings);
    }

    public void Dispose()
    {
        foreach (var s in Scenes)
            s.Dispose();
    }
}
