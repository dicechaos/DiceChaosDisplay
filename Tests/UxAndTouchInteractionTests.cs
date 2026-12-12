using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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
                var mainMenu = win.FindName("MainMenuBar") as Menu;

                Assert.NotNull(clearLayerMenu);
                Assert.True(clearLayerMenu!.Items.Count >= 5);
                Assert.NotNull(mapOverlaysMenu);
                Assert.True(mapOverlaysMenu!.Items.Count >= 8);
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

                shortcutsWin.Close();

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
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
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
              "category": "ground",
              "elevationFt": 0,
              "visible": true,
              "isTransparent": false,
              "images": { "player": "levels/00_1f/player.webp" },
              "vtt": { "walls": [], "portals": [], "lights": [] }
            },
            {
              "id": "lv-2f",
              "name": "Upper Floor",
              "shortCode": "2F",
              "order": 1,
              "category": "upper",
              "elevationFt": 12,
              "visible": true,
              "isTransparent": true,
              "images": { "player": "levels/01_2f/player.webp" },
              "vtt": { "walls": [], "portals": [], "lights": [] }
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
          },
          "dmNotes": []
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
