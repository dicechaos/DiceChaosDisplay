using System.IO;
using System.Windows;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace DiceChaosDisplay.Tests;

[Collection("WpfUi")]
public sealed class PerformanceOptimizationTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceOptimizationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void PerformanceProfileService_HardwareAutoDetect_DisplayAware4kCap_AndSlowOrStaticFlicker()
    {
        // Older 8GB i3/i5 integrated-GPU laptop -> Auto recommends Eco
        long eightGb = 8L * 1024 * 1024 * 1024;
        long sixteenGb = 16L * 1024 * 1024 * 1024;
        Assert.True(PerformanceProfileService.ShouldRecommendEcoMode(eightGb, 4, 2));
        Assert.True(PerformanceProfileService.ShouldRecommendEcoMode(eightGb, 8, 2));
        Assert.True(PerformanceProfileService.ShouldRecommendEcoMode(sixteenGb, 12, 1)); // Low WPF Tier
        Assert.False(PerformanceProfileService.ShouldRecommendEcoMode(sixteenGb, 12, 2)); // 16GB i7-1355U -> Balanced

        // Eco with slow flicker vs Static Lights
        var ecoSlow = PerformanceProfileService.BuildBudget(PerformanceMode.LowPowerEco, staticLightsEnabled: false);
        Assert.True(ecoSlow.IsEcoEffective);
        Assert.True(ecoSlow.EnableFlickerAnimation);
        Assert.Equal(180, ecoSlow.FlickerIntervalMs); // Gentle ~5.5 FPS pulse
        Assert.False(ecoSlow.UseDmFogHatchOpacityMask);
        Assert.Equal(0, ecoSlow.MaxExtraCachedFloors);
        Assert.False(ecoSlow.EnableAdjacentFloorPrefetch);

        // Display-aware resolution cap: 4K TV maintains native 4K; 1080p TV caps at 2048px!
        Assert.Equal(3840, ecoSlow.ResolveMaxPlateDimension(3840, 2160));
        Assert.Equal(2048, ecoSlow.ResolveMaxPlateDimension(1920, 1080));
        Assert.Equal(2560, ecoSlow.ResolveMaxPlateDimension(2560, 1440));

        // Static lights toggle disables flicker cleanly in both Eco and Balanced
        var ecoStatic = PerformanceProfileService.BuildBudget(PerformanceMode.LowPowerEco, staticLightsEnabled: true);
        Assert.False(ecoStatic.EnableFlickerAnimation);
        var balStatic = PerformanceProfileService.BuildBudget(PerformanceMode.Balanced, staticLightsEnabled: true);
        Assert.False(balStatic.EnableFlickerAnimation);
        Assert.Equal(0, balStatic.ResolveMaxPlateDimension(1920, 1080)); // Balanced unlimited
    }

    [Fact]
    public async Task MapAssetService_TransparentTileCulling_AndDisplayAwareResolutionCap_PreserveLogicalCoords()
    {
        // Build a 3845x2163 transparent plate with artwork ONLY in top-left quadrant (3 of 4 tiles empty alpha=0!)
        byte[] sparse4kWebp;
        using (var bmp = new SKBitmap(3845, 2163, SKColorType.Bgra8888, SKAlphaType.Premul))
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = new SKColor(180, 120, 60, 255) };
            canvas.DrawRect(SKRect.Create(100, 100, 900, 800), paint);
            using var img = SKImage.FromBitmap(bmp);
            using var data = img.Encode(SKEncodedImageFormat.Webp, 90);
            sparse4kWebp = data.ToArray();
        }

        // 1. Native 4K TV (maxPlateDimension=3840): keeps native 4K (within 64px margin!) AND culls 3 empty tiles!
        var asset4k = await MapAssetService.LoadFromBytesAsync(sparse4kWebp, maxPlateDimension: 3840);
        Assert.Equal(3845, asset4k.PixelWidth);
        Assert.Equal(2163, asset4k.PixelHeight);
        Assert.False(asset4k.IsResolutionCapped);
        Assert.True(asset4k.UsesTiledHighRes);
        Assert.Equal(3, asset4k.CulledEmptyTileCount);
        Assert.Single(asset4k.HighResTiles);

        // 2. 1080p TV in Eco mode (maxPlateDimension=2048): downscales texture cleanly while preserving logical 3845x2163 coords!
        var asset1080p = await MapAssetService.LoadFromBytesAsync(sparse4kWebp, maxPlateDimension: 2048);
        Assert.Equal(3845, asset1080p.PixelWidth);
        Assert.Equal(2163, asset1080p.PixelHeight);
        Assert.True(asset1080p.IsResolutionCapped);
        Assert.False(asset1080p.UsesTiledHighRes);
        Assert.True(asset1080p.OverviewBitmap.PixelWidth <= 2048);
    }

    [Fact]
    public void RepaintIsolation_DmOnlyActions_NeverInvalidatePlayerTvViewport()
    {
        RunOnStaAsync(() =>
        {
            using var vm = new MainViewModel();
            vm.TvProfile.SyncMode = TvSyncMode.PhysicalOneInch;

            int dmRepaints = 0;
            int tvRepaints = 0;
            vm.ViewportRepaintRequested += (_, target) =>
            {
                if ((target & ViewportRepaintTarget.Dm) != 0) dmRepaints++;
                if ((target & ViewportRepaintTarget.Tv) != 0) tvRepaints++;
            };

            // Reset counters and run pure DM-only studio interactions
            dmRepaints = 0;
            tvRepaints = 0;

            vm.DmCamera = new CameraState(500, 400, 0.75, 0);
            vm.DmFogOpacity = 0.72;
            vm.ActiveTool = DmToolMode.PanSelect;
            vm.ActiveTool = DmToolMode.FogBrush;
            vm.FogOperation = FogPaintOperation.Hide;
            vm.FogBrushRadius = 140;
            vm.ShowFogOnDm = false;
            vm.ShowUvttWallGuides = false;
            vm.ShowDmRoomBadges = false;
            vm.ShowDmPinsLayer = false;
            vm.ShowTvFrameGuide = false;
            vm.ShowAoeLabelsAlways = true;
            vm.ShowRulerOnTv = false;
            tvRepaints = 0; // Reset after toggling ShowRulerOnTv
            vm.IsRulerActive = true;
            vm.RulerStartMapPt = new Point(10, 10);
            vm.RulerEndMapPt = new Point(200, 200);

            Assert.True(dmRepaints >= 12);
            Assert.Equal(0, tvRepaints);

            // Now trigger TV-visible actions -> MUST invalidate Player TV!
            vm.TvCamera = new CameraState(600, 500, 1.0, 0);
            vm.IsTvBlackedOut = true;
            Assert.True(tvRepaints >= 2);

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void DynamicLighting_LocalizedPortalToggle_RecomputesOnlyNearbyLights_AndLazyBitmaps()
    {
        RunOnStaAsync(() =>
        {
            using var engine = new DynamicLightingEngine(2000, 1000, maxLightmapDimension: 640);
            Assert.Equal(640, engine.LightmapWidth);
            Assert.False(engine.HasLightmapAllocated);
            Assert.False(engine.HasDynamicLosFogAllocated);

            var walls = new List<RuntimeWallSegment>
            {
                new(new Point2D(300, 0), new Point2D(300, 420), true, true, "wall"),
                new(new Point2D(300, 580), new Point2D(300, 1000), true, true, "wall")
            };
            var door = new RuntimePortalModel
            {
                Id = "door-1",
                Kind = "door",
                Position = new Point2D(300, 500),
                BoundA = new Point2D(300, 420),
                BoundB = new Point2D(300, 580),
                WidthPx = 160,
                Closed = true,
                BlocksLightWhenClosed = true
            };
            var portals = new List<RuntimePortalModel> { door };

            // 2 lights near the door (x=200 & x=380, range=220), 8 lights far across the map (x=1750, range=180)
            var lights = new List<RuntimeLightModel>
            {
                new() { Id = "near-1", Name = "Near West", Position = new Point2D(200, 500), RangePx = 220, CastShadows = true, Flicker = true },
                new() { Id = "near-2", Name = "Near East", Position = new Point2D(380, 500), RangePx = 220, CastShadows = true }
            };
            for (int i = 0; i < 8; i++)
            {
                lights.Add(new RuntimeLightModel
                {
                    Id = $"far-{i}",
                    Name = $"Far {i}",
                    Position = new Point2D(1750, 100 + i * 100),
                    RangePx = 180,
                    CastShadows = true
                });
            }

            var lp = new EffectiveLightingParams("#101830", 0.35, 0.5);

            // Cold render (lightmap only -> DynamicLosFogBitmap stays unallocated!)
            engine.EnsureUpdated("1F", 0, walls, portals, lights, lp, renderDynamicLosFog: false, renderLightmap: true);
            Assert.True(engine.HasLightmapAllocated);
            Assert.False(engine.HasDynamicLosFogAllocated);
            Assert.Equal(10, engine.LastRecomputedLightCount);

            // Toggle door with localized invalidation -> ONLY the 2 intersecting lights recompute!
            door.Closed = false;
            engine.InvalidatePortals([door]);
            engine.EnsureUpdated("1F", 1, walls, portals, lights, lp, renderDynamicLosFog: false, renderLightmap: true);
            Assert.Equal(2, engine.LastRecomputedLightCount);

            return Task.CompletedTask;
        });
    }

    [Fact]
    public void DynamicLighting_FlickerDoesNotReRasterizeLos_DisposeResetsCache_AndBudgetRecoversPortraitAndUpscale()
    {
        RunOnStaAsync(async () =>
        {
            // 1. Flickering lights + Dynamic LoS: 5 flicker ticks MUST NOT re-rasterize DynamicLosFogBitmap!
            using var engine = new DynamicLightingEngine(1200, 800, maxLightmapDimension: 640);
            var walls = new List<RuntimeWallSegment>
            {
                new(new Point2D(600, 0), new Point2D(600, 800), true, true, "wall")
            };
            var portals = new List<RuntimePortalModel>();
            var lights = new List<RuntimeLightModel>
            {
                new() { Id = "torch-1", Name = "Torch", Position = new Point2D(300, 400), RangePx = 280, CastShadows = true, Flicker = true }
            };
            var lp = new EffectiveLightingParams("#101830", 0.35, 0.5);
            var vision = new[] { new Point(300, 400) };
            var t0 = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

            for (int tick = 0; tick < 5; tick++)
            {
                engine.EnsureUpdated(
                    "1F", 0, walls, portals, lights, lp,
                    renderDynamicLosFog: true,
                    partyVisionPointsMapPx: vision,
                    partyVisionRadiusPx: 400,
                    nowUtc: t0.AddMilliseconds(tick * 250),
                    renderLightmap: true,
                    includeExteriorInLos: false,
                    enableFlickerAnimation: true,
                    flickerIntervalMs: 110);
            }
            Assert.Equal(1, engine.TotalLosRasterizations);

            // 2. Dispose() resets portal/signature caches so reuse rebuilds cleanly instead of skipping!
            engine.Dispose();
            engine.EnsureUpdated(
                "1F", 0, walls, portals, lights, lp,
                renderDynamicLosFog: true,
                partyVisionPointsMapPx: vision,
                partyVisionRadiusPx: 400,
                nowUtc: t0.AddSeconds(5),
                renderLightmap: true,
                includeExteriorInLos: false,
                enableFlickerAnimation: false);
            Assert.Equal(1, engine.LastRecomputedLightCount);
            Assert.Equal(2, engine.TotalLosRasterizations);

            // 3. Portrait .dcvtt map: ApplyPerformanceBudget shrinks Balanced->Eco AND upscales Eco->Balanced!
            string tempDir = Path.Combine(Path.GetTempPath(), $"DiceChaosPortraitBudget_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                string dcvttPath = Path.Combine(tempDir, "PortraitTower.dcvtt");
                string manifest = """
                {
                  "format": "dcvtt",
                  "schemaVersion": "1.0.0",
                  "generator": { "app": "QA", "version": "1.0.0", "exportedAt": "2026-12-25T00:00:00Z" },
                  "id": "portrait-budget-1",
                  "mode": "battlemap",
                  "title": "Portrait Tower",
                  "thumbnail": "thumb.webp",
                  "plateMode": "separate",
                  "imageFormat": "webp",
                  "canvas": {
                    "widthCells": 10, "heightCells": 20, "pixelsPerCell": 80, "pixelWidth": 800, "pixelHeight": 1600,
                    "cellScaleValue": 5, "cellScaleUnit": "ft",
                    "grid": { "type": "square", "baked": false, "colorHex": "#FFFFFF", "opacity": 0.2 }
                  },
                  "lighting": { "enabled": true, "activePresetId": "night", "ambientColorHex": "#101830", "ambientIntensity": 0.4, "shadowSoftness": 0.5, "presets": [] },
                  "activeLevelId": "lv-1f",
                  "levels": [
                    {
                      "id": "lv-1f", "order": 0, "shortCode": "1F", "name": "Ground", "kind": "ground",
                      "elevationFt": 0, "elevationTopFt": 12, "isTransparent": false, "defaultVisible": true,
                      "images": { "player": "floors/1f.webp" },
                      "vtt": { "walls": [], "portals": [], "lights": [] }
                    }
                  ]
                }
                """;
                byte[] plateBytes;
                using (var bmp = new SKBitmap(800, 1600))
                using (var c = new SKCanvas(bmp))
                {
                    c.Clear(SKColors.DarkSlateGray);
                    using var img = SKImage.FromBitmap(bmp);
                    using var enc = img.Encode(SKEncodedImageFormat.Webp, 80);
                    plateBytes = enc.ToArray();
                }
                using (var zip = System.IO.Compression.ZipFile.Open(dcvttPath, System.IO.Compression.ZipArchiveMode.Create))
                {
                    using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open())) w.Write(manifest);
                    foreach (string name in new[] { "thumb.webp", "floors/1f.webp" })
                    {
                        using var s = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.NoCompression).Open();
                        s.Write(plateBytes, 0, plateBytes.Length);
                    }
                }

                using var vm = new MainViewModel();
                vm.SetPerformanceMode(PerformanceMode.Balanced, persist: false);
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;
                scene.IsDynamicLightingEnabled = true;

                Assert.Equal(1024, scene.DmActiveFloor!.LightingEngine!.LightmapHeight);

                // Balanced -> Eco MUST shrink portrait map (long edge Height 1024 -> 640)!
                vm.SetPerformanceMode(PerformanceMode.LowPowerEco, persist: false);
                Assert.Equal(640, scene.DmActiveFloor.LightingEngine!.LightmapHeight);

                // Eco -> Balanced MUST recover back to 1024!
                vm.SetPerformanceMode(PerformanceMode.Balanced, persist: false);
                Assert.Equal(1024, scene.DmActiveFloor.LightingEngine!.LightmapHeight);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void DcvttRealFixture_BerlinFunicular_EcoLruEviction_TransparentCulling_AndLocalizedDoorRaycast_IfPresent()
    {
        string? fixturePath = FindBerlinFixturePath();
        if (fixturePath is null)
        {
            _output.WriteLine("Berlin_Magipunk_Funicular_4K_55in.dcvtt fixture not present; skipping real-bundle Eco test.");
            return;
        }

        RunOnStaAsync(async () =>
        {
            using var vm = new MainViewModel();
            vm.SetPerformanceMode(PerformanceMode.LowPowerEco, persist: false);
            Assert.True(vm.IsEcoModeActive);

            await vm.AddScenesFromFilesAsync([fixturePath]);
            var scene = vm.StagedScene!;

            // Switch to Sky 3 (6-floor composite stack: 1F, 2F, ROOF, Sky 1, Sky 2, Sky 3)
            var sky3 = scene.Floors.Last();
            await scene.SelectFloorAsync(sky3.Id);
            var skyStack = scene.GetCompositeStackForView(isDmView: true);
            Assert.Equal(6, skyStack.Count);

            int totalCulled = skyStack.Sum(l => l.Asset.CulledEmptyTileCount);
            int totalActiveTiles = skyStack.Sum(l => l.Asset.HighResTiles.Count);
            long trimmedBytes = skyStack.Sum(l => l.Asset.TrimmedTransparentPixels) * 4L;
            _output.WriteLine($"Berlin Sky 3 (6 layers) -> active tiles: {totalActiveTiles}, culled empty tiles: {totalCulled}, transparent tile RAM trimmed: {trimmedBytes / (1024.0 * 1024.0):0.0} MB");

            // Switch to B1 (1-floor underground stack) -> Eco LRU MUST evict all 6 upper/ground plates down to 1!
            var b1 = scene.Floors.Single(f => f.ShortCode == "B1");
            await scene.SelectFloorAsync(b1.Id);
            int loadedAfterB1 = scene.Floors.Count(f => f.HasAnyDecodedPlate);
            Assert.Equal(1, loadedAfterB1);

            // Switch to 1F, turn Light ON, toggle 1 door -> verify localized raycast skips distant lights!
            var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
            await scene.SelectFloorAsync(floor1.Id);
            scene.IsDynamicLightingEnabled = true;

            var lp = scene.GetEffectiveLightingParams();
            floor1.LightingEngine!.EnsureUpdated(
                floor1.Id,
                floor1.PortalStateVersion,
                floor1.Walls,
                floor1.Portals,
                floor1.Lights,
                lp,
                renderDynamicLosFog: false,
                renderLightmap: true,
                enableFlickerAnimation: false);
            int coldLights = floor1.LightingEngine.LastRecomputedLightCount;

            var door = floor1.Portals.First(p => string.Equals(p.Kind, "door", StringComparison.OrdinalIgnoreCase));
            vm.TogglePortalClosed(scene, door);
            floor1.LightingEngine.EnsureUpdated(
                floor1.Id,
                floor1.PortalStateVersion,
                floor1.Walls,
                floor1.Portals,
                floor1.Lights,
                lp,
                renderDynamicLosFog: false,
                renderLightmap: true,
                enableFlickerAnimation: false);
            int warmLights = floor1.LightingEngine.LastRecomputedLightCount;

            _output.WriteLine($"Berlin 1F localized door toggle raycasts: cold={coldLights} lights -> warm={warmLights} lights");
            Assert.True(warmLights < coldLights, $"Expected localized portal invalidation ({warmLights} < {coldLights})");
        });
    }

    private static string? FindBerlinFixturePath()
    {
        string repoFixture = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "Fixtures", "Berlin_Magipunk_Funicular_4K_55in.dcvtt"));
        if (File.Exists(repoFixture)) return repoFixture;

        string downloadsFixture = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads",
            "Berlin_Magipunk_Funicular_4K_55in.dcvtt");
        return File.Exists(downloadsFixture) ? downloadsFixture : null;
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
