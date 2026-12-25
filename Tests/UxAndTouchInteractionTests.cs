using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiceChaosDisplay.Controls;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;
using DiceChaosDisplay.Views;
using SkiaSharp;
using Xunit;

namespace DiceChaosDisplay.Tests;

[Collection("WpfUi")]
public sealed class UxAndTouchInteractionTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(90.0)]
    [InlineData(180.0)]
    [InlineData(270.0)]
    public void ViewportMath_ApplyTouchManipulation_PinchAndPan_PreservesAnchorAcrossAllRotations(double rotationDeg)
    {
        var vp = new Size(1280, 800);
        var startCam = new CameraState(1400, 900, 0.85, rotationDeg);
        Point prevMid = new(520, 340);
        Point currMid = new(610, 405); // Simultaneous 2-finger drag +90,+65 DIPs
        double scaleRatio = 1.35;      // Simultaneous 1.35x pinch out

        Point expectedAnchorMap = ViewportMath.ScreenToMap(prevMid, startCam, vp);
        CameraState nextCam = ViewportMath.ApplyTouchManipulation(startCam, vp, prevMid, currMid, scaleRatio);

        Assert.Equal(startCam.Zoom * scaleRatio, nextCam.Zoom, 4);
        Assert.Equal(rotationDeg, nextCam.RotationDegrees, 4);

        // The exact map point that started under prevMid MUST land directly under currMid!
        Point actualAnchorScreenAfter = ViewportMath.MapToScreen(expectedAnchorMap, nextCam, vp);
        Assert.Equal(currMid.X, actualAnchorScreenAfter.X, 2);
        Assert.Equal(currMid.Y, actualAnchorScreenAfter.Y, 2);
    }

    [Fact]
    public void TouchGestureProcessor_TwoFingerPinchPan_CancelsStaggeredSingleStroke_AndSuppressesUntilAllLift()
    {
        var proc = new TouchGestureProcessor();
        DateTime t0 = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

        // Finger 1 touches down -> starts single-touch & long-press eligibility
        var d1 = proc.OnTouchDown(1, new Point(200, 200), t0);
        Assert.False(d1.EnteredMultiTouch);
        Assert.False(d1.ShouldCancelRecentSingleStroke);
        Assert.True(d1.StartLongPressTimer);
        Assert.False(proc.IsSuppressingPointerTool);

        // Finger 2 touches down 60ms later -> enters multi-touch AND flags staggered stroke cancellation!
        var d2 = proc.OnTouchDown(2, new Point(300, 200), t0.AddMilliseconds(60));
        Assert.True(d2.EnteredMultiTouch);
        Assert.True(d2.ShouldCancelRecentSingleStroke);
        Assert.True(proc.IsMultiTouchActive);
        Assert.True(proc.IsSuppressingPointerTool);

        // Spread finger 2 to (400, 200): span doubles from 100 -> 200, midpoint shifts from (250,200) -> (300,200)
        var move = proc.OnTouchMove(2, new Point(400, 200));
        Assert.True(move.HasManipulationDelta);
        Assert.Equal(250.0, move.PrevMidpoint.X, 2);
        Assert.Equal(300.0, move.CurrMidpoint.X, 2);
        Assert.Equal(2.0, move.ScaleRatio, 3);

        // Lift finger 2 while finger 1 is still down -> MUST KEEP suppressing pointer tool so lifting 1 finger never smears fog!
        proc.OnTouchUpOrLeave(2);
        Assert.False(proc.IsMultiTouchActive);
        Assert.True(proc.IsSuppressingPointerTool);
        Assert.Equal(1, proc.ActiveTouchCount);

        // Lift final finger -> suppression clears cleanly for next 1-finger action
        proc.OnTouchUpOrLeave(1);
        Assert.Equal(0, proc.ActiveTouchCount);
        Assert.False(proc.IsSuppressingPointerTool);

        // Verify intentional stroke (>220ms) followed by 2nd finger enters multi-touch WITHOUT flagging rollback!
        proc.OnTouchDown(3, new Point(100, 100), t0);
        var lateSecond = proc.OnTouchDown(4, new Point(220, 100), t0.AddMilliseconds(450));
        Assert.True(lateSecond.EnteredMultiTouch);
        Assert.False(lateSecond.ShouldCancelRecentSingleStroke);
        proc.OnTouchUpOrLeave(3);
        proc.OnTouchUpOrLeave(4);
        Assert.False(proc.IsSuppressingPointerTool);
    }

    [Fact]
    public void TouchGestureProcessor_LongPress_TriggersOnlyWhenStationary_AndCancelsOnMove()
    {
        var proc = new TouchGestureProcessor();
        DateTime t0 = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

        // 1. Stationary finger held 500ms triggers long-press cleanly
        proc.OnTouchDown(10, new Point(400, 300), t0);
        Assert.Null(proc.TryTriggerLongPress(t0.AddMilliseconds(250))); // Too early
        proc.OnTouchMove(10, new Point(405, 303)); // Within 12 DIP jitter tolerance
        Point? triggerPt = proc.TryTriggerLongPress(t0.AddMilliseconds(500));
        Assert.NotNull(triggerPt);
        Assert.Equal(405.0, triggerPt!.Value.X, 2);
        Assert.True(proc.LongPressTriggered);
        Assert.True(proc.IsSuppressingPointerTool);
        Assert.Null(proc.TryTriggerLongPress(t0.AddMilliseconds(700))); // Never fires twice!

        proc.OnTouchUpOrLeave(10);
        Assert.False(proc.IsSuppressingPointerTool);

        // 2. Dragging > 12 DIPs cancels long-press immediately
        proc.OnTouchDown(11, new Point(400, 300), t0);
        var drag = proc.OnTouchMove(11, new Point(430, 300));
        Assert.True(drag.CancelLongPress);
        Assert.Null(proc.TryTriggerLongPress(t0.AddMilliseconds(600)));
    }

    [Fact]
    public void TouchThemeService_AndWindows_ToggleDensityTokensCleanlyAndVerifyMenuStructure()
    {
        RunOnSta(() =>
        {
            var dict = new ResourceDictionary();
            TouchThemeService.ApplyTouchDensity(dict, isTouchMode: false);
            Assert.Equal(28.0, (double)dict[TouchThemeService.ControlMinHeightKey]);
            Assert.Equal(15.0, (double)dict[TouchThemeService.SliderThumbSizeKey]);
            Assert.Equal(70.0, (double)dict[TouchThemeService.ToolRailWidthKey]);
            Assert.Equal(24.0, (double)dict[TouchThemeService.SwatchSizeKey]);

            TouchThemeService.ApplyTouchDensity(dict, isTouchMode: true);
            Assert.Equal(40.0, (double)dict[TouchThemeService.ControlMinHeightKey]);
            Assert.Equal(26.0, (double)dict[TouchThemeService.SliderThumbSizeKey]);
            Assert.Equal(84.0, (double)dict[TouchThemeService.ToolRailWidthKey]);
            Assert.Equal(34.0, (double)dict[TouchThemeService.SwatchSizeKey]);
            Assert.Equal(16.0, (double)dict[TouchThemeService.ScrollBarSizeKey]);

            // Instantiate MainWindow + ShortcutsWindow and verify clean Menu hierarchy (Clear Layer & Map Overlays submenus!)
            if (Application.Current is null)
            {
                var app = new App();
                app.InitializeComponent();
            }

            var win = new MainWindow();
            var vm = (MainViewModel)win.DataContext;
            try
            {
                var clearLayerMenu = win.FindName("ClearLayerMenu") as MenuItem;
                var mapOverlaysMenu = win.FindName("MapOverlaysMenu") as MenuItem;
                var helpMenu = win.FindName("HelpMenu") as MenuItem;
                var mainMenu = win.FindName("MainMenuBar") as Menu;

                Assert.NotNull(clearLayerMenu);
                Assert.True(clearLayerMenu!.Items.Count >= 5);
                Assert.NotNull(mapOverlaysMenu);
                Assert.True(mapOverlaysMenu!.Items.Count >= 8);
                Assert.NotNull(helpMenu);
                Assert.Contains(
                    helpMenu!.Items.OfType<MenuItem>(),
                    item => (item.Header?.ToString() ?? string.Empty).Contains("Performance Tips", StringComparison.OrdinalIgnoreCase));
                Assert.NotNull(mainMenu);
                Assert.Equal(6, mainMenu!.Items.Count); // File, Edit, View, Scenes, TV, Help

                // Toggle Touch Mode cleanly without persisting over user settings
                vm.SetTouchMode(true, persist: false);
                Assert.True(vm.IsTouchMode);
                vm.SetTouchMode(false, persist: false);
                Assert.False(vm.IsTouchMode);

                var shortcutsWin = new ShortcutsWindow();
                Assert.Contains("Touch", shortcutsWin.Title);
                // Verify consistent "Dice Chaos Display" branding (zero legacy "DM Studio" strings!)
                Assert.Contains("Dice Chaos Display", vm.WindowTitle);
                Assert.DoesNotContain("DM Studio", vm.WindowTitle, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Dice Chaos Display", vm.PlayerPreviewWindowTitle);
                Assert.DoesNotContain("DM Studio", vm.PlayerPreviewWindowTitle, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Dice Chaos Display", shortcutsWin.Title);
                Assert.DoesNotContain("DM Studio", shortcutsWin.Title, StringComparison.OrdinalIgnoreCase);
                Assert.NotNull(shortcutsWin.FindName("PerformanceTipsCard"));

                shortcutsWin.Close();

                // Verify Help -> Performance Tips constructor variant instantiates & closes cleanly
                var perfHelpWin = new ShortcutsWindow(focusPerformanceTips: true);
                Assert.NotNull(perfHelpWin.FindName("PerformanceTipsCard"));
                Assert.NotNull(perfHelpWin.FindName("ContentScrollViewer"));
                perfHelpWin.Close();

                // Verify dark-themed Save-on-Exit / Website prompt dialog instantiates cleanly in all modes
                var savePrompt = new CampaignPromptDialog(
                    "Confirm Exit",
                    "Save changes to 'Test Campaign' before exiting?",
                    "You have unsaved campaign changes.",
                    showSaveOption: true);
                Assert.Equal(CampaignPromptChoice.Cancel, savePrompt.Choice);
                Assert.True(savePrompt.IsSaveOptionVisible);
                savePrompt.Close();

                var cleanExitPrompt = new CampaignPromptDialog(
                    "Confirm Exit",
                    "Exit Dice Chaos Display?",
                    "Are you sure you want to exit Dice Chaos Display?",
                    showSaveOption: false,
                    discardButtonLabel: "Exit Dice Chaos Display");
                Assert.Equal(CampaignPromptChoice.Cancel, cleanExitPrompt.Choice);
                Assert.False(cleanExitPrompt.IsSaveOptionVisible);
                cleanExitPrompt.Close();

                var webPrompt = new CampaignPromptDialog(
                    "Visit Dice Chaos",
                    "Open dicechaos.com in your browser?",
                    "This will open https://dicechaos.com in your default web browser.",
                    showSaveOption: false,
                    discardButtonLabel: "🌐 Open Website",
                    usePositivePrimaryStyle: true);
                Assert.Equal(CampaignPromptChoice.Cancel, webPrompt.Choice);
                Assert.False(webPrompt.IsSaveOptionVisible);
                webPrompt.Close();
            }
            finally
            {
                win.ClosePlayerWindow();
                vm.Dispose();
            }
        });
    }

    [Fact]
    public void MainViewModel_PolygonDraftState_AoeRotateButtons_FocusAmbient_AndFloorStepping()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"DiceChaosTouchTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string dcvttPath = CreateTwoFloorBundle(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;

                // 1. Polygon Draft touch state & labels
                vm.ActiveTool = DmToolMode.RoomPrep;
                Assert.False(vm.HasPolygonDraft);
                vm.UpdatePolygonDraftCount(2);
                Assert.True(vm.HasPolygonDraft);
                Assert.False(vm.CanFinishPolygonDraft);
                vm.UpdatePolygonDraftCount(4);
                Assert.True(vm.CanFinishPolygonDraft);
                Assert.Contains("Save Room (4 pts)", vm.PolygonDraftFinishLabel);

                vm.ActiveTool = DmToolMode.FogPolygon;
                Assert.Contains("Apply Fog (4 pts)", vm.PolygonDraftFinishLabel);
                vm.UpdatePolygonDraftCount(0);
                Assert.False(vm.HasPolygonDraft);

                // 2. Touch AoE Rotate -15° / +15° with Undo/Redo
                var aoe = vm.PlaceNewAoeAt(new Point(400, 400));
                vm.SelectedAoeTemplate = aoe;
                double initialDeg = aoe.DirectionDegrees;
                vm.RotateSelectedAoeBy(15.0);
                Assert.Equal(initialDeg + 15.0, aoe.DirectionDegrees, 1);
                vm.Undo();
                Assert.Equal(initialDeg, aoe.DirectionDegrees, 1);
                vm.Redo();
                Assert.Equal(initialDeg + 15.0, aoe.DirectionDegrees, 1);

                // 3. Touch Brush Radius Nudge
                double startRadius = vm.FogBrushRadius;
                vm.NudgeFogBrushRadius(1.22);
                Assert.True(vm.FogBrushRadius > startRadius);

                // 4. Top-Right Ambient ComboBox only shows in Focus Mode (when Right Inspector is collapsed)
                scene.IsDynamicLightingEnabled = true;
                vm.IsRightInspectorExpanded = true;
                Assert.False(vm.IsAmbientTopRightVisible);
                vm.IsRightInspectorExpanded = false;
                Assert.True(vm.IsAmbientTopRightVisible);

                // 5. Floor stepping (PageUp / PageDown)
                Assert.Equal("1F", scene.DmActiveFloor!.ShortCode);
                await vm.StepActiveFloorAsync(+1);
                Assert.Equal("2F", scene.DmActiveFloor!.ShortCode);
                await vm.StepActiveFloorAsync(-1);
                Assert.Equal("1F", scene.DmActiveFloor!.ShortCode);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void MapViewportControl_RenderWithDmFogHatch_NeverFreezesWriteableBitmaps_AndFogAndDoorsRemainMutable()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"DiceChaosRenderFreeze_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string dcvttPath = CreateTwoFloorBundle(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;
                var floor1 = scene.DmActiveFloor!;

                var dmViewport = new MapViewportControl
                {
                    ViewModel = vm,
                    IsDmView = true,
                    Width = 800,
                    Height = 600
                };
                dmViewport.Measure(new Size(800, 600));
                dmViewport.Arrange(new Rect(0, 0, 800, 600));

                // 1. Render DM viewport with manual Fog + DM hatch overlay
                var rtb = new RenderTargetBitmap(800, 600, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dmViewport);

                // FogBitmap MUST remain unfrozen so subsequent brush strokes / Reveal All / Undo never crash!
                Assert.False(scene.FogEngine!.FogBitmap.IsFrozen);
                scene.FogEngine.BeginBrushStroke(new Point(200, 200), 60, FogPaintOperation.Reveal, 0.25);
                scene.FogEngine.EndBrushStroke();
                vm.RevealAllFog();
                Assert.False(scene.FogEngine.IsCompletelyHidden);

                // 2. Render DM viewport with Dynamic LoS Fog + DM hatch overlay
                scene.UseDynamicLosFog = true;
                scene.IsDynamicLightingEnabled = true;
                rtb.Render(dmViewport);

                Assert.NotNull(floor1.LightingEngine);
                Assert.False(floor1.LightingEngine!.DynamicLosFogBitmap.IsFrozen);
                Assert.False(floor1.LightingEngine.LightmapBitmap.IsFrozen);

                // Subsequent lighting/LoS update MUST succeed without InvalidOperationException!
                floor1.NotifyPortalGeometryChanged();
                floor1.LightingEngine.EnsureUpdated(
                    floor1.Id,
                    floor1.PortalStateVersion,
                    floor1.Walls,
                    floor1.Portals,
                    floor1.Lights,
                    scene.GetEffectiveLightingParams(),
                    renderDynamicLosFog: true);

                dmViewport.DetachViewModel();
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void PlayerWindow_OpenCloseCycle_DetachesTvViewport_AndAllowsGcCollection()
    {
        RunOnSta(() =>
        {
            if (Application.Current is null)
            {
                var app = new App();
                app.InitializeComponent();
            }

            using var vm = new MainViewModel();
            int baselineSubscribers = GetRepaintSubscriberCount(vm);

            var refs = new List<(WeakReference<PlayerWindow> WindowRef, WeakReference<MapViewportControl> ViewportRef)>();
            for (int i = 0; i < 3; i++)
            {
                refs.Add(OpenAndClosePlayerWindowInIsolatedFrame(vm));
                // Immediately after closing, TvViewport MUST have unsubscribed from MainViewModel!
                Assert.Equal(baselineSubscribers, GetRepaintSubscriberCount(vm));
            }

            // Pump dispatcher + collect garbage: closed PlayerWindow and TvViewport must be GC-eligible
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            for (int g = 0; g < 4; g++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }

            foreach (var (winRef, vpRef) in refs)
            {
                Assert.False(winRef.TryGetTarget(out _), "Closed PlayerWindow remained strongly rooted after GC.");
                Assert.False(vpRef.TryGetTarget(out _), "Closed PlayerWindow's MapViewportControl remained strongly rooted after GC.");
            }
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<PlayerWindow>, WeakReference<MapViewportControl>) OpenAndClosePlayerWindowInIsolatedFrame(MainViewModel vm)
    {
        var pw = new PlayerWindow(vm)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            ShowInTaskbar = false,
            Left = -20000,
            Top = -20000,
            Width = 320,
            Height = 180
        };
        var tvViewport = (MapViewportControl)pw.FindName("TvViewport");
        Assert.NotNull(tvViewport);

        pw.Show();
        Assert.True(GetRepaintSubscriberCount(vm) >= 1);
        pw.Close();

        return (new WeakReference<PlayerWindow>(pw), new WeakReference<MapViewportControl>(tvViewport));
    }

    private static int GetRepaintSubscriberCount(MainViewModel vm)
    {
        var field = typeof(MainViewModel).GetField(
            nameof(MainViewModel.ViewportRepaintRequested),
            BindingFlags.Instance | BindingFlags.NonPublic);
        var del = field?.GetValue(vm) as Delegate;
        return del?.GetInvocationList().Length ?? 0;
    }

    [Fact]
    public void MapViewportControl_RulerDrag_ReleasesMouseCaptureOnMouseUp_AndOnLostCapture()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"DiceChaosRulerTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string dcvttPath = CreateTwoFloorBundle(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                vm.ActiveTool = DmToolMode.Ruler;

                var dmViewport = new MapViewportControl
                {
                    ViewModel = vm,
                    IsDmView = true,
                    Width = 800,
                    Height = 600
                };
                dmViewport.Measure(new Size(800, 600));
                dmViewport.Arrange(new Rect(0, 0, 800, 600));

                // 1. Start Ruler drag via Left MouseDown
                var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseDownEvent,
                    Source = dmViewport
                };
                dmViewport.RaiseEvent(down);
                Assert.True(vm.IsRulerActive);

                // Simulate dragged endpoint (> 2px) and release left mouse button
                vm.RulerEndMapPt = new Point(vm.RulerStartMapPt.X + 200, vm.RulerStartMapPt.Y + 120);
                var up = new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseUpEvent,
                    Source = dmViewport
                };
                dmViewport.RaiseEvent(up);

                // Capture MUST be released while measured line remains pinned on screen
                Assert.False(dmViewport.IsMouseCaptured);
                Assert.True(vm.IsRulerActive);

                // 2. Single tap without dragging (< 2px) clears the pinned ruler cleanly & releases capture
                dmViewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 2, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseDownEvent,
                    Source = dmViewport
                });
                dmViewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 3, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseUpEvent,
                    Source = dmViewport
                });
                Assert.False(dmViewport.IsMouseCaptured);
                Assert.False(vm.IsRulerActive);

                // 3. External LostMouseCapture during an active Ruler drag resets drag state cleanly
                dmViewport.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 4, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseDownEvent,
                    Source = dmViewport
                });
                Assert.True(vm.IsRulerActive);
                dmViewport.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 5)
                {
                    RoutedEvent = UIElement.LostMouseCaptureEvent,
                    Source = dmViewport
                });
                // Subsequent MouseUp must not throw or leave capture stuck
                Assert.False(dmViewport.IsMouseCaptured);

                dmViewport.DetachViewModel();
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void MediumHardening_WallCacheSceneKeyIsolation_AndDiagonalInchesSingleFire()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"DiceChaosMediumUx_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1. Two distinct .dcvtt scenes sharing IDENTICAL floor ID ("lv-1f") and wall count (1)
                string bundleA = CreateSingleWallBundle(tempDir, "SceneA.dcvtt", "doc-a", wallX: 2);
                string bundleB = CreateSingleWallBundle(tempDir, "SceneB.dcvtt", "doc-b", wallX: 7);

                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([bundleA, bundleB]);
                Assert.Equal(2, vm.Scenes.Count);

                var dmViewport = new MapViewportControl
                {
                    ViewModel = vm,
                    IsDmView = true,
                    Width = 640,
                    Height = 480
                };
                dmViewport.Measure(new Size(640, 480));
                dmViewport.Arrange(new Rect(0, 0, 640, 480));
                var rtb = new RenderTargetBitmap(640, 480, 96, 96, PixelFormats.Pbgra32);

                // Render Scene A
                await vm.SelectAndStageSceneAsync(vm.Scenes[0]);
                rtb.Render(dmViewport);
                var wallSceneField = typeof(MapViewportControl).GetField("_cachedWallSceneId", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Assert.Equal(vm.Scenes[0].Id, (Guid)wallSceneField.GetValue(dmViewport)!);

                // Switch to Scene B (same floor ID "lv-1f" & wall count 1) -> cache MUST rebuild for Scene B!
                await vm.SelectAndStageSceneAsync(vm.Scenes[1]);
                dmViewport.InvalidateVisual();
                dmViewport.UpdateLayout();
                rtb.Render(dmViewport);
                Assert.Equal(vm.Scenes[1].Id, (Guid)wallSceneField.GetValue(dmViewport)!);

                dmViewport.DetachViewModel();

                // 2. DiagonalInches reset of ManualPhysicalPpi MUST fire ViewportRepaintRequested ONCE (no double-fire!)
                vm.SuppressUserSettingsPersistence = true;
                double origDiag = vm.TvProfile.DiagonalInches;
                double origPpi = vm.TvProfile.ManualPhysicalPpi;
                try
                {
                    vm.TvProfile.ManualPhysicalPpi = 95.0;
                    int repaintCalls = 0;
                    vm.ViewportRepaintRequested += (_, _) => repaintCalls++;
                    vm.TvProfile.DiagonalInches = origDiag == 65.0 ? 55.0 : 65.0;
                    Assert.Equal(0.0, vm.TvProfile.ManualPhysicalPpi);
                    Assert.Equal(1, repaintCalls);
                }
                finally
                {
                    vm.TvProfile.DiagonalInches = origDiag;
                    vm.TvProfile.ManualPhysicalPpi = origPpi;
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void LowPolish_PlayerWindowBlackoutCoversHandout_TwoFloorSchemaKind_AndZeroSettingsJsonPollution()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"DiceChaosLowUx_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string settingsPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DiceChaosDisplay",
                    "settings.json");
                bool existedBefore = File.Exists(settingsPath);
                byte[]? bytesBefore = existedBefore ? File.ReadAllBytes(settingsPath) : null;
                DateTime? writeUtcBefore = existedBefore ? File.GetLastWriteTimeUtc(settingsPath) : null;

                // 1. PlayerWindow Z-order: BlackoutSplashOverlay MUST render above HandoutPresenterOverlay
                using var vm = new MainViewModel { SuppressUserSettingsPersistence = true };
                var pw = new PlayerWindow(vm);
                try
                {
                    var handoutGrid = Assert.IsType<System.Windows.Controls.Grid>(pw.FindName("HandoutPresenterOverlay"));
                    var blackoutGrid = Assert.IsType<System.Windows.Controls.Grid>(pw.FindName("BlackoutSplashOverlay"));
                    var overlayParent = Assert.IsType<System.Windows.Controls.Grid>(handoutGrid.Parent);
                    Assert.Same(overlayParent, blackoutGrid.Parent);
                    Assert.True(
                        overlayParent.Children.IndexOf(blackoutGrid) > overlayParent.Children.IndexOf(handoutGrid),
                        "BlackoutSplashOverlay must sit above HandoutPresenterOverlay so pressing B hides handouts too.");
                }
                finally
                {
                    pw.Close();
                }

                // 2. Two-floor synthetic fixture uses valid .dcvtt v1.0.0 kind/defaultVisible schema keys
                string dcvttPath = CreateTwoFloorBundle(tempDir);
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;
                var f2 = scene.Floors.Single(f => f.ShortCode == "2F");
                Assert.Equal("upper", f2.Kind);
                await scene.SelectFloorAsync(f2.Id);
                Assert.Equal(["1F", "2F"], scene.GetCompositeStackForView(isDmView: true).Select(f => f.Floor.ShortCode));

                // 3. Test-safe setters + recordRecent:false MUST leave real settings.json 100% untouched
                vm.SetIncludePrereleaseUpdates(!vm.IncludePrereleaseUpdates, persist: false);
                vm.SetCheckForUpdatesOnStartup(!vm.CheckForUpdatesOnStartup, persist: false);
                vm.TvProfile.DiagonalInches = vm.TvProfile.DiagonalInches == 55.0 ? 65.0 : 55.0;
                string campPath = Path.Combine(tempDir, "clean_settings_check.dicechaos");
                await vm.SaveCampaignAsync(campPath, recordRecent: false);
                await vm.LoadCampaignAsync(campPath, recordRecent: false);

                Assert.Equal(existedBefore, File.Exists(settingsPath));
                if (existedBefore)
                {
                    Assert.Equal(writeUtcBefore, File.GetLastWriteTimeUtc(settingsPath));
                    Assert.Equal(bytesBefore, File.ReadAllBytes(settingsPath));
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }

    private static string CreateSingleWallBundle(string dir, string fileName, string docId, double wallX)
    {
        string path = Path.Combine(dir, fileName);
        string manifest = $$"""
        {
          "format": "dcvtt",
          "schemaVersion": "1.0.0",
          "generator": { "app": "QA", "version": "1.0.0", "exportedAt": "2026-12-25T00:00:00Z" },
          "id": "{{docId}}",
          "mode": "battlemap",
          "title": "{{docId}}",
          "thumbnail": "thumb.webp",
          "plateMode": "separate",
          "imageFormat": "webp",
          "canvas": {
            "widthCells": 10, "heightCells": 10, "pixelsPerCell": 80, "pixelWidth": 800, "pixelHeight": 800,
            "cellScaleValue": 5, "cellScaleUnit": "ft",
            "grid": { "type": "square", "baked": false, "colorHex": "#FFFFFF", "opacity": 0.2 }
          },
          "lighting": { "enabled": false, "activePresetId": "", "ambientColorHex": "#FFFFFF", "ambientIntensity": 1.0, "shadowSoftness": 0.5, "presets": [] },
          "activeLevelId": "lv-1f",
          "levels": [
            {
              "id": "lv-1f", "order": 0, "shortCode": "1F", "name": "Ground", "kind": "ground",
              "elevationFt": 0, "elevationTopFt": 12, "isTransparent": false, "defaultVisible": true,
              "images": { "player": "levels/1f.webp" },
              "vtt": {
                "walls": [
                  { "a": { "x": {{wallX}}, "y": 1 }, "b": { "x": {{wallX}}, "y": 9 }, "blocksLight": true, "blocksMove": true, "source": "wall" }
                ],
                "portals": [],
                "lights": []
              }
            }
          ]
        }
        """;

        byte[] imgBytes;
        using (var bmp = new SKBitmap(800, 800))
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.DarkSlateGray);
            using var img = SKImage.FromBitmap(bmp);
            using var enc = img.Encode(SKEncodedImageFormat.Webp, 80);
            imgBytes = enc.ToArray();
        }

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open(), Encoding.UTF8)) w.Write(manifest);
        foreach (string entryName in new[] { "thumb.webp", "levels/1f.webp" })
        {
            using var s = zip.CreateEntry(entryName, CompressionLevel.NoCompression).Open();
            s.Write(imgBytes, 0, imgBytes.Length);
        }
        return path;
    }

    private static string CreateTwoFloorBundle(string dir)
    {
        string path = Path.Combine(dir, "TouchTwoFloor.dcvtt");
        string manifest = """
        {
          "format": "dcvtt",
          "schemaVersion": "1.0.0",
          "generator": { "app": "Dice Chaos Compass", "version": "1.0.0", "exportedAt": "2026-12-12T00:00:00Z" },
          "id": "touch-test-1",
          "mode": "battlemap",
          "title": "Touch Tower",
          "thumbnail": "thumb.webp",
          "plateMode": "separate",
          "imageFormat": "webp",
          "canvas": {
            "widthCells": 10,
            "heightCells": 10,
            "pixelsPerCell": 80,
            "pixelWidth": 800,
            "pixelHeight": 800,
            "cellScaleValue": 5,
            "cellScaleUnit": "ft",
            "grid": { "type": "square", "baked": false, "colorHex": "#ffffff", "opacity": 0.25 }
          },
          "activeLevelId": "lv-1f",
          "levels": [
            {
              "id": "lv-1f",
              "name": "Ground Floor",
              "shortCode": "1F",
              "order": 0,
              "kind": "ground",
              "elevationFt": 0,
              "defaultVisible": true,
              "isTransparent": false,
              "images": { "player": "levels/00_1f/player.webp" },
              "vtt": { "walls": [], "portals": [], "lights": [] },
              "dmNotes": []
            },
            {
              "id": "lv-2f",
              "name": "Upper Floor",
              "shortCode": "2F",
              "order": 1,
              "kind": "upper",
              "elevationFt": 12,
              "defaultVisible": true,
              "isTransparent": true,
              "images": { "player": "levels/01_2f/player.webp" },
              "vtt": { "walls": [], "portals": [], "lights": [] },
              "dmNotes": []
            }
          ],
          "lighting": {
            "ambientColorHex": "#162038",
            "ambientIntensity": 0.45,
            "shadowSoftness": 0.5,
            "activePresetId": "night",
            "presets": [
              { "id": "night", "name": "Midnight Noir", "ambientColorHex": "#101830", "ambientIntensity": 0.35 }
            ]
          }
        }
        """;

        byte[] imgBytes;
        using (var bmp = new SKBitmap(800, 800))
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.DarkSlateGray);
            using var img = SKImage.FromBitmap(bmp);
            using var enc = img.Encode(SKEncodedImageFormat.Webp, 80);
            imgBytes = enc.ToArray();
        }

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var mf = zip.CreateEntry("manifest.json");
        using (var w = new StreamWriter(mf.Open(), Encoding.UTF8)) w.Write(manifest);

        foreach (string entryName in new[] { "thumb.webp", "levels/00_1f/player.webp", "levels/01_2f/player.webp" })
        {
            var e = zip.CreateEntry(entryName, CompressionLevel.NoCompression);
            using var s = e.Open();
            s.Write(imgBytes, 0, imgBytes.Length);
        }

        return path;
    }

    private static void RunOnSta(Action action)
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { caught = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (caught is not null) throw new AggregateException(caught);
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
