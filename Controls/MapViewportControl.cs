using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;

namespace DiceChaosDisplay.Controls;

public sealed class MapViewportControl : FrameworkElement
{
    private static readonly Typeface BadgeTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly DrawingGroup DmFogHatchGroup = CreateDmFogHatchGroup();
    private static readonly SolidColorBrush DmBackgroundBrush = CreateFrozenBrush(Color.FromRgb(16, 19, 26));
    private static readonly SolidColorBrush TvBackgroundBrush = CreateFrozenBrush(Colors.Black);
    private static readonly SolidColorBrush PortalBgBrush = CreateFrozenBrush(Color.FromArgb(235, 18, 22, 32));
    private static readonly SolidColorBrush PillBgBrush = CreateFrozenBrush(Color.FromArgb(232, 18, 23, 34));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static DrawingGroup CreateDmFogHatchGroup()
    {
        var group = new DrawingGroup();
        var tint = new SolidColorBrush(Color.FromArgb(42, 18, 28, 52));
        tint.Freeze();
        group.Children.Add(new GeometryDrawing(tint, null, new RectangleGeometry(new Rect(0, 0, 1, 1))));

        var hatchPen = new Pen(new SolidColorBrush(Color.FromArgb(62, 125, 211, 252)), 0.08);
        hatchPen.Freeze();

        var lines = new GeometryGroup();
        lines.Children.Add(new LineGeometry(new Point(0, 1), new Point(1, 0)));
        lines.Children.Add(new LineGeometry(new Point(-0.5, 0.5), new Point(0.5, -0.5)));
        lines.Children.Add(new LineGeometry(new Point(0.5, 1.5), new Point(1.5, 0.5)));
        lines.Freeze();

        group.Children.Add(new GeometryDrawing(null, hatchPen, lines));
        group.Freeze();
        return group;
    }

    public static readonly DependencyProperty ViewModelProperty =
        DependencyProperty.Register(
            nameof(ViewModel),
            typeof(MainViewModel),
            typeof(MapViewportControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnViewModelChanged));

    public static readonly DependencyProperty IsDmViewProperty =
        DependencyProperty.Register(
            nameof(IsDmView),
            typeof(bool),
            typeof(MapViewportControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public MainViewModel? ViewModel
    {
        get => (MainViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public bool IsDmView
    {
        get => (bool)GetValue(IsDmViewProperty);
        set => SetValue(IsDmViewProperty, value);
    }

    // Interaction state (DM View only)
    private bool _isMiddlePanning;
    private bool _isCtrlMiddlePanningTv;
    private bool _isLeftCanvasPanning;
    private Point _lastPanScreenPt;

    private bool _isDraggingTvFrame;
    private Vector _tvFrameGrabMapOffset;
    private Rect? _tvBadgeMapHitRect;

    private bool _isPaintingFogBrush;
    private FogPaintOperation _activeBrushOp;

    private bool _isDraggingFogBox;
    private Point _fogBoxStartMapPt;
    private Point _fogBoxCurrentMapPt;

    private bool _isDraggingRuler;

    private readonly List<Point2D> _polygonDraftPoints = new();

    private PencilStrokeModel? _activePencilStroke;

    private TokenMarkerModel? _draggingToken;
    private AoeTemplateModel? _draggingAoeOrigin;
    private AoeTemplateModel? _rotatingAoe;
    private DmPinModel? _draggingPin;
    private Vector _dragElementOffset;
    private Point _elementDragStartPt;
    private double _aoeRotateStartDeg;
    private bool _isNewPlacementDrag;

    private AoeTemplateModel? _hoveredAoe;
    private DmPinModel? _hoveredPin;
    private RuntimePortalModel? _hoveredPortal;

    // 3x3 Grid Alignment Box state
    private Rect _align3x3Rect;
    private bool _align3x3Initialized;
    private int _align3x3DragMode; // 0=none, 1=move, 2=resizeBR, 3=resizeTL
    private Point _align3x3DragStartMap;
    private Rect _align3x3StartRect;

    private Point? _hoverMapPoint;
    private readonly DispatcherTimer _animationTimer;
    private readonly DispatcherTimer _interactiveRepaintTimer;
    private long _lastInteractiveRepaintTicks;
    private DateTime _lastPolygonVertexAddedUtc = DateTime.MinValue;

    // Low-end CPU/GPU caches (per viewport instance, zero cross-frame churn)
    private readonly GridGeometryCache _gridCache = new();
    private Guid _cachedWallSceneId;
    private string? _cachedWallFloorId;
    private int _cachedWallCount = -1;
    private StreamGeometry? _cachedStdWallGeom;
    private StreamGeometry? _cachedCaveWallGeom;
    private readonly Dictionary<(string Text, int SizeTenths, uint Argb), FormattedText> _glyphTextCache = new();
    private double _glyphCachePpd = -1.0;

    // Multi-touch pinch-zoom, 2-finger pan & long-press context menu support
    private readonly TouchGestureProcessor _touchProcessor = new();
    private readonly DispatcherTimer _longPressTimer;

    // Cached hit regions for clickable Room Badges, .dcvtt Portals, and World SubMap Pins (rebuilt on DM render)
    private readonly List<(Rect MapHitRect, FogRoomRegion Room)> _roomBadgeHits = new();
    private readonly List<(Rect MapHitRect, RuntimePortalModel Portal)> _portalHits = new();
    private readonly List<(Rect MapHitRect, DcvttSubMapPin Pin)> _subMapPinHits = new();
    private MainViewModel? _subscribedVm;

    public MapViewportControl()
    {
        ClipToBounds = true;
        Focusable = true;
        UseLayoutRounding = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);

        // Prevent Windows built-in stylus Press-and-Hold & Flicks from conflicting with
        // our custom 500ms long-press context menu and 2-finger pinch/pan gestures!
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);

        _longPressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _longPressTimer.Tick += OnLongPressTimerTick;

        _animationTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(110) };
        _animationTimer.Tick += OnAnimationTimerTick;

        _interactiveRepaintTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(32) };
        _interactiveRepaintTimer.Tick += OnInteractiveRepaintTimerTick;

        SizeChanged += OnViewportSizeChanged;
        Loaded += (_, _) =>
        {
            if (ViewModel is { } vm)
            {
                SubscribeToViewModel(vm);
            }
            PushSizeToViewModel();
        };
        Unloaded += (_, _) =>
        {
            UnsubscribeFromViewModel();
            SetAnimationLoop(false);
            _interactiveRepaintTimer.Stop();
            _longPressTimer.Stop();
            _touchProcessor.Reset();
            _glyphTextCache.Clear();
            _cachedStdWallGeom = null;
            _cachedCaveWallGeom = null;
            _cachedWallSceneId = Guid.Empty;
            _cachedWallFloorId = null;
            _cachedWallCount = -1;
        };
    }

    public void DetachViewModel()
    {
        UnsubscribeFromViewModel();
        SetAnimationLoop(false);
        _interactiveRepaintTimer.Stop();
        _longPressTimer.Stop();
        _touchProcessor.Reset();
        _glyphTextCache.Clear();
        _cachedStdWallGeom = null;
        _cachedCaveWallGeom = null;
        _cachedWallSceneId = Guid.Empty;
        _cachedWallFloorId = null;
        _cachedWallCount = -1;
        ClearValue(ViewModelProperty);
    }

    private void SubscribeToViewModel(MainViewModel vm)
    {
        if (ReferenceEquals(_subscribedVm, vm)) return;
        UnsubscribeFromViewModel();

        _subscribedVm = vm;
        vm.ViewportRepaintRequested += OnRepaintRequested;
        vm.RequestFitDmCamera += OnRequestFitDmCamera;
        vm.RequestFinishPolygonDraft += OnRequestFinishPolygonDraft;
        vm.RequestUndoPolygonDraftPoint += OnRequestUndoPolygonDraftPoint;
        vm.RequestCancelPolygonDraft += OnRequestCancelPolygonDraft;
    }

    private void UnsubscribeFromViewModel()
    {
        if (_subscribedVm is not { } oldVm) return;

        oldVm.ViewportRepaintRequested -= OnRepaintRequested;
        oldVm.RequestFitDmCamera -= OnRequestFitDmCamera;
        oldVm.RequestFinishPolygonDraft -= OnRequestFinishPolygonDraft;
        oldVm.RequestUndoPolygonDraftPoint -= OnRequestUndoPolygonDraftPoint;
        oldVm.RequestCancelPolygonDraft -= OnRequestCancelPolygonDraft;
        _subscribedVm = null;
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctrl = (MapViewportControl)d;
        ctrl.UnsubscribeFromViewModel();
        if (e.NewValue is MainViewModel newVm)
        {
            ctrl.SubscribeToViewModel(newVm);
            ctrl.PushSizeToViewModel();
        }
    }

    private void OnRequestFinishPolygonDraft(object? sender, EventArgs e)
    {
        if (!IsDmView || ViewModel?.StagedScene is null || _polygonDraftPoints.Count < 3) return;
        CommitPolygonDraft(ViewModel.StagedScene);
    }

    private void OnRequestUndoPolygonDraftPoint(object? sender, EventArgs e)
    {
        if (!IsDmView || _polygonDraftPoints.Count == 0) return;
        _polygonDraftPoints.RemoveAt(_polygonDraftPoints.Count - 1);
        ViewModel?.UpdatePolygonDraftCount(_polygonDraftPoints.Count);
        InvalidateVisual();
    }

    private void OnRequestCancelPolygonDraft(object? sender, EventArgs e)
    {
        if (!IsDmView || _polygonDraftPoints.Count == 0) return;
        _polygonDraftPoints.Clear();
        ViewModel?.UpdatePolygonDraftCount(0);
        InvalidateVisual();
    }

    private void OnRepaintRequested(object? sender, ViewportRepaintTarget target)
    {
        ViewportRepaintTarget myMask = IsDmView ? ViewportRepaintTarget.Dm : ViewportRepaintTarget.Tv;
        if ((target & myMask) == 0)
            return;

        UpdateAnimationLoopState();
        if (ViewModel?.ActiveTool != DmToolMode.GridAlign3x3)
        {
            _align3x3Initialized = false;
        }
        if (IsDmView && _polygonDraftPoints.Count > 0 && ViewModel?.ActiveTool is not (DmToolMode.FogPolygon or DmToolMode.RoomPrep))
        {
            _polygonDraftPoints.Clear();
            ViewModel?.UpdatePolygonDraftCount(0);
        }
        InvalidateVisual();
    }

    private void ScheduleInteractiveRepaint()
    {
        int minMs = ViewModel?.ActivePerformanceBudget.InteractiveRepaintIntervalMs ?? 32;
        long now = Environment.TickCount64;
        long elapsed = now - _lastInteractiveRepaintTicks;
        if (elapsed >= minMs)
        {
            _lastInteractiveRepaintTicks = now;
            _interactiveRepaintTimer.Stop();
            InvalidateVisual();
            return;
        }

        if (!_interactiveRepaintTimer.IsEnabled)
        {
            _interactiveRepaintTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(8, minMs - elapsed));
            _interactiveRepaintTimer.Start();
        }
    }

    private void OnInteractiveRepaintTimerTick(object? sender, EventArgs e)
    {
        _interactiveRepaintTimer.Stop();
        _lastInteractiveRepaintTicks = Environment.TickCount64;
        InvalidateVisual();
    }

    private bool HasActivePingsNow(DateTime nowUtc)
    {
        if (ViewModel is null || ViewModel.ActivePings.Count == 0) return false;
        foreach (var p in ViewModel.ActivePings)
        {
            if ((nowUtc - p.StartedUtc).TotalSeconds <= p.DurationSeconds)
                return true;
        }
        return false;
    }

    private bool HasActiveFlickerNow()
    {
        if (ViewModel is null) return false;
        if (!ViewModel.ActivePerformanceBudget.EnableFlickerAnimation) return false;
        var scene = IsDmView ? ViewModel.StagedScene : ViewModel.LiveTvScene;
        if (scene is null || !scene.IsDcvttScene || !scene.IsDynamicLightingEnabled) return false;
        if (!IsDmView && ViewModel.IsTvBlackedOut) return false;
        return scene.GetActiveFloorForView(IsDmView)?.HasFlickerLights ?? false;
    }

    private void UpdateAnimationLoopState()
    {
        DateTime now = DateTime.UtcNow;
        bool hasPings = HasActivePingsNow(now);
        bool hasFlicker = HasActiveFlickerNow();

        if (!hasPings && !hasFlicker)
        {
            _animationTimer.Stop();
            return;
        }

        var budget = ViewModel!.ActivePerformanceBudget;
        int desiredMs = hasPings ? budget.PingIntervalMs : budget.FlickerIntervalMs;
        if ((int)_animationTimer.Interval.TotalMilliseconds != desiredMs)
        {
            _animationTimer.Interval = TimeSpan.FromMilliseconds(desiredMs);
        }

        if (!_animationTimer.IsEnabled)
        {
            _animationTimer.Start();
        }
    }

    private void OnRequestFitDmCamera(object? sender, EventArgs e)
    {
        if (!IsDmView || ViewModel?.StagedScene is null) return;
        FitDmToCurrentScene();
    }

    public void FitDmToCurrentScene()
    {
        var vm = ViewModel;
        var scene = vm?.StagedScene;
        if (vm is null || scene is null || RenderSize.Width < 5 || RenderSize.Height < 5) return;
        vm.DmCamera = ViewportMath.FitMapToViewport(scene.PixelWidth, scene.PixelHeight, RenderSize, 0.0, 0.94);
    }

    public void ZoomByStep(double factor)
    {
        var vm = ViewModel;
        if (vm is null || RenderSize.Width < 5 || RenderSize.Height < 5) return;
        Point center = new(RenderSize.Width * 0.5, RenderSize.Height * 0.5);
        vm.DmCamera = ViewportMath.ZoomAroundScreenPoint(vm.DmCamera, RenderSize, center, factor);
    }

    public void SetZoomOneToOne()
    {
        var vm = ViewModel;
        if (vm is null) return;
        vm.DmCamera = vm.DmCamera with { Zoom = 1.0 };
    }

    public void CenterTvAtCursorOrViewCenter()
    {
        var vm = ViewModel;
        if (vm is null || vm.StagedScene is null) return;
        Point target = _hoverMapPoint ?? new Point(vm.DmCamera.CenterMapX, vm.DmCamera.CenterMapY);
        vm.CenterTvAtMapPoint(target);
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        PushSizeToViewModel();
        InvalidateVisual();
    }

    private void PushSizeToViewModel()
    {
        if (ViewModel is null || RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        if (IsDmView) ViewModel.DmViewportSize = RenderSize;
        else ViewModel.TvViewportSize = RenderSize;
    }

    private void SetAnimationLoop(bool enable)
    {
        if (!enable)
        {
            _animationTimer.Stop();
            return;
        }
        UpdateAnimationLoopState();
    }

    private void OnAnimationTimerTick(object? sender, EventArgs e)
    {
        DateTime now = DateTime.UtcNow;
        bool hasPings = HasActivePingsNow(now);
        bool hasFlicker = HasActiveFlickerNow();

        if (!hasPings && !hasFlicker)
        {
            _animationTimer.Stop();
            return;
        }

        var budget = ViewModel!.ActivePerformanceBudget;
        int desiredMs = hasPings ? budget.PingIntervalMs : budget.FlickerIntervalMs;
        if ((int)_animationTimer.Interval.TotalMilliseconds != desiredMs)
        {
            _animationTimer.Interval = TimeSpan.FromMilliseconds(desiredMs);
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (IsDmView) _tvBadgeMapHitRect = null;

        var vm = ViewModel;
        dc.DrawRectangle(IsDmView ? DmBackgroundBrush : TvBackgroundBrush, null, new Rect(0, 0, RenderSize.Width, RenderSize.Height));

        if (vm is null) return;

        SceneViewModel? scene = IsDmView ? vm.StagedScene : vm.LiveTvScene;
        if (scene is null)
        {
            if (IsDmView)
            {
                DrawEmptyStateOverlay(dc);
            }
            return;
        }

        if (!IsDmView && vm.IsTvBlackedOut)
        {
            return;
        }

        CameraState cam = IsDmView ? vm.DmCamera : vm.TvCamera;
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double invZoom = 1.0 / Math.Max(0.03, cam.Zoom);

        Rect fullMapRect = new(0, 0, scene.PixelWidth, scene.PixelHeight);
        Rect visibleMapRect = ViewportMath.GetVisibleMapBounds(cam, RenderSize);
        Matrix mapToScreen = ViewportMath.BuildMapToScreenMatrix(cam, RenderSize);

        dc.PushTransform(new MatrixTransform(mapToScreen));

        // 1. Base Map Layer (Single-floor OR Multi-floor .dcvtt Alpha-Safe Compositor + Frustum-Culled 2K Tiles / Video)
        DrawBaseMapLayer(dc, scene, fullMapRect, visibleMapRect, cam.Zoom * pixelsPerDip, IsDmView);

        // 2. Tactical Grid Layer (Square / Hex Flat / Hex Pointy / Lat-Lon — Cached per Viewport!)
        GridRenderer.DrawGrid(dc, scene.Grid, fullMapRect, visibleMapRect, cam.Zoom, _gridCache);

        // 3. Tactical Elements Under Fog (Physical-Mini Condition/Aura Rings, Tokens, AoE Templates)
        if (vm.ShowAoeLayer)
        {
            TacticalOverlayRenderer.DrawAoeTemplates(
                dc,
                scene.AoeTemplates,
                scene.Grid,
                IsDmView,
                vm.SelectedAoeTemplate,
                cam.Zoom,
                pixelsPerDip,
                _hoveredAoe,
                vm.ShowAoeLabelsAlways);
        }

        if (vm.ShowTokensLayer)
        {
            TacticalOverlayRenderer.DrawTokensAndRings(
                dc,
                scene.Tokens,
                scene.Grid,
                IsDmView,
                vm.SelectedToken,
                cam.Zoom,
                pixelsPerDip);
        }

        // 3.5 Per-Floor 2D Raycast Lighting & Shadows / Dynamic LoS (.dcvtt scenes when Light or LoS Fog is ON)
        var budget = vm.ActivePerformanceBudget;
        var activeDcvttFloor = scene.IsDcvttScene ? scene.GetActiveFloorForView(IsDmView) : null;
        if (activeDcvttFloor is not null && (scene.IsDynamicLightingEnabled || scene.UseDynamicLosFog))
        {
            activeDcvttFloor.LightingEngine ??= new DynamicLightingEngine(scene.PixelWidth, scene.PixelHeight, budget.LightmapMaxDimension);
            var lightingParams = scene.GetEffectiveLightingParams();
            IEnumerable<Point>? visionPts = null;
            double visionRad = 0.0;
            if (scene.UseDynamicLosFog && scene.Tokens.Count > 0)
            {
                visionPts = scene.Tokens.Where(t => t.VisibleToPlayers).Select(t => new Point(t.MapX, t.MapY));
                visionRad = Math.Max(40.0, scene.Grid.PixelsPerCell * 6.0);
            }

            activeDcvttFloor.LightingEngine.EnsureUpdated(
                activeDcvttFloor.Id,
                activeDcvttFloor.PortalStateVersion,
                activeDcvttFloor.Walls,
                activeDcvttFloor.Portals,
                activeDcvttFloor.Lights,
                lightingParams,
                scene.UseDynamicLosFog,
                visionPts,
                visionRad,
                DateTime.UtcNow,
                renderLightmap: scene.IsDynamicLightingEnabled,
                includeExteriorInLos: scene.GetEffectiveLosIncludeExterior(IsDmView),
                enableFlickerAnimation: budget.EnableFlickerAnimation,
                flickerIntervalMs: budget.FlickerIntervalMs);

            if (scene.IsDynamicLightingEnabled)
            {
                dc.DrawImage(activeDcvttFloor.LightingEngine.LightmapBitmap, fullMapRect);

                if (activeDcvttFloor.HasFlickerLights && budget.EnableFlickerAnimation)
                {
                    UpdateAnimationLoopState();
                }
            }
        }

        // 4. Zero-Copy Fog of War Layer (Per-Floor Isolated; Player TV ALWAYS renders solid black fog!)
        var fogEngine = scene.GetFogEngineForView(IsDmView);
        ImageSource? activeFogBitmap = (activeDcvttFloor?.LightingEngine is { } losEng && scene.UseDynamicLosFog)
            ? losEng.DynamicLosFogBitmap
            : fogEngine?.FogBitmap;

        if (activeFogBitmap is not null)
        {
            if (IsDmView)
            {
                if (vm.ShowFogOnDm)
                {
                    dc.PushOpacity(vm.DmFogOpacity);
                    dc.DrawImage(activeFogBitmap, fullMapRect);
                    dc.Pop();

                    bool isActivelyDragging = _isLeftCanvasPanning || _isMiddlePanning || _isCtrlMiddlePanningTv ||
                                              _isPaintingFogBrush || _isDraggingFogBox || _isDraggingTvFrame;

                    // Skip expensive full-viewport offscreen GPU OpacityMask in Eco mode or during active pan/brush!
                    if (budget.UseDmFogHatchOpacityMask && !isActivelyDragging)
                    {
                        // CRITICAL: NEVER call fogMaskBrush.Freeze() — freezing an ImageBrush recursively freezes
                        // its mutable WriteableBitmap ImageSource, crashing subsequent WriteableBitmap.Lock() calls!
                        var fogMaskBrush = new ImageBrush(activeFogBitmap) { Stretch = Stretch.Fill };
                        double tileWorld = 22.0 * invZoom;
                        var hatchBrush = new DrawingBrush(DmFogHatchGroup)
                        {
                            TileMode = TileMode.Tile,
                            ViewportUnits = BrushMappingMode.Absolute,
                            Viewport = new Rect(0, 0, tileWorld, tileWorld)
                        };
                        hatchBrush.Freeze();

                        dc.PushOpacityMask(fogMaskBrush);
                        dc.DrawRectangle(hatchBrush, null, fullMapRect);
                        dc.Pop();
                    }
                }
            }
            else
            {
                dc.DrawImage(activeFogBitmap, fullMapRect);
            }
        }

        // 5. Shared Overlays Above Fog (Pencil Drawings, Distance Ruler, Sonar Pings, Player-Revealed Pins & Public World Labels)
        bool sameSceneAsStaged = ReferenceEquals(scene, vm.StagedScene);
        if (vm.ShowPencilLayer)
        {
            TacticalOverlayRenderer.DrawPencilStrokes(
                dc,
                scene.PencilStrokes,
                IsDmView ? _activePencilStroke : (sameSceneAsStaged ? _activePencilStroke : null),
                cam.Zoom);
        }

        if (vm.IsRulerActive && (IsDmView || (vm.ShowRulerOnTv && sameSceneAsStaged)))
        {
            TacticalOverlayRenderer.DrawRuler(
                dc,
                vm.RulerStartMapPt,
                vm.RulerEndMapPt,
                scene.Grid,
                cam.Zoom,
                pixelsPerDip,
                scene.DcvttManifest?.World);
        }

        if (sameSceneAsStaged && vm.ActivePings.Count > 0)
        {
            TacticalOverlayRenderer.DrawPings(dc, vm.ActivePings, DateTime.UtcNow, cam.Zoom);
        }

        // Strictly Player-Safe Revealed Markers (on TV, NEVER draws unrevealed DM pins or dmOnly world labels!)
        if (!IsDmView && scene.IsDcvttScene)
        {
            DrawPlayerSafeDcvttOverlays(dc, scene, invZoom, pixelsPerDip);
        }

        // 6. DM-Only Overlays (NEVER rendered on the Player TV!)
        if (IsDmView)
        {
            DrawDmExclusiveOverlays(dc, vm, scene, fullMapRect, cam.Zoom, invZoom, pixelsPerDip);
        }

        dc.Pop(); // Pop mapToScreen matrix
    }

    private static void DrawBaseMapLayer(
        DrawingContext dc,
        SceneViewModel scene,
        Rect fullMapRect,
        Rect visibleMapRect,
        double physicalPixelsPerMapPixel,
        bool isDmView)
    {
        if (scene.IsDcvttScene)
        {
            var stack = scene.GetCompositeStackForView(isDmView);
            foreach (var layer in stack)
            {
                DrawSingleLoadedAsset(dc, layer.Asset, fullMapRect, visibleMapRect, physicalPixelsPerMapPixel, layer.IsTransparent);
            }
            return;
        }

        if (scene.MediaType == SceneMediaType.VideoMap && scene.VideoInstance is not null)
        {
            if (scene.VideoInstance.VideoBrush is not null)
            {
                dc.DrawRectangle(scene.VideoInstance.VideoBrush, null, fullMapRect);
            }
            else if (scene.VideoInstance.VideoBitmap is not null)
            {
                dc.DrawImage(scene.VideoInstance.VideoBitmap, fullMapRect);
            }
            return;
        }

        var asset = scene.LoadedAsset;
        if (asset is null) return;

        DrawSingleLoadedAsset(dc, asset, fullMapRect, visibleMapRect, physicalPixelsPerMapPixel, isTransparentPlate: false);
    }

    private static void DrawSingleLoadedAsset(
        DrawingContext dc,
        LoadedMapAsset asset,
        Rect fullMapRect,
        Rect visibleMapRect,
        double physicalPixelsPerMapPixel,
        bool isTransparentPlate)
    {
        double overviewRatio = (double)asset.OverviewBitmap.PixelWidth / Math.Max(1, asset.PixelWidth);
        bool useHighResTiles = asset.UsesTiledHighRes && physicalPixelsPerMapPixel > overviewRatio * 0.85;

        if (!isTransparentPlate)
        {
            // Opaque base plate: always draw Overview first for zero pop-in, then tile on top
            dc.DrawImage(asset.OverviewBitmap, fullMapRect);
            if (useHighResTiles)
            {
                dc.PushClip(new RectangleGeometry(fullMapRect));
                foreach (var tile in asset.HighResTiles)
                {
                    if (tile.DestMapRect.IntersectsWith(visibleMapRect))
                    {
                        dc.DrawImage(tile.Bitmap, tile.DestMapRect);
                    }
                }
                dc.Pop();
            }
            return;
        }

        // Semi-transparent upper/roof plate: NEVER stack high-res tiles over Overview OR overlap tile strips!
        if (!useHighResTiles)
        {
            dc.DrawImage(asset.OverviewBitmap, fullMapRect);
        }
        else
        {
            dc.PushClip(new RectangleGeometry(fullMapRect));
            foreach (var tile in asset.HighResTiles)
            {
                if (tile.ClipMapRect.IntersectsWith(visibleMapRect))
                {
                    dc.PushClip(new RectangleGeometry(tile.ClipMapRect));
                    dc.DrawImage(tile.Bitmap, tile.DestMapRect);
                    dc.Pop();
                }
            }
            dc.Pop();
        }
    }

    private static void DrawPlayerSafeDcvttOverlays(
        DrawingContext dc,
        SceneViewModel scene,
        double invZoom,
        double pixelsPerDip)
    {
        // Only draws explicitly revealed DM pins (`RevealedToPlayers == true`) with safe title/badge ONLY!
        foreach (var pin in scene.GetPinsForView(isDmView: false))
        {
            Color pc = GridRenderer.ParseColorOrDefault(pin.ColorHex, Color.FromRgb(46, 213, 115));
            Point pt = new(pin.MapX, pin.MapY);
            string label = string.IsNullOrWhiteSpace(pin.Title)
                ? pin.Code
                : $"{pin.Code} {pin.Title}";
            TacticalOverlayRenderer.DrawScreenScaledPill(dc, pt, label, pc, invZoom, pixelsPerDip);
        }

        // In World mode, draw only non-dmOnly subMapPins belonging to the active TV floor
        if (scene.IsWorldMode && scene.DcvttManifest?.Canvas is { } canvas)
        {
            double scaleX = scene.PixelWidth / Math.Max(0.0001, canvas.WidthCells);
            double scaleY = scene.PixelHeight / Math.Max(0.0001, canvas.HeightCells);
            var whitePen = new Pen(Brushes.White, 1.5 * invZoom);
            whitePen.Freeze();
            foreach (var sp in scene.GetWorldSubMapPinsForView(isDmView: false))
            {
                Color sc = GridRenderer.ParseColorOrDefault(sp.ColorHex, Color.FromRgb(0, 229, 255));
                var fill = new SolidColorBrush(Color.FromArgb(190, sc.R, sc.G, sc.B));
                fill.Freeze();
                Point pt = new(sp.X * scaleX, sp.Y * scaleY);
                dc.DrawEllipse(fill, whitePen, pt, 6.0 * invZoom, 6.0 * invZoom);
            }
        }
    }

    private void DrawDmExclusiveOverlays(
        DrawingContext dc,
        MainViewModel vm,
        SceneViewModel scene,
        Rect fullMapRect,
        double zoom,
        double invZoom,
        double pixelsPerDip)
    {
        // Map border outline
        var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(110, 120, 140, 180)), 1.5 * invZoom);
        borderPen.Freeze();
        dc.DrawRectangle(null, borderPen, fullMapRect);

        // 1. Optional UVTT Wall & Door Guides (legacy .dd2vtt/.uvtt)
        if (vm.ShowUvttWallGuides && (scene.Model.UvttWalls.Count > 0 || scene.Model.UvttPortals.Count > 0))
        {
            var wallPen = new Pen(new SolidColorBrush(Color.FromArgb(145, 0, 229, 255)), 2.0 * invZoom);
            wallPen.Freeze();

            var wallGeom = new StreamGeometry();
            using (var ctx = wallGeom.Open())
            {
                foreach (var poly in scene.Model.UvttWalls)
                {
                    if (poly.Count < 2) continue;
                    ctx.BeginFigure(new Point(poly[0].X, poly[0].Y), false, false);
                    for (int i = 1; i < poly.Count; i++)
                        ctx.LineTo(new Point(poly[i].X, poly[i].Y), true, true);
                }
            }
            wallGeom.Freeze();
            dc.DrawGeometry(null, wallPen, wallGeom);

            var doorPen = new Pen(new SolidColorBrush(Color.FromArgb(215, 255, 190, 11)), 3.8 * invZoom);
            doorPen.Freeze();
            foreach (var portal in scene.Model.UvttPortals)
            {
                if (portal.Count >= 2)
                {
                    dc.DrawLine(doorPen, new Point(portal[0].X, portal[0].Y), new Point(portal[1].X, portal[1].Y));
                }
            }
        }

        // 2. Per-Floor .dcvtt VTT Walls, Interactive Clickable Portals & Light Icons (Strictly Active Floor!)
        _portalHits.Clear();
        if (scene.IsDcvttScene && scene.GetActiveFloorForView(isDmView: true) is { } dmFloor)
        {
            if (vm.ShowUvttWallGuides && dmFloor.Walls.Count > 0)
            {
                if (_cachedWallSceneId != scene.Id || _cachedWallFloorId != dmFloor.Id || _cachedWallCount != dmFloor.Walls.Count)
                {
                    var wallGeom = new StreamGeometry();
                    var caveGeom = new StreamGeometry();
                    bool hasStdWall = false, hasCaveWall = false;

                    using (var wCtx = wallGeom.Open())
                    using (var cCtx = caveGeom.Open())
                    {
                        foreach (var w in dmFloor.Walls)
                        {
                            var ctx = string.Equals(w.Source, "cave", StringComparison.OrdinalIgnoreCase) ? cCtx : wCtx;
                            if (ReferenceEquals(ctx, cCtx)) hasCaveWall = true; else hasStdWall = true;
                            ctx.BeginFigure(new Point(w.A.X, w.A.Y), false, false);
                            ctx.LineTo(new Point(w.B.X, w.B.Y), true, true);
                        }
                    }
                    wallGeom.Freeze();
                    caveGeom.Freeze();

                    _cachedWallSceneId = scene.Id;
                    _cachedWallFloorId = dmFloor.Id;
                    _cachedWallCount = dmFloor.Walls.Count;
                    _cachedStdWallGeom = hasStdWall ? wallGeom : null;
                    _cachedCaveWallGeom = hasCaveWall ? caveGeom : null;
                }

                if (_cachedStdWallGeom is not null)
                {
                    var wallPen = new Pen(new SolidColorBrush(Color.FromArgb(170, 0, 229, 255)), 2.2 * invZoom);
                    wallPen.Freeze();
                    dc.DrawGeometry(null, wallPen, _cachedStdWallGeom);
                }
                if (_cachedCaveWallGeom is not null)
                {
                    var cavePen = new Pen(new SolidColorBrush(Color.FromArgb(170, 45, 212, 191)), 2.2 * invZoom)
                    {
                        DashStyle = DashStyles.Dash
                    };
                    cavePen.Freeze();
                    dc.DrawGeometry(null, cavePen, _cachedCaveWallGeom);
                }
            }

            // Light Source Markers (subtle amber bulbs on DM view when walls/VTT guides are visible)
            if (vm.ShowUvttWallGuides && dmFloor.Lights.Count > 0)
            {
                var bulbStroke = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 220, 120)), 1.5 * invZoom);
                bulbStroke.Freeze();
                foreach (var lt in dmFloor.Lights)
                {
                    Color lc = GridRenderer.ParseColorOrDefault(lt.ColorHex, Color.FromRgb(255, 184, 84));
                    var fill = new SolidColorBrush(Color.FromArgb(165, lc.R, lc.G, lc.B));
                    fill.Freeze();
                    dc.DrawEllipse(fill, bulbStroke, new Point(lt.Position.X, lt.Position.Y), 5.5 * invZoom, 5.5 * invZoom);
                }
            }

            // Interactive Click-to-Toggle Portals (Door / Gate / Hatch / Window)
            foreach (var portal in dmFloor.Portals)
            {
                Point pA = new(portal.BoundA.X, portal.BoundA.Y);
                Point pB = new(portal.BoundB.X, portal.BoundB.Y);
                Point mid = new(portal.Position.X, portal.Position.Y);
                bool isHover = ReferenceEquals(portal, _hoveredPortal);

                Color pColor = portal.Locked
                    ? Color.FromRgb(255, 71, 87) // Crimson when locked
                    : (portal.Closed
                        ? (portal.Kind == "window" ? Color.FromRgb(56, 189, 248) : Color.FromRgb(245, 158, 11)) // Amber closed door / Sky window
                        : Color.FromRgb(46, 213, 115)); // Emerald open

                var barPen = new Pen(new SolidColorBrush(pColor), (isHover ? 5.2 : 3.6) * invZoom);
                if (!portal.Closed || portal.Kind == "window")
                    barPen.DashStyle = DashStyles.Dash;
                barPen.Freeze();

                dc.DrawLine(barPen, pA, pB);

                double handleR = (isHover ? 10.5 : 8.5) * invZoom;
                var ringPen = new Pen(new SolidColorBrush(pColor), (isHover ? 2.6 : 1.9) * invZoom);
                ringPen.Freeze();

                dc.DrawEllipse(PortalBgBrush, ringPen, mid, handleR, handleR);

                string iconChar = portal.Locked ? "🔒" : (portal.Closed ? "▬" : "○");
                var ft = GetCachedGlyphText(iconChar, (isHover ? 10.0 : 8.5) * invZoom, pColor, pixelsPerDip);
                dc.DrawText(ft, new Point(mid.X - ft.Width * 0.5, mid.Y - ft.Height * 0.5));

                if (isHover)
                {
                    string doorHint = portal.Locked
                        ? "🔒 Locked (Right-Click)"
                        : (portal.Closed ? "Click to Open Door" : "Click to Close Door");
                    TacticalOverlayRenderer.DrawScreenScaledPill(
                        dc,
                        new Point(mid.X, mid.Y - 18.0 * invZoom),
                        doorHint,
                        pColor,
                        invZoom,
                        pixelsPerDip);
                }

                double hitPad = Math.Max(14.0 * invZoom, portal.WidthPx * 0.45);
                _portalHits.Add((new Rect(mid.X - hitPad, mid.Y - hitPad, hitPad * 2, hitPad * 2), portal));
            }
        }

        // Pre-drawn Clickable Fog Rooms & 1-Click Badges
        _roomBadgeHits.Clear();
        if (vm.ShowDmRoomBadges && scene.Rooms.Count > 0)
        {
            foreach (var room in scene.Rooms)
            {
                if (room.Points.Count < 3) continue;

                Color rc = room.IsRevealed ? Color.FromRgb(46, 213, 115) : Color.FromRgb(255, 165, 2);
                var polyPen = new Pen(new SolidColorBrush(Color.FromArgb(165, rc.R, rc.G, rc.B)), 1.8 * invZoom)
                {
                    DashStyle = DashStyles.Dash
                };
                polyPen.Freeze();

                var rGeom = new StreamGeometry();
                using (var ctx = rGeom.Open())
                {
                    ctx.BeginFigure(new Point(room.Points[0].X, room.Points[0].Y), false, true);
                    for (int i = 1; i < room.Points.Count; i++)
                        ctx.LineTo(new Point(room.Points[i].X, room.Points[i].Y), true, true);
                }
                rGeom.Freeze();
                dc.DrawGeometry(null, polyPen, rGeom);

                Point2D c = room.Centroid;
                Point center = new(c.X, c.Y);
                string badgeText = (room.IsRevealed ? "OPEN • " : "LOCKED • ") + room.Name;

                var ft = new FormattedText(
                    badgeText,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    BadgeTypeface,
                    11.5 * invZoom,
                    Brushes.White,
                    pixelsPerDip);

                double px = 8.5 * invZoom, py = 4.0 * invZoom;
                Rect hitRect = new(center.X - ft.Width * 0.5 - px, center.Y - ft.Height * 0.5 - py, ft.Width + px * 2, ft.Height + py * 2);
                _roomBadgeHits.Add((hitRect, room));

                var pillBorder = new Pen(new SolidColorBrush(rc), 2.0 * invZoom);
                pillBorder.Freeze();

                dc.DrawRoundedRectangle(PillBgBrush, pillBorder, hitRect, 5.5 * invZoom, 5.5 * invZoom);
                dc.DrawText(ft, new Point(center.X - ft.Width * 0.5, center.Y - ft.Height * 0.5));
            }
        }

        // DM-Only Secret Note & Encounter Pins (Filtered Strictly to Active Floor on .dcvtt!)
        if (vm.ShowDmPinsLayer)
        {
            foreach (var pin in scene.GetPinsForView(isDmView: true))
            {
                Point pt = new(pin.MapX, pin.MapY);
                bool sel = ReferenceEquals(pin, vm.SelectedDmPin);
                bool hover = ReferenceEquals(pin, _hoveredPin);
                Color pc = GridRenderer.ParseColorOrDefault(pin.ColorHex, Color.FromRgb(255, 209, 102));

                var fill = new SolidColorBrush(pc);
                fill.Freeze();
                var ringPen = new Pen(sel ? Brushes.White : (pin.RevealedToPlayers ? Brushes.LimeGreen : Brushes.Black), (sel || hover ? 3.2 : 2.0) * invZoom);
                ringPen.Freeze();

                double r = (sel || hover ? 14.5 : 13.0) * invZoom;
                dc.DrawEllipse(fill, ringPen, pt, r, r);

                var ft = GetCachedGlyphText(pin.Code, 10.5 * invZoom, Colors.Black, pixelsPerDip);
                dc.DrawText(ft, new Point(pt.X - ft.Width * 0.5, pt.Y - ft.Height * 0.5));

                if (hover || sel)
                {
                    string pillText = $"{pin.Code} [{pin.Badge}] {pin.Title}{(pin.RevealedToPlayers ? " · TV" : "")}";
                    TacticalOverlayRenderer.DrawScreenScaledPill(
                        dc,
                        new Point(pt.X, pt.Y - 22.0 * invZoom),
                        pillText,
                        pc,
                        invZoom,
                        pixelsPerDip);
                }
            }
        }

        // World Atlas Clickable Sub-Map Pins (DM View)
        _subMapPinHits.Clear();
        if (scene.IsWorldMode && scene.DcvttManifest?.Canvas is { } wCanvas)
        {
            double scaleX = scene.PixelWidth / Math.Max(0.0001, wCanvas.WidthCells);
            double scaleY = scene.PixelHeight / Math.Max(0.0001, wCanvas.HeightCells);
            foreach (var sp in scene.GetWorldSubMapPinsForView(isDmView: true))
            {
                Point pt = new(sp.X * scaleX, sp.Y * scaleY);
                Color sc = GridRenderer.ParseColorOrDefault(sp.ColorHex, Color.FromRgb(0, 229, 255));
                Rect hitRect = TacticalOverlayRenderer.DrawScreenScaledPill(dc, pt, $"📍 {sp.Label}", sc, invZoom, pixelsPerDip);
                hitRect.Inflate(4.0 * invZoom, 4.0 * invZoom);
                _subMapPinHits.Add((hitRect, sp));
            }
        }

        // Interactive 3x3 Grid Alignment Box
        if (vm.ActiveTool == DmToolMode.GridAlign3x3)
        {
            Ensure3x3BoxInitialized(scene);
            Draw3x3AlignmentOverlay(dc, invZoom, pixelsPerDip);
        }

        // Active Fog Box / Polygon / Brush Previews
        if (_isDraggingFogBox)
        {
            Rect box = new(_fogBoxStartMapPt, _fogBoxCurrentMapPt);
            Color bc = vm.FogOperation == FogPaintOperation.Reveal ? Color.FromRgb(46, 213, 115) : Color.FromRgb(255, 107, 53);
            var fill = new SolidColorBrush(Color.FromArgb(45, bc.R, bc.G, bc.B));
            fill.Freeze();
            var pen = new Pen(new SolidColorBrush(bc), 2.2 * invZoom) { DashStyle = DashStyles.Dash };
            pen.Freeze();
            dc.DrawRectangle(fill, pen, box);
        }

        if (_polygonDraftPoints.Count > 0)
        {
            Color pc = vm.ActiveTool == DmToolMode.RoomPrep
                ? Color.FromRgb(0, 229, 255)
                : (vm.FogOperation == FogPaintOperation.Reveal ? Color.FromRgb(46, 213, 115) : Color.FromRgb(255, 107, 53));

            var pen = new Pen(new SolidColorBrush(pc), 2.4 * invZoom);
            pen.Freeze();

            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(new Point(_polygonDraftPoints[0].X, _polygonDraftPoints[0].Y), true, true);
                for (int i = 1; i < _polygonDraftPoints.Count; i++)
                    ctx.LineTo(new Point(_polygonDraftPoints[i].X, _polygonDraftPoints[i].Y), true, true);
                if (_hoverMapPoint is Point hp)
                    ctx.LineTo(hp, true, true);
            }
            geom.Freeze();
            var fill = new SolidColorBrush(Color.FromArgb(38, pc.R, pc.G, pc.B));
            fill.Freeze();
            dc.DrawGeometry(fill, pen, geom);

            foreach (var v in _polygonDraftPoints)
            {
                dc.DrawEllipse(Brushes.White, pen, new Point(v.X, v.Y), 4.5 * invZoom, 4.5 * invZoom);
            }
        }

        if (vm.ActiveTool == DmToolMode.FogBrush && _hoverMapPoint is Point brushPt)
        {
            Color bc = vm.FogOperation == FogPaintOperation.Reveal ? Color.FromRgb(46, 213, 115) : Color.FromRgb(255, 107, 53);
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(220, bc.R, bc.G, bc.B)), 2.0 * invZoom);
            pen.Freeze();
            dc.DrawEllipse(null, pen, brushPt, vm.FogBrushRadius, vm.FogBrushRadius);
        }

        // Draggable Green/Aqua TV Viewport Frame (shown whenever StagedScene == LiveTvScene & enabled)
        if (vm.ShowTvFrameGuide && ReferenceEquals(scene, vm.LiveTvScene) && vm.TvViewportSize.Width > 10 && vm.TvViewportSize.Height > 10)
        {
            DrawTvViewportIndicator(dc, vm, invZoom, pixelsPerDip);
        }
    }

    private void DrawTvViewportIndicator(DrawingContext dc, MainViewModel vm, double invZoom, double pixelsPerDip)
    {
        Size tvSize = vm.TvViewportSize;
        CameraState tvCam = vm.TvCamera;

        // Project the 4 corners of the TV window into Map Coordinates (handles 0/90/180/270 rotation seamlessly!)
        Point topLeft = ViewportMath.ScreenToMap(new Point(0, 0), tvCam, tvSize);
        Point topRight = ViewportMath.ScreenToMap(new Point(tvSize.Width, 0), tvCam, tvSize);
        Point bottomRight = ViewportMath.ScreenToMap(new Point(tvSize.Width, tvSize.Height), tvCam, tvSize);
        Point bottomLeft = ViewportMath.ScreenToMap(new Point(0, tvSize.Height), tvCam, tvSize);

        bool isTvOn = vm.IsPlayerWindowOpen;
        bool isBlackout = isTvOn && vm.IsTvBlackedOut;
        bool isFullyFogged = isTvOn && vm.IsTvFullyFoggedWarningVisible;

        Color frameColor = !isTvOn
            ? Color.FromRgb(124, 196, 250) // Cool blueprint sky-blue while TV is OFF (pre-aiming)
            : (isBlackout
                ? Color.FromRgb(255, 71, 87) // Crimson when Blacked Out
                : (isFullyFogged
                    ? Color.FromRgb(245, 158, 11) // Amber warning when 100% covered in Fog
                    : (vm.TvProfile.SyncMode == TvSyncMode.PhysicalOneInch
                        ? Color.FromRgb(0, 245, 212) // Aqua-emerald for 1" Physical Lock
                        : Color.FromRgb(46, 213, 115)))); // LimeGreen

        var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(isTvOn ? (byte)65 : (byte)28, frameColor.R, frameColor.G, frameColor.B)), (isTvOn ? 7.0 : 4.5) * invZoom);
        glowPen.Freeze();
        var borderPen = new Pen(new SolidColorBrush(frameColor), (isTvOn ? 2.8 : 2.1) * invZoom);
        if (!isTvOn || vm.TvProfile.SyncMode == TvSyncMode.MirrorDm)
            borderPen.DashStyle = DashStyles.Dash;
        borderPen.Freeze();

        var quad = new StreamGeometry();
        using (var ctx = quad.Open())
        {
            ctx.BeginFigure(topLeft, false, true);
            ctx.LineTo(topRight, true, false);
            ctx.LineTo(bottomRight, true, false);
            ctx.LineTo(bottomLeft, true, false);
        }
        quad.Freeze();

        dc.DrawGeometry(null, glowPen, quad);
        dc.DrawGeometry(null, borderPen, quad);

        // Draggable Header Pill along the TV's actual Top Edge — grabbable from ANY active tool!
        Point topEdgeMid = new((topLeft.X + topRight.X) * 0.5, (topLeft.Y + topRight.Y) * 0.5);
        string syncShort = vm.TvProfile.SyncMode switch
        {
            TvSyncMode.PhysicalOneInch => "1\" LOCK",
            TvSyncMode.IndependentTv => "DRAG",
            _ => "MIRRORED"
        };
        string statusPrefix = !isTvOn
            ? "OFF • PRE-AIM"
            : (isBlackout
                ? "BLACKED OUT • Press B"
                : (isFullyFogged
                    ? "100% FOGGED • Reveal or LoS Fog"
                    : (vm.IsPlayerWindowPreviewMode ? "PREVIEW" : "LIVE")));
        string modeTag = $"✥ TV VIEW ({statusPrefix} • {syncShort} • {vm.TvProfile.RotationAngle:0}°)";

        Rect pillRect = TacticalOverlayRenderer.DrawScreenScaledPill(dc, topEdgeMid, modeTag, frameColor, invZoom, pixelsPerDip);
        pillRect.Inflate(5.0 * invZoom, 4.0 * invZoom);
        _tvBadgeMapHitRect = pillRect;
    }

    private void Ensure3x3BoxInitialized(SceneViewModel scene)
    {
        if (_align3x3Initialized) return;
        double cell = Math.Max(20.0, scene.Grid.PixelsPerCell);
        double span = cell * 3.0;
        double cx = ViewModel?.DmCamera.CenterMapX ?? scene.PixelWidth * 0.5;
        double cy = ViewModel?.DmCamera.CenterMapY ?? scene.PixelHeight * 0.5;
        _align3x3Rect = new Rect(cx - span * 0.5, cy - span * 0.5, span, span);
        _align3x3Initialized = true;
    }

    private void Draw3x3AlignmentOverlay(DrawingContext dc, double invZoom, double pixelsPerDip)
    {
        Color cyan = Color.FromRgb(0, 229, 255);
        var fill = new SolidColorBrush(Color.FromArgb(28, 0, 229, 255));
        fill.Freeze();
        var outerPen = new Pen(new SolidColorBrush(cyan), 2.8 * invZoom);
        outerPen.Freeze();
        var innerPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 0, 229, 255)), 1.6 * invZoom)
        {
            DashStyle = DashStyles.Dash
        };
        innerPen.Freeze();

        dc.DrawRectangle(fill, outerPen, _align3x3Rect);

        for (int i = 1; i <= 2; i++)
        {
            double x = _align3x3Rect.Left + (_align3x3Rect.Width / 3.0) * i;
            double y = _align3x3Rect.Top + (_align3x3Rect.Height / 3.0) * i;
            dc.DrawLine(innerPen, new Point(x, _align3x3Rect.Top), new Point(x, _align3x3Rect.Bottom));
            dc.DrawLine(innerPen, new Point(_align3x3Rect.Left, y), new Point(_align3x3Rect.Right, y));
        }

        double hr = 7.5 * invZoom;
        dc.DrawEllipse(Brushes.White, outerPen, _align3x3Rect.TopLeft, hr, hr);
        dc.DrawEllipse(Brushes.Gold, outerPen, _align3x3Rect.BottomRight, hr, hr);

        TacticalOverlayRenderer.DrawScreenScaledPill(
            dc,
            new Point(_align3x3Rect.Left + _align3x3Rect.Width * 0.5, _align3x3Rect.Top - 18 * invZoom),
            "Drag Top-Left to an intersection • Drag Gold Bottom-Right over 3×3 squares",
            cyan,
            invZoom,
            pixelsPerDip);
    }

    private void DrawEmptyStateOverlay(DrawingContext dc)
    {
        double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var title = new FormattedText(
            "Load or Drop a .dcvtt Multi-Floor Bundle, 4K/8K Map, .dd2vtt/.uvtt, or MP4/WEBM Video",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            BadgeTypeface,
            18,
            new SolidColorBrush(Color.FromRgb(190, 200, 220)),
            ppd);

        var sub = new FormattedText(
            "2-Finger Pinch/Pan or Wheel/Mid-Drag  •  Long-Press or Right-Click for Menu  •  F1 for Controls",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            13,
            new SolidColorBrush(Color.FromRgb(120, 132, 155)),
            ppd);

        dc.DrawText(title, new Point((RenderSize.Width - title.Width) * 0.5, RenderSize.Height * 0.45));
        dc.DrawText(sub, new Point((RenderSize.Width - sub.Width) * 0.5, RenderSize.Height * 0.45 + 32));
    }

    #region Hit-Testing Helpers

    private double GetHitMultiplier(MouseEventArgs? e = null) =>
        (e?.StylusDevice is not null || ViewModel?.IsTouchMode == true) ? 1.55 : 1.0;

    private bool TryGrabAoeRotationHandle(SceneViewModel scene, Point mapPt, double invZoom, double hitMult = 1.0)
    {
        if (ViewModel is null || !ViewModel.ShowAoeLayer) return false;
        if (ViewModel.SelectedAoeTemplate is not { } selAoe || selAoe.Shape is not (AoeShape.Cone or AoeShape.Line or AoeShape.Cube))
            return false;

        double pxPerFoot = Math.Max(1.0, scene.Grid.PixelsPerCell) / Math.Max(1.0, scene.Grid.FeetPerCell);
        double sizePx = selAoe.SizeFeet * pxPerFoot;
        double dist = selAoe.Shape == AoeShape.Cube ? sizePx * 0.65 : sizePx;
        double rad = selAoe.DirectionDegrees * Math.PI / 180.0;
        Point handlePt = new(selAoe.OriginX + Math.Cos(rad) * dist, selAoe.OriginY + Math.Sin(rad) * dist);
        if ((mapPt - handlePt).Length <= 15.0 * invZoom * hitMult)
        {
            _rotatingAoe = selAoe;
            _aoeRotateStartDeg = selAoe.DirectionDegrees;
            _isNewPlacementDrag = false;
            return true;
        }
        return false;
    }

    private FormattedText GetCachedGlyphText(string text, double fontSize, Color color, double pixelsPerDip)
    {
        if (Math.Abs(_glyphCachePpd - pixelsPerDip) > 0.01)
        {
            _glyphTextCache.Clear();
            _glyphCachePpd = pixelsPerDip;
        }

        double clampedSize = Math.Clamp(fontSize, 2.0, 240.0);
        int sizeTenths = (int)Math.Round(clampedSize * 4.0); // Quarter-px quantization avoids churn on micro-zoom
        uint argb = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        var key = (text, sizeTenths, argb);

        if (_glyphTextCache.TryGetValue(key, out var cached))
            return cached;

        if (_glyphTextCache.Count > 256)
            _glyphTextCache.Clear();

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var ft = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            BadgeTypeface,
            sizeTenths * 0.25,
            brush,
            pixelsPerDip);
        _glyphTextCache[key] = ft;
        return ft;
    }

    private DmPinModel? HitTestDmPin(SceneViewModel scene, Point mapPt, double invZoom, double hitMult = 1.0)
    {
        if (ViewModel is null || !ViewModel.ShowDmPinsLayer) return null;
        string? activeId = scene.IsDcvttScene ? scene.DmActiveFloor?.Id : null;
        double maxDist = 16.5 * invZoom * hitMult;
        double maxDistSq = maxDist * maxDist;

        for (int i = scene.DmPins.Count - 1; i >= 0; i--)
        {
            var pin = scene.DmPins[i];
            if (scene.IsDcvttScene && !string.IsNullOrEmpty(pin.LevelId) &&
                !string.Equals(pin.LevelId, activeId, StringComparison.Ordinal))
            {
                continue;
            }
            double dx = mapPt.X - pin.MapX;
            double dy = mapPt.Y - pin.MapY;
            if (dx * dx + dy * dy <= maxDistSq)
                return pin;
        }
        return null;
    }

    private RuntimePortalModel? HitTestPortal(Point mapPt, double extraPadMap = 0.0)
    {
        for (int i = _portalHits.Count - 1; i >= 0; i--)
        {
            Rect r = _portalHits[i].MapHitRect;
            if (extraPadMap > 0.0) r.Inflate(extraPadMap, extraPadMap);
            if (r.Contains(mapPt))
                return _portalHits[i].Portal;
        }
        return null;
    }

    private DcvttSubMapPin? HitTestSubMapPin(Point mapPt, double extraPadMap = 0.0)
    {
        for (int i = _subMapPinHits.Count - 1; i >= 0; i--)
        {
            Rect r = _subMapPinHits[i].MapHitRect;
            if (extraPadMap > 0.0) r.Inflate(extraPadMap, extraPadMap);
            if (r.Contains(mapPt))
                return _subMapPinHits[i].Pin;
        }
        return null;
    }

    private TokenMarkerModel? HitTestToken(SceneViewModel scene, Point mapPt, double invZoom, double hitMult = 1.0)
    {
        if (ViewModel is null || !ViewModel.ShowTokensLayer) return null;
        double cellPx = Math.Max(8.0, scene.Grid.PixelsPerCell);
        for (int i = scene.Tokens.Count - 1; i >= 0; i--)
        {
            var tok = scene.Tokens[i];
            double hitR = Math.Max(14.0 * invZoom * hitMult, tok.SizeCells * cellPx * 0.52);
            if ((mapPt - new Point(tok.MapX, tok.MapY)).Length <= hitR)
                return tok;
        }
        return null;
    }

    private AoeTemplateModel? HitTestAoeOrigin(SceneViewModel scene, Point mapPt, double invZoom, double hitMult = 1.0)
    {
        if (ViewModel is null || !ViewModel.ShowAoeLayer) return null;
        for (int i = scene.AoeTemplates.Count - 1; i >= 0; i--)
        {
            var aoe = scene.AoeTemplates[i];
            if ((mapPt - new Point(aoe.OriginX, aoe.OriginY)).Length <= 24.0 * invZoom * hitMult)
                return aoe;
        }
        return null;
    }

    private AoeTemplateModel? HitTestHoveredAoe(SceneViewModel scene, Point mapPt, double invZoom)
    {
        if (ViewModel is null || !ViewModel.ShowAoeLayer || scene.AoeTemplates.Count == 0) return null;
        double pxPerFoot = Math.Max(1.0, scene.Grid.PixelsPerCell) / Math.Max(1.0, scene.Grid.FeetPerCell);

        // First prioritize hovering directly over an AoE origin anchor
        var byOrigin = HitTestAoeOrigin(scene, mapPt, invZoom);
        if (byOrigin is not null) return byOrigin;

        // Otherwise check top-most AoE body (using the exact renderer geometry helper)
        for (int i = scene.AoeTemplates.Count - 1; i >= 0; i--)
        {
            var aoe = scene.AoeTemplates[i];
            if (TacticalOverlayRenderer.IsPointInAoe(aoe, mapPt, pxPerFoot))
                return aoe;
        }
        return null;
    }

    #endregion

    #region Mouse & Keyboard Interaction (DM View)

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!IsDmView || ViewModel is null) return;

        e.Handled = true;
        Point cursorScreen = e.GetPosition(this);

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            if (ViewModel.ActiveTool == DmToolMode.FogBrush)
            {
                double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
                ViewModel.FogBrushRadius *= factor;
                return;
            }
            if (ViewModel.SelectedAoeTemplate is not null)
            {
                ViewModel.SelectedAoeTemplate.DirectionDegrees = (ViewModel.SelectedAoeTemplate.DirectionDegrees + (e.Delta > 0 ? 15 : -15)) % 360;
                return;
            }
        }

        double zoomFactor = e.Delta > 0 ? 1.16 : (1.0 / 1.16);
        ViewModel.DmCamera = ViewportMath.ZoomAroundScreenPoint(ViewModel.DmCamera, RenderSize, cursorScreen, zoomFactor);
    }

    #region Multi-Touch Pinch-Zoom, 2-Finger Pan & Long-Press Context Menu

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (!IsDmView || ViewModel is null) return;
        Focus();

        Point pt = e.GetTouchPoint(this).Position;
        var outcome = _touchProcessor.OnTouchDown(e.TouchDevice.Id, pt, DateTime.UtcNow);

        if (outcome.StartLongPressTimer)
        {
            _longPressTimer.Stop();
            _longPressTimer.Start();
        }

        if (outcome.EnteredMultiTouch)
        {
            _longPressTimer.Stop();
            EndOrAbortActiveSingleTouchAction(rollbackUndo: outcome.ShouldCancelRecentSingleStroke);
            e.Handled = true;
        }
        else if (_touchProcessor.IsSuppressingPointerTool)
        {
            e.Handled = true;
        }
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        if (!IsDmView || ViewModel is null) return;

        Point pt = e.GetTouchPoint(this).Position;
        var outcome = _touchProcessor.OnTouchMove(e.TouchDevice.Id, pt);

        if (outcome.CancelLongPress)
        {
            _longPressTimer.Stop();
        }

        if (outcome.HasManipulationDelta)
        {
            ViewModel.DmCamera = ViewportMath.ApplyTouchManipulation(
                ViewModel.DmCamera,
                RenderSize,
                outcome.PrevMidpoint,
                outcome.CurrMidpoint,
                outcome.ScaleRatio);
            e.Handled = true;
        }
        else if (_touchProcessor.IsSuppressingPointerTool)
        {
            e.Handled = true;
        }
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        if (!IsDmView) return;

        bool wasSuppressing = _touchProcessor.IsSuppressingPointerTool;
        _longPressTimer.Stop();
        _touchProcessor.OnTouchUpOrLeave(e.TouchDevice.Id);

        if (wasSuppressing)
        {
            e.Handled = true;
        }
    }

    protected override void OnTouchLeave(TouchEventArgs e)
    {
        base.OnTouchLeave(e);
        if (!IsDmView) return;

        _longPressTimer.Stop();
        _touchProcessor.OnTouchUpOrLeave(e.TouchDevice.Id);
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        if (!IsDmView) return;

        _longPressTimer.Stop();
        _touchProcessor.OnTouchUpOrLeave(e.TouchDevice.Id);
    }

    private void OnLongPressTimerTick(object? sender, EventArgs e)
    {
        _longPressTimer.Stop();
        if (!IsDmView || ViewModel?.StagedScene is not { } scene) return;

        Point? screenPtOpt = _touchProcessor.TryTriggerLongPress(DateTime.UtcNow);
        if (screenPtOpt is not Point screenPt) return;

        EndOrAbortActiveSingleTouchAction(rollbackUndo: true);

        Point mapPt = ViewportMath.ScreenToMap(screenPt, ViewModel.DmCamera, RenderSize);
        double invZoom = 1.0 / Math.Max(0.04, ViewModel.DmCamera.Zoom);
        double extraPad = 8.0 * invZoom;

        if (ViewModel.ShowDmRoomBadges && ViewModel.ActiveTool != DmToolMode.RoomPrep)
        {
            for (int i = _roomBadgeHits.Count - 1; i >= 0; i--)
            {
                Rect r = _roomBadgeHits[i].MapHitRect;
                r.Inflate(extraPad, extraPad);
                if (r.Contains(mapPt))
                {
                    ShowRoomContextMenu(scene, _roomBadgeHits[i].Room, screenPt);
                    return;
                }
            }
        }

        ShowCanvasOrElementContextMenu(scene, mapPt, invZoom, hitMult: 1.55, anchorScreenPt: screenPt);
    }

    private void EndOrAbortActiveSingleTouchAction(bool rollbackUndo)
    {
        var vm = ViewModel;
        if (vm is null) return;

        if (_isPaintingFogBrush)
        {
            _isPaintingFogBrush = false;
            vm.StagedScene?.FogEngine?.EndBrushStroke();
            ReleaseMouseCapture();
            if (rollbackUndo) vm.Undo();
            else vm.RefreshTvVisibilityBannerState();
        }

        if (_isDraggingFogBox)
        {
            _isDraggingFogBox = false;
            ReleaseMouseCapture();
        }

        if (_isDraggingRuler)
        {
            _isDraggingRuler = false;
            ReleaseMouseCapture();
            if (rollbackUndo) vm.IsRulerActive = false;
        }

        if (_activePencilStroke is not null)
        {
            var finished = _activePencilStroke;
            _activePencilStroke = null;
            ReleaseMouseCapture();
            if (!rollbackUndo && finished.Points.Count > 1)
                vm.AddPencilStrokeWithHistory(finished);
        }

        if (_isLeftCanvasPanning || _isDraggingTvFrame || _align3x3DragMode != 0)
        {
            _isLeftCanvasPanning = false;
            _isDraggingTvFrame = false;
            _align3x3DragMode = 0;
            Cursor = Cursors.Arrow;
            ReleaseMouseCapture();
        }

        if (_draggingToken is not null || _draggingAoeOrigin is not null || _rotatingAoe is not null || _draggingPin is not null)
        {
            bool wasNew = _isNewPlacementDrag;
            _draggingToken = null;
            _draggingAoeOrigin = null;
            _rotatingAoe = null;
            _draggingPin = null;
            _isNewPlacementDrag = false;
            ReleaseMouseCapture();
            if (rollbackUndo && wasNew) vm.Undo();
        }

        if (rollbackUndo && _polygonDraftPoints.Count > 0 && (DateTime.UtcNow - _lastPolygonVertexAddedUtc).TotalMilliseconds <= 260.0)
        {
            _polygonDraftPoints.RemoveAt(_polygonDraftPoints.Count - 1);
            vm.UpdatePolygonDraftCount(_polygonDraftPoints.Count);
        }

        InvalidateVisual();
    }

    #endregion

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (!IsDmView || ViewModel is null) return;
        if (e.StylusDevice is not null && _touchProcessor.IsSuppressingPointerTool)
        {
            e.Handled = true;
            return;
        }
        Focus();

        Point screenPt = e.GetPosition(this);
        double hitMult = GetHitMultiplier(e);

        // Middle mouse button ALWAYS pans (Ctrl+Middle pans TV directly!)
        if (e.ChangedButton == MouseButton.Middle)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && ReferenceEquals(ViewModel.StagedScene, ViewModel.LiveTvScene))
            {
                if (ViewModel.TvProfile.SyncMode == TvSyncMode.MirrorDm)
                    ViewModel.TvProfile.SyncMode = TvSyncMode.IndependentTv;
                _isCtrlMiddlePanningTv = true;
                Cursor = Cursors.SizeAll;
            }
            else
            {
                _isMiddlePanning = true;
                Cursor = Cursors.ScrollAll;
            }
            _lastPanScreenPt = screenPt;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        var scene = ViewModel.StagedScene;
        if (scene is null) return;

        Point mapPt = ViewportMath.ScreenToMap(screenPt, ViewModel.DmCamera, RenderSize);
        double invZoom = 1.0 / Math.Max(0.04, ViewModel.DmCamera.Zoom);
        double extraPad = hitMult > 1.0 ? 8.0 * invZoom : 0.0;

        // Alt + LeftClick triggers Ping from ANY tool!
        if (e.ChangedButton == MouseButton.Left && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            ViewModel.TriggerPing(mapPt);
            SetAnimationLoop(true);
            e.Handled = true;
            return;
        }

        // Space + LeftClick pans from ANY tool!
        if (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space))
        {
            _isLeftCanvasPanning = true;
            _lastPanScreenPt = screenPt;
            Cursor = Cursors.ScrollAll;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // Direct TV VIEW Top Pill Badge Drag — works from ANY active tool without switching!
        if (e.ChangedButton == MouseButton.Left
            && ViewModel.ShowTvFrameGuide
            && ReferenceEquals(scene, ViewModel.LiveTvScene)
            && _tvBadgeMapHitRect is Rect tvBadgeRect)
        {
            Rect expandedTvRect = tvBadgeRect;
            if (extraPad > 0.0) expandedTvRect.Inflate(extraPad, extraPad);
            if (expandedTvRect.Contains(mapPt))
            {
                if (ViewModel.TvProfile.SyncMode == TvSyncMode.MirrorDm)
                    ViewModel.TvProfile.SyncMode = TvSyncMode.IndependentTv;

                _isDraggingTvFrame = true;
                _tvFrameGrabMapOffset = new Point(ViewModel.TvCamera.CenterMapX, ViewModel.TvCamera.CenterMapY) - mapPt;
                Cursor = Cursors.SizeAll;
                CaptureMouse();
                e.Handled = true;
                return;
            }
        }

        // Check clickable 1-Click Room Badges first!
        if (ViewModel.ShowDmRoomBadges && ViewModel.ActiveTool != DmToolMode.RoomPrep)
        {
            for (int i = _roomBadgeHits.Count - 1; i >= 0; i--)
            {
                Rect r = _roomBadgeHits[i].MapHitRect;
                if (extraPad > 0.0) r.Inflate(extraPad, extraPad);
                if (r.Contains(mapPt))
                {
                    var room = _roomBadgeHits[i].Room;
                    if (e.ChangedButton == MouseButton.Left)
                    {
                        scene.ToggleRoomReveal(room, ViewModel.FogFeatherSoftness);
                        ViewModel.HasUnsavedChanges = true;
                        ViewModel.NotifyUndoRedoChanged();
                        e.Handled = true;
                        return;
                    }
                    if (e.ChangedButton == MouseButton.Right)
                    {
                        ShowRoomContextMenu(scene, room);
                        e.Handled = true;
                        return;
                    }
                }
            }
        }

        // Interactive .dcvtt Portals (click/tap door handle directly from Select, FogBrush, or placement tools!) & World SubMap Pins
        bool allowPortalClick = ViewModel.ActiveTool is DmToolMode.PanSelect or DmToolMode.FogBrush
            or DmToolMode.PlaceToken or DmToolMode.PlaceAoe or DmToolMode.PlaceDmPin;
        if (e.ChangedButton == MouseButton.Left && allowPortalClick)
        {
            if (HitTestPortal(mapPt, extraPad) is { } clickedPortal)
            {
                ViewModel.TogglePortalClosed(scene, clickedPortal);
                e.Handled = true;
                return;
            }

            if (ViewModel.ActiveTool == DmToolMode.PanSelect && HitTestSubMapPin(mapPt, extraPad) is { } clickedSubPin)
            {
                _ = ViewModel.JumpToWorldSubMapPinAsync(clickedSubPin);
                e.Handled = true;
                return;
            }
        }

        // Universal Right-Click Context Menu (except when FogBrush right-drags inverse fog or Polygon draft is closing)
        if (e.ChangedButton == MouseButton.Right)
        {
            if (ViewModel.ActiveTool == DmToolMode.FogBrush)
            {
                // Handled below in FogBrush switch case
            }
            else if (ViewModel.ActiveTool is DmToolMode.FogPolygon or DmToolMode.RoomPrep && _polygonDraftPoints.Count > 0)
            {
                CommitPolygonDraft(scene);
                e.Handled = true;
                return;
            }
            else
            {
                ShowCanvasOrElementContextMenu(scene, mapPt, invZoom, hitMult);
                e.Handled = true;
                return;
            }
        }

        // Dispatch by ActiveTool
        switch (ViewModel.ActiveTool)
        {
            case DmToolMode.PanSelect:
                HandlePanSelectMouseDown(e, screenPt, mapPt, invZoom, scene, hitMult);
                break;

            case DmToolMode.FogBrush:
                if (e.ChangedButton is MouseButton.Left or MouseButton.Right && scene.FogEngine is not null)
                {
                    _isPaintingFogBrush = true;
                    _activeBrushOp = e.ChangedButton == MouseButton.Right
                        ? (ViewModel.FogOperation == FogPaintOperation.Reveal ? FogPaintOperation.Hide : FogPaintOperation.Reveal)
                        : ViewModel.FogOperation;

                    scene.FogEngine.BeginBrushStroke(mapPt, ViewModel.FogBrushRadius, _activeBrushOp, ViewModel.FogFeatherSoftness);
                    scene.RecordFogHistoryStep("Fog Brush");
                    ViewModel.HasUnsavedChanges = true;
                    ViewModel.NotifyUndoRedoChanged();
                    ViewModel.RefreshTvVisibilityBannerState();
                    CaptureMouse();
                    InvalidateVisual();
                    e.Handled = true;
                }
                break;

            case DmToolMode.FogBox:
                if (e.ChangedButton == MouseButton.Left)
                {
                    _isDraggingFogBox = true;
                    _fogBoxStartMapPt = mapPt;
                    _fogBoxCurrentMapPt = mapPt;
                    CaptureMouse();
                    InvalidateVisual();
                    e.Handled = true;
                }
                break;

            case DmToolMode.FogPolygon:
            case DmToolMode.RoomPrep:
                HandlePolygonToolMouseDown(e, mapPt, invZoom, scene, hitMult);
                break;

            case DmToolMode.GridAlign3x3:
                if (e.ChangedButton == MouseButton.Left)
                {
                    Ensure3x3BoxInitialized(scene);
                    double handleR = 14.0 * invZoom * hitMult;
                    if ((mapPt - _align3x3Rect.BottomRight).Length <= handleR)
                        _align3x3DragMode = 2;
                    else if ((mapPt - _align3x3Rect.TopLeft).Length <= handleR)
                        _align3x3DragMode = 3;
                    else if (_align3x3Rect.Contains(mapPt))
                        _align3x3DragMode = 1;
                    else
                    {
                        _align3x3Rect = new Rect(mapPt.X, mapPt.Y, _align3x3Rect.Width, _align3x3Rect.Height);
                        _align3x3DragMode = 1;
                        Apply3x3BoxToGrid(scene);
                    }

                    _align3x3DragStartMap = mapPt;
                    _align3x3StartRect = _align3x3Rect;
                    CaptureMouse();
                    InvalidateVisual();
                    e.Handled = true;
                }
                break;

            case DmToolMode.Pencil:
                if (e.ChangedButton == MouseButton.Left)
                {
                    _activePencilStroke = new PencilStrokeModel
                    {
                        ColorHex = ViewModel.PencilColorHex,
                        Thickness = ViewModel.PencilThickness,
                        Points = [new Point2D(mapPt.X, mapPt.Y)]
                    };
                    CaptureMouse();
                    InvalidateVisual();
                    e.Handled = true;
                }
                break;

            case DmToolMode.Ping:
                if (e.ChangedButton == MouseButton.Left)
                {
                    ViewModel.TriggerPing(mapPt);
                    SetAnimationLoop(true);
                    e.Handled = true;
                }
                break;

            case DmToolMode.Ruler:
                if (e.ChangedButton == MouseButton.Left)
                {
                    ViewModel.RulerStartMapPt = mapPt;
                    ViewModel.RulerEndMapPt = mapPt;
                    ViewModel.IsRulerActive = true;
                    _isDraggingRuler = true;
                    CaptureMouse();
                    e.Handled = true;
                }
                break;

            case DmToolMode.PlaceAoe:
                if (e.ChangedButton == MouseButton.Left)
                {
                    if (TryGrabAoeRotationHandle(scene, mapPt, invZoom, hitMult))
                    {
                        CaptureMouse();
                        e.Handled = true;
                        return;
                    }

                    if (HitTestAoeOrigin(scene, mapPt, invZoom, hitMult) is { } existingAoe)
                    {
                        ViewModel.SelectedAoeTemplate = existingAoe;
                        ViewModel.SelectedToken = null;
                        ViewModel.SelectedDmPin = null;
                        _draggingAoeOrigin = existingAoe;
                        _elementDragStartPt = new Point(existingAoe.OriginX, existingAoe.OriginY);
                        _dragElementOffset = _elementDragStartPt - mapPt;
                        _isNewPlacementDrag = false;
                        CaptureMouse();
                        e.Handled = true;
                        return;
                    }

                    var created = ViewModel.PlaceNewAoeAt(mapPt);
                    _rotatingAoe = created;
                    _aoeRotateStartDeg = created.DirectionDegrees;
                    _isNewPlacementDrag = true;
                    CaptureMouse();
                    e.Handled = true;
                }
                break;

            case DmToolMode.PlaceToken:
                if (e.ChangedButton == MouseButton.Left)
                {
                    if (HitTestToken(scene, mapPt, invZoom, hitMult) is { } existingTok)
                    {
                        ViewModel.SelectedToken = existingTok;
                        ViewModel.SelectedAoeTemplate = null;
                        ViewModel.SelectedDmPin = null;
                        _draggingToken = existingTok;
                        _elementDragStartPt = new Point(existingTok.MapX, existingTok.MapY);
                        _dragElementOffset = _elementDragStartPt - mapPt;
                        _isNewPlacementDrag = false;
                        CaptureMouse();
                        e.Handled = true;
                        return;
                    }

                    var tok = ViewModel.PlaceNewTokenAt(mapPt);
                    _draggingToken = tok;
                    _elementDragStartPt = new Point(tok.MapX, tok.MapY);
                    _dragElementOffset = new Vector(0, 0);
                    _isNewPlacementDrag = true;
                    CaptureMouse();
                    e.Handled = true;
                }
                break;

            case DmToolMode.PlaceDmPin:
                if (e.ChangedButton == MouseButton.Left)
                {
                    if (HitTestDmPin(scene, mapPt, invZoom, hitMult) is { } existingPin)
                    {
                        ViewModel.SelectedDmPin = existingPin;
                        ViewModel.SelectedToken = null;
                        ViewModel.SelectedAoeTemplate = null;
                        _draggingPin = existingPin;
                        _elementDragStartPt = new Point(existingPin.MapX, existingPin.MapY);
                        _dragElementOffset = _elementDragStartPt - mapPt;
                        _isNewPlacementDrag = false;
                        CaptureMouse();
                        e.Handled = true;
                        return;
                    }

                    var pin = ViewModel.PlaceNewDmPinAt(mapPt);
                    _draggingPin = pin;
                    _elementDragStartPt = new Point(pin.MapX, pin.MapY);
                    _dragElementOffset = new Vector(0, 0);
                    _isNewPlacementDrag = true;
                    CaptureMouse();
                    e.Handled = true;
                }
                break;
        }
    }

    private void HandlePanSelectMouseDown(MouseButtonEventArgs e, Point screenPt, Point mapPt, double invZoom, SceneViewModel scene, double hitMult = 1.0)
    {
        var vm = ViewModel!;
        if (e.ChangedButton != MouseButton.Left) return;

        // 1. Check Selected AoE rotation handle
        if (TryGrabAoeRotationHandle(scene, mapPt, invZoom, hitMult))
        {
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // 2. Check DM Pins
        if (HitTestDmPin(scene, mapPt, invZoom, hitMult) is { } pin)
        {
            vm.SelectedDmPin = pin;
            vm.SelectedToken = null;
            vm.SelectedAoeTemplate = null;
            _draggingPin = pin;
            _elementDragStartPt = new Point(pin.MapX, pin.MapY);
            _dragElementOffset = _elementDragStartPt - mapPt;
            _isNewPlacementDrag = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // 3. Check Tokens / Rings
        if (HitTestToken(scene, mapPt, invZoom, hitMult) is { } tok)
        {
            vm.SelectedToken = tok;
            vm.SelectedAoeTemplate = null;
            vm.SelectedDmPin = null;
            _draggingToken = tok;
            _elementDragStartPt = new Point(tok.MapX, tok.MapY);
            _dragElementOffset = _elementDragStartPt - mapPt;
            _isNewPlacementDrag = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // 4. Check AoE Template origins (or body if hovered)
        var aoeHit = HitTestAoeOrigin(scene, mapPt, invZoom, hitMult) ?? HitTestHoveredAoe(scene, mapPt, invZoom);
        if (aoeHit is not null)
        {
            vm.SelectedAoeTemplate = aoeHit;
            vm.SelectedToken = null;
            vm.SelectedDmPin = null;
            _draggingAoeOrigin = aoeHit;
            _elementDragStartPt = new Point(aoeHit.OriginX, aoeHit.OriginY);
            _dragElementOffset = _elementDragStartPt - mapPt;
            _isNewPlacementDrag = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        // 5. Check Draggable Green TV Viewport Frame when TV is in 1-Inch Lock or Independent mode!
        if (vm.ShowTvFrameGuide && vm.TvProfile.SyncMode != TvSyncMode.MirrorDm && ReferenceEquals(scene, vm.LiveTvScene))
        {
            Rect tvBounds = ViewportMath.GetVisibleMapBounds(vm.TvCamera, vm.TvViewportSize);
            if (tvBounds.Contains(mapPt))
            {
                _isDraggingTvFrame = true;
                _tvFrameGrabMapOffset = new Point(vm.TvCamera.CenterMapX, vm.TvCamera.CenterMapY) - mapPt;
                Cursor = Cursors.SizeAll;
                CaptureMouse();
                e.Handled = true;
                return;
            }
        }

        // 6. Otherwise pan DM viewport
        vm.SelectedToken = null;
        vm.SelectedAoeTemplate = null;
        vm.SelectedDmPin = null;
        _isLeftCanvasPanning = true;
        _lastPanScreenPt = screenPt;
        CaptureMouse();
        e.Handled = true;
    }

    private void HandlePolygonToolMouseDown(MouseButtonEventArgs e, Point mapPt, double invZoom, SceneViewModel scene, double hitMult = 1.0)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        if (e.ClickCount >= 2 && _polygonDraftPoints.Count >= 3)
        {
            CommitPolygonDraft(scene);
            e.Handled = true;
            return;
        }

        // Close if clicking near first vertex
        if (_polygonDraftPoints.Count >= 3)
        {
            Point first = new(_polygonDraftPoints[0].X, _polygonDraftPoints[0].Y);
            if ((mapPt - first).Length <= 14.0 * invZoom * hitMult)
            {
                CommitPolygonDraft(scene);
                e.Handled = true;
                return;
            }
        }

        _polygonDraftPoints.Add(new Point2D(mapPt.X, mapPt.Y));
        _lastPolygonVertexAddedUtc = DateTime.UtcNow;
        ViewModel?.UpdatePolygonDraftCount(_polygonDraftPoints.Count);
        InvalidateVisual();
        e.Handled = true;
    }

    private void CommitPolygonDraft(SceneViewModel scene)
    {
        var vm = ViewModel;
        if (vm is null || _polygonDraftPoints.Count < 3)
        {
            _polygonDraftPoints.Clear();
            vm?.UpdatePolygonDraftCount(0);
            InvalidateVisual();
            return;
        }

        var copy = _polygonDraftPoints.ToList();
        _polygonDraftPoints.Clear();
        vm.UpdatePolygonDraftCount(0);

        if (vm.ActiveTool == DmToolMode.RoomPrep)
        {
            int nextNum = scene.Rooms.Count + 1;
            var room = new FogRoomRegion
            {
                Name = $"Room {nextNum}",
                Points = copy,
                IsRevealed = false
            };
            scene.Rooms.Add(room);
            scene.RecordCustomHistoryStep(
                $"Create {room.Name}",
                undoAction: () => scene.Rooms.Remove(room),
                redoAction: () => scene.Rooms.Add(room));
            vm.StatusMessage = $"Created clickable '{room.Name}'. Tap or click its badge anytime to reveal/hide!";
        }
        else if (scene.FogEngine is not null)
        {
            scene.FogEngine.ApplyPolygon(copy, vm.FogOperation, vm.FogFeatherSoftness);
            scene.RecordFogHistoryStep("Fog Polygon");
            vm.NotifyUndoRedoChanged();
        }

        vm.HasUnsavedChanges = true;
        vm.RefreshTvVisibilityBannerState();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsDmView || ViewModel is null) return;
        if (e.StylusDevice is not null && _touchProcessor.IsSuppressingPointerTool)
        {
            e.Handled = true;
            return;
        }

        Point screenPt = e.GetPosition(this);

        if (_isCtrlMiddlePanningTv)
        {
            Vector delta = screenPt - _lastPanScreenPt;
            _lastPanScreenPt = screenPt;
            if (ViewModel.StagedScene is { } s)
            {
                double dmZoom = Math.Max(0.05, ViewModel.DmCamera.Zoom);
                ViewModel.TvCamera = ViewModel.TvCamera with
                {
                    CenterMapX = Math.Clamp(ViewModel.TvCamera.CenterMapX + delta.X / dmZoom, 0, s.PixelWidth),
                    CenterMapY = Math.Clamp(ViewModel.TvCamera.CenterMapY + delta.Y / dmZoom, 0, s.PixelHeight)
                };
            }
            return;
        }

        if (_isMiddlePanning || _isLeftCanvasPanning)
        {
            Vector delta = screenPt - _lastPanScreenPt;
            _lastPanScreenPt = screenPt;
            ViewModel.DmCamera = ViewportMath.PanByScreenDelta(ViewModel.DmCamera, RenderSize, delta);
            return;
        }

        var scene = ViewModel.StagedScene;
        if (scene is null) return;

        Point mapPt = ViewportMath.ScreenToMap(screenPt, ViewModel.DmCamera, RenderSize);
        _hoverMapPoint = mapPt;

        if (_isDraggingTvFrame)
        {
            Point newTvCenter = mapPt + _tvFrameGrabMapOffset;
            ViewModel.TvCamera = ViewModel.TvCamera with
            {
                CenterMapX = Math.Clamp(newTvCenter.X, 0, scene.PixelWidth),
                CenterMapY = Math.Clamp(newTvCenter.Y, 0, scene.PixelHeight)
            };
            return;
        }

        if (_isPaintingFogBrush && scene.FogEngine is not null)
        {
            scene.FogEngine.ContinueBrushStroke(mapPt, ViewModel.FogBrushRadius, _activeBrushOp, ViewModel.FogFeatherSoftness);
            ScheduleInteractiveRepaint();
            return;
        }

        if (_isDraggingFogBox)
        {
            _fogBoxCurrentMapPt = mapPt;
            ScheduleInteractiveRepaint();
            return;
        }

        if (_align3x3DragMode != 0)
        {
            Vector d = mapPt - _align3x3DragStartMap;
            if (_align3x3DragMode == 1)
            {
                _align3x3Rect = new Rect(_align3x3StartRect.X + d.X, _align3x3StartRect.Y + d.Y, _align3x3StartRect.Width, _align3x3StartRect.Height);
            }
            else if (_align3x3DragMode == 2)
            {
                double size = Math.Max(24.0, Math.Max(mapPt.X - _align3x3StartRect.Left, mapPt.Y - _align3x3StartRect.Top));
                _align3x3Rect = new Rect(_align3x3StartRect.Left, _align3x3StartRect.Top, size, size);
            }
            else if (_align3x3DragMode == 3)
            {
                double newLeft = Math.Min(_align3x3StartRect.Right - 24.0, mapPt.X);
                double newTop = Math.Min(_align3x3StartRect.Bottom - 24.0, mapPt.Y);
                _align3x3Rect = new Rect(new Point(newLeft, newTop), _align3x3StartRect.BottomRight);
            }
            Apply3x3BoxToGrid(scene);
            InvalidateVisual();
            return;
        }

        if (_activePencilStroke is not null)
        {
            var last = _activePencilStroke.Points[^1];
            double dx = mapPt.X - last.X, dy = mapPt.Y - last.Y;
            if (dx * dx + dy * dy >= 4.0)
            {
                _activePencilStroke.Points.Add(new Point2D(mapPt.X, mapPt.Y));
                InvalidateVisual();
            }
            return;
        }

        if (_isDraggingRuler && ViewModel.IsRulerActive && e.LeftButton == MouseButtonState.Pressed)
        {
            ViewModel.RulerEndMapPt = mapPt;
            return;
        }

        if (_draggingToken is not null)
        {
            Point raw = mapPt + _dragElementOffset;
            Point target = ViewModel.SnapTokensToGrid
                ? ViewModel.SnapPointToCellCenter(raw, scene.Grid, _draggingToken.SizeCells)
                : raw;
            _draggingToken.MapX = target.X;
            _draggingToken.MapY = target.Y;
            return;
        }

        if (_draggingAoeOrigin is not null)
        {
            Point target = mapPt + _dragElementOffset;
            _draggingAoeOrigin.OriginX = target.X;
            _draggingAoeOrigin.OriginY = target.Y;
            return;
        }

        if (_rotatingAoe is not null)
        {
            Vector v = mapPt - new Point(_rotatingAoe.OriginX, _rotatingAoe.OriginY);
            if (v.Length > 3.0)
            {
                _rotatingAoe.DirectionDegrees = Math.Atan2(v.Y, v.X) * 180.0 / Math.PI;
            }
            return;
        }

        if (_draggingPin is not null)
        {
            Point target = mapPt + _dragElementOffset;
            _draggingPin.MapX = target.X;
            _draggingPin.MapY = target.Y;
            return;
        }

        // Hover feedback: cursor on TV VIEW badge, clickable portals, DM encounter pins & hovered AoE pill
        double invZoom = 1.0 / Math.Max(0.04, ViewModel.DmCamera.Zoom);
        bool overTvBadge = _tvBadgeMapHitRect is Rect bRect && bRect.Contains(mapPt);

        var newHoverPortal = HitTestPortal(mapPt);
        var newHoverPin = HitTestDmPin(scene, mapPt, invZoom);
        var newHoverAoe = HitTestHoveredAoe(scene, mapPt, invZoom);

        Cursor = overTvBadge ? Cursors.SizeAll : (newHoverPortal is not null || newHoverPin is not null ? Cursors.Hand : Cursors.Arrow);

        bool hoverChanged =
            !ReferenceEquals(_hoveredAoe, newHoverAoe) ||
            !ReferenceEquals(_hoveredPin, newHoverPin) ||
            !ReferenceEquals(_hoveredPortal, newHoverPortal);

        _hoveredAoe = newHoverAoe;
        _hoveredPin = newHoverPin;
        _hoveredPortal = newHoverPortal;

        if (hoverChanged || ViewModel.ActiveTool is DmToolMode.FogBrush or DmToolMode.FogPolygon or DmToolMode.RoomPrep)
        {
            ScheduleInteractiveRepaint();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (!IsDmView || ViewModel is null) return;
        if (e.StylusDevice is not null && _touchProcessor.IsSuppressingPointerTool)
        {
            e.Handled = true;
            return;
        }

        if (e.ChangedButton == MouseButton.Middle && (_isMiddlePanning || _isCtrlMiddlePanningTv))
        {
            _isMiddlePanning = false;
            _isCtrlMiddlePanningTv = false;
            Cursor = Cursors.Arrow;
            ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_isLeftCanvasPanning)
        {
            _isLeftCanvasPanning = false;
            Cursor = Cursors.Arrow;
            ReleaseMouseCapture();
            InvalidateVisual();
        }

        if (_isDraggingTvFrame)
        {
            _isDraggingTvFrame = false;
            Cursor = Cursors.Arrow;
            ViewModel.HasUnsavedChanges = true;
            ReleaseMouseCapture();
            InvalidateVisual();
        }

        if (_isPaintingFogBrush)
        {
            _isPaintingFogBrush = false;
            ViewModel.StagedScene?.FogEngine?.EndBrushStroke();
            ReleaseMouseCapture();
            ViewModel.RefreshTvVisibilityBannerState();
            InvalidateVisual();
        }

        if (_isDraggingFogBox)
        {
            _isDraggingFogBox = false;
            ReleaseMouseCapture();
            var rect = new Rect(_fogBoxStartMapPt, _fogBoxCurrentMapPt);
            if (ViewModel.StagedScene?.FogEngine is not null && rect.Width > 2 && rect.Height > 2)
            {
                ViewModel.StagedScene.FogEngine.ApplyRectangle(rect, ViewModel.FogOperation, ViewModel.FogFeatherSoftness);
                ViewModel.StagedScene.RecordFogHistoryStep("Fog Box");
                ViewModel.HasUnsavedChanges = true;
                ViewModel.NotifyUndoRedoChanged();
                ViewModel.RefreshTvVisibilityBannerState();
            }
            InvalidateVisual();
        }

        if (_align3x3DragMode != 0)
        {
            _align3x3DragMode = 0;
            ReleaseMouseCapture();
        }

        if (_activePencilStroke is not null)
        {
            var finished = _activePencilStroke;
            _activePencilStroke = null;
            ReleaseMouseCapture();
            ViewModel.AddPencilStrokeWithHistory(finished);
        }

        if (_isDraggingRuler && e.ChangedButton == MouseButton.Left)
        {
            _isDraggingRuler = false;
            ReleaseMouseCapture();
            // A single click without dragging clears a pinned ruler cleanly; dragging leaves it pinned until next click or Esc
            if ((ViewModel.RulerEndMapPt - ViewModel.RulerStartMapPt).Length < 2.0)
            {
                ViewModel.IsRulerActive = false;
            }
            InvalidateVisual();
            e.Handled = true;
        }

        if (_draggingToken is { } movedTok)
        {
            _draggingToken = null;
            Point start = _elementDragStartPt;
            Point end = new(movedTok.MapX, movedTok.MapY);
            if (!_isNewPlacementDrag && (end - start).Length > 1.0 && ViewModel.StagedScene is { } s)
            {
                s.RecordCustomHistoryStep(
                    "Move Ring/Token",
                    undoAction: () => { movedTok.MapX = start.X; movedTok.MapY = start.Y; },
                    redoAction: () => { movedTok.MapX = end.X; movedTok.MapY = end.Y; });
            }
            _isNewPlacementDrag = false;
            ReleaseMouseCapture();
        }

        if (_draggingAoeOrigin is { } movedAoe)
        {
            _draggingAoeOrigin = null;
            Point start = _elementDragStartPt;
            Point end = new(movedAoe.OriginX, movedAoe.OriginY);
            if (!_isNewPlacementDrag && (end - start).Length > 1.0 && ViewModel.StagedScene is { } s)
            {
                s.RecordCustomHistoryStep(
                    "Move Spell AoE",
                    undoAction: () => { movedAoe.OriginX = start.X; movedAoe.OriginY = start.Y; },
                    redoAction: () => { movedAoe.OriginX = end.X; movedAoe.OriginY = end.Y; });
            }
            _isNewPlacementDrag = false;
            ReleaseMouseCapture();
        }

        if (_rotatingAoe is { } rotAoe)
        {
            _rotatingAoe = null;
            double startDeg = _aoeRotateStartDeg;
            double endDeg = rotAoe.DirectionDegrees;
            if (!_isNewPlacementDrag && Math.Abs(endDeg - startDeg) > 0.5 && ViewModel.StagedScene is { } s)
            {
                s.RecordCustomHistoryStep(
                    "Rotate Spell AoE",
                    undoAction: () => rotAoe.DirectionDegrees = startDeg,
                    redoAction: () => rotAoe.DirectionDegrees = endDeg);
            }
            _isNewPlacementDrag = false;
            ReleaseMouseCapture();
        }

        if (_draggingPin is { } movedPin)
        {
            _draggingPin = null;
            Point start = _elementDragStartPt;
            Point end = new(movedPin.MapX, movedPin.MapY);
            if (!_isNewPlacementDrag && (end - start).Length > 1.0 && ViewModel.StagedScene is { } s)
            {
                s.RecordCustomHistoryStep(
                    "Move DM Pin",
                    undoAction: () => { movedPin.MapX = start.X; movedPin.MapY = start.Y; },
                    redoAction: () => { movedPin.MapX = end.X; movedPin.MapY = end.Y; });
            }
            _isNewPlacementDrag = false;
            ReleaseMouseCapture();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsDmView) return;

        bool changed = false;

        if (_isMiddlePanning || _isCtrlMiddlePanningTv || _isLeftCanvasPanning || _isDraggingTvFrame)
        {
            _isMiddlePanning = false;
            _isCtrlMiddlePanningTv = false;
            _isLeftCanvasPanning = false;
            _isDraggingTvFrame = false;
            Cursor = Cursors.Arrow;
            changed = true;
        }

        if (_isPaintingFogBrush)
        {
            _isPaintingFogBrush = false;
            ViewModel?.StagedScene?.FogEngine?.EndBrushStroke();
            ViewModel?.RefreshTvVisibilityBannerState();
            changed = true;
        }

        if (_isDraggingFogBox)
        {
            _isDraggingFogBox = false;
            changed = true;
        }

        if (_isDraggingRuler)
        {
            _isDraggingRuler = false;
            changed = true;
        }

        if (_align3x3DragMode != 0)
        {
            _align3x3DragMode = 0;
            changed = true;
        }

        if (_activePencilStroke is not null)
        {
            var finished = _activePencilStroke;
            _activePencilStroke = null;
            if (finished.Points.Count > 1)
                ViewModel?.AddPencilStrokeWithHistory(finished);
            changed = true;
        }

        if (_draggingToken is not null || _draggingAoeOrigin is not null || _rotatingAoe is not null || _draggingPin is not null)
        {
            _draggingToken = null;
            _draggingAoeOrigin = null;
            _rotatingAoe = null;
            _draggingPin = null;
            _isNewPlacementDrag = false;
            changed = true;
        }

        if (changed) InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverMapPoint = null;
        _hoveredAoe = null;
        _hoveredPin = null;
        _hoveredPortal = null;
        if (IsDmView) InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsDmView || ViewModel is null) return;

        if (e.Key == Key.Escape)
        {
            if (_polygonDraftPoints.Count > 0)
            {
                _polygonDraftPoints.Clear();
                ViewModel.UpdatePolygonDraftCount(0);
                InvalidateVisual();
                e.Handled = true;
            }
            else if (ViewModel.IsRulerActive)
            {
                ViewModel.IsRulerActive = false;
                e.Handled = true;
            }
            else
            {
                ViewModel.SelectedToken = null;
                ViewModel.SelectedAoeTemplate = null;
                ViewModel.SelectedDmPin = null;
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Enter && _polygonDraftPoints.Count >= 3 && ViewModel.StagedScene is not null)
        {
            CommitPolygonDraft(ViewModel.StagedScene);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            ViewModel.DeleteSelectedElement();
            e.Handled = true;
        }
        else if (e.Key == Key.OemOpenBrackets)
        {
            ViewModel.FogBrushRadius *= 0.85;
            e.Handled = true;
        }
        else if (e.Key == Key.OemCloseBrackets)
        {
            ViewModel.FogBrushRadius *= 1.18;
            e.Handled = true;
        }
    }

    private void Apply3x3BoxToGrid(SceneViewModel scene)
    {
        double cellPx = Math.Max(8.0, _align3x3Rect.Width / 3.0);
        scene.Grid.IsVisible = true;
        scene.Grid.PixelsPerCell = cellPx;
        scene.Grid.OffsetX = ((_align3x3Rect.Left % cellPx) + cellPx) % cellPx;
        scene.Grid.OffsetY = ((_align3x3Rect.Top % cellPx) + cellPx) % cellPx;

        if (ViewModel is not null)
        {
            ViewModel.HasUnsavedChanges = true;
            if (ViewModel.TvProfile.SyncMode == TvSyncMode.PhysicalOneInch)
                ViewModel.UpdateTvCameraSync();
            ViewModel.StatusMessage = $"Calibrated Grid: {cellPx:0.1} px/square (Offset {scene.Grid.OffsetX:0.1}, {scene.Grid.OffsetY:0.1}).";
        }
    }

    private void OpenContextMenuAt(ContextMenu menu, Point? anchorScreenPt)
    {
        if (anchorScreenPt is Point sp)
        {
            menu.PlacementTarget = this;
            menu.Placement = PlacementMode.RelativePoint;
            menu.HorizontalOffset = sp.X;
            menu.VerticalOffset = sp.Y;
        }
        menu.IsOpen = true;
    }

    private void ShowRoomContextMenu(SceneViewModel scene, FogRoomRegion room, Point? anchorScreenPt = null)
    {
        var vm = ViewModel;
        var menu = new ContextMenu();

        var toggleItem = new MenuItem { Header = room.IsRevealed ? "Hide Room Fog" : "Reveal Room Fog" };
        toggleItem.Click += (_, _) =>
        {
            scene.ToggleRoomReveal(room, vm?.FogFeatherSoftness ?? 0.06);
            if (vm is not null) vm.HasUnsavedChanges = true;
        };

        var centerTvItem = new MenuItem { Header = "Center TV View on Room" };
        centerTvItem.Click += (_, _) => vm?.CenterTvAtMapPoint(new Point(room.Centroid.X, room.Centroid.Y));

        var deleteItem = new MenuItem { Header = $"Delete '{room.Name}'" };
        deleteItem.Click += (_, _) => vm?.DeleteRoom(room);

        menu.Items.Add(toggleItem);
        menu.Items.Add(centerTvItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(deleteItem);
        OpenContextMenuAt(menu, anchorScreenPt);
    }

    private void ShowCanvasOrElementContextMenu(SceneViewModel scene, Point mapPt, double invZoom, double hitMult = 1.0, Point? anchorScreenPt = null)
    {
        var vm = ViewModel;
        if (vm is null) return;

        var menu = new ContextMenu();
        double extraPad = hitMult > 1.0 ? 8.0 * invZoom : 0.0;

        if (HitTestPortal(mapPt, extraPad) is { } portal)
        {
            var toggleOpen = new MenuItem { Header = portal.Closed ? "Open Door / Portal" : "Close Door / Portal" };
            toggleOpen.Click += (_, _) => vm.TogglePortalClosed(scene, portal);

            var toggleLock = new MenuItem { Header = "Locked", IsCheckable = true, IsChecked = portal.Locked };
            toggleLock.Click += (_, _) => vm.TogglePortalLocked(scene, portal);

            var toggleLight = new MenuItem { Header = "Blocks Light When Closed", IsCheckable = true, IsChecked = portal.BlocksLightWhenClosed };
            toggleLight.Click += (_, _) => vm.TogglePortalBlocksLight(scene, portal);

            var centerItem = new MenuItem { Header = "Center TV View Here" };
            centerItem.Click += (_, _) => vm.CenterTvAtMapPoint(new Point(portal.Position.X, portal.Position.Y));

            menu.Items.Add(toggleOpen);
            menu.Items.Add(toggleLock);
            menu.Items.Add(toggleLight);
            menu.Items.Add(new Separator());
            menu.Items.Add(centerItem);
            OpenContextMenuAt(menu, anchorScreenPt);
            return;
        }

        if (HitTestDmPin(scene, mapPt, invZoom, hitMult) is { } pin)
        {
            vm.SelectedDmPin = pin;
            var inspectItem = new MenuItem { Header = $"Inspect Pin '{pin.Code}: {pin.Title}'" };
            inspectItem.Click += (_, _) => vm.IsRightInspectorExpanded = true;

            var revealItem = new MenuItem { Header = "Reveal Pin to Players on TV", IsCheckable = true, IsChecked = pin.RevealedToPlayers };
            revealItem.Click += (_, _) => vm.TogglePinRevealedToPlayers(pin);

            var centerItem = new MenuItem { Header = "Center TV View Here" };
            centerItem.Click += (_, _) => vm.CenterTvAtMapPoint(new Point(pin.MapX, pin.MapY));

            var delItem = new MenuItem { Header = "Delete DM Pin" };
            delItem.Click += (_, _) => vm.DeleteDmPin(pin);

            menu.Items.Add(inspectItem);
            menu.Items.Add(revealItem);
            menu.Items.Add(centerItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(delItem);
            OpenContextMenuAt(menu, anchorScreenPt);
            return;
        }

        if (HitTestToken(scene, mapPt, invZoom, hitMult) is { } tok)
        {
            vm.SelectedToken = tok;

            var visItem = new MenuItem { Header = "Visible to Players on TV", IsCheckable = true, IsChecked = tok.VisibleToPlayers };
            visItem.Click += (_, _) => tok.VisibleToPlayers = visItem.IsChecked;

            var presetSub = new MenuItem { Header = "Condition Preset" };
            foreach (var (key, label) in new[]
            {
                ("GlowOnly", "Glow Only (No Label)"),
                ("Concentrating", "Concentrating (Cyan)"),
                ("Bloodied", "Bloodied (Crimson)"),
                ("Blessed", "Blessed (Gold)"),
                ("Hexed", "Hexed / Hunter's Mark (Purple)"),
                ("Poisoned", "Poisoned (Emerald)"),
                ("Prone", "Prone (Amber)"),
                ("Aura10", "10ft Aura (Gold)"),
                ("Aura15", "15ft Spirit Aura (Aqua)")
            })
            {
                var sub = new MenuItem { Header = label };
                string captured = key;
                sub.Click += (_, _) => vm.ApplyConditionPreset(captured);
                presetSub.Items.Add(sub);
            }

            var centerItem = new MenuItem { Header = "Center TV View Here" };
            centerItem.Click += (_, _) => vm.CenterTvAtMapPoint(new Point(tok.MapX, tok.MapY));

            var delItem = new MenuItem { Header = "Delete Ring / Token", InputGestureText = "Del" };
            delItem.Click += (_, _) => vm.DeleteToken(tok);

            var clearAllItem = new MenuItem { Header = $"Clear All Rings & Tokens ({scene.Tokens.Count})" };
            clearAllItem.Click += (_, _) => vm.ClearAllTokens();

            menu.Items.Add(visItem);
            menu.Items.Add(presetSub);
            menu.Items.Add(centerItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(delItem);
            menu.Items.Add(clearAllItem);
            OpenContextMenuAt(menu, anchorScreenPt);
            return;
        }

        var hitAoe = HitTestAoeOrigin(scene, mapPt, invZoom, hitMult) ?? HitTestHoveredAoe(scene, mapPt, invZoom);
        if (hitAoe is not null)
        {
            vm.SelectedAoeTemplate = hitAoe;

            var visItem = new MenuItem { Header = "Visible to Players on TV", IsCheckable = true, IsChecked = hitAoe.VisibleToPlayers };
            visItem.Click += (_, _) => hitAoe.VisibleToPlayers = visItem.IsChecked;

            var centerItem = new MenuItem { Header = "Center TV View Here" };
            centerItem.Click += (_, _) => vm.CenterTvAtMapPoint(new Point(hitAoe.OriginX, hitAoe.OriginY));

            var delItem = new MenuItem { Header = $"Delete {hitAoe.Label}", InputGestureText = "Del" };
            delItem.Click += (_, _) => vm.DeleteAoe(hitAoe);

            var clearAllItem = new MenuItem { Header = $"Clear All Spell AoEs ({scene.AoeTemplates.Count})" };
            clearAllItem.Click += (_, _) => vm.ClearAllAoes();

            menu.Items.Add(visItem);
            menu.Items.Add(centerItem);
            menu.Items.Add(new Separator());
            menu.Items.Add(delItem);
            menu.Items.Add(clearAllItem);
            OpenContextMenuAt(menu, anchorScreenPt);
            return;
        }

        // Empty map canvas right-click / long-press menu
        var centerHere = new MenuItem { Header = "Center TV View Here", InputGestureText = "C" };
        centerHere.Click += (_, _) => vm.CenterTvAtMapPoint(mapPt);

        var pingHere = new MenuItem { Header = "Sonar Ping Here", InputGestureText = "Alt+Click" };
        pingHere.Click += (_, _) => { vm.TriggerPing(mapPt); SetAnimationLoop(true); };

        var fitItem = new MenuItem { Header = "Fit Map to DM View", InputGestureText = "F" };
        fitItem.Click += (_, _) => FitDmToCurrentScene();

        var revealAll = new MenuItem { Header = "Reveal All Fog" };
        revealAll.Click += (_, _) => vm.RevealAllFog();

        var hideAll = new MenuItem { Header = "Reset / Hide All Fog" };
        hideAll.Click += (_, _) => vm.HideAllFog();

        menu.Items.Add(centerHere);
        menu.Items.Add(pingHere);
        menu.Items.Add(fitItem);
        menu.Items.Add(new Separator());

        if (scene.IsDcvttScene && scene.DmActiveFloor is { Walls.Count: > 0 })
        {
            var revealRoom = new MenuItem { Header = "🪣 Reveal Enclosed Room Here" };
            revealRoom.Click += (_, _) => vm.RevealOrHideEnclosedRoomAt(scene, mapPt, FogPaintOperation.Reveal);

            var hideRoom = new MenuItem { Header = "🌑 Hide Enclosed Room Here" };
            hideRoom.Click += (_, _) => vm.RevealOrHideEnclosedRoomAt(scene, mapPt, FogPaintOperation.Hide);

            var revealOutside = new MenuItem { Header = "🌤 Reveal Outside (Keep Closed Rooms Fogged)" };
            revealOutside.Click += (_, _) => vm.RevealExteriorFog();

            menu.Items.Add(revealRoom);
            menu.Items.Add(hideRoom);
            menu.Items.Add(revealOutside);
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(revealAll);
        menu.Items.Add(hideAll);
        OpenContextMenuAt(menu, anchorScreenPt);
    }

    #endregion
}
