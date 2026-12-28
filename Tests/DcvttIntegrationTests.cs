using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows;
using DiceChaosDisplay.Models;
using DiceChaosDisplay.Services;
using DiceChaosDisplay.ViewModels;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace DiceChaosDisplay.Tests;

[Collection("WpfUi")]
public sealed class DcvttIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public DcvttIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task DcvttImporter_ValidatesSchema_AcceptsAdditiveFields_AndRejectsInvalidArchives()
    {
        string tempDir = CreateTempDir();
        try
        {
            // 1. Valid v1.0.0 manifest with unknown additive fields must succeed
            string validZip = Path.Combine(tempDir, "valid_additive.dcvtt");
            string validManifestJson = """
            {
              "format": "dcvtt",
              "schemaVersion": "1.2.3",
              "generator": { "app": "Dice Chaos Compass", "version": "1.1.0", "exportedAt": "2026-11-29T00:00:00Z" },
              "id": "map-additive",
              "mode": "battlemap",
              "title": "Additive Test",
              "author": "DiceChaos",
              "thumbnail": "thumb.webp",
              "plateMode": "separate",
              "imageFormat": "webp",
              "futureTopLevelExtension": { "hello": true },
              "canvas": {
                "widthCells": 10,
                "heightCells": 10,
                "pixelWidth": 800,
                "pixelHeight": 800,
                "pixelsPerCell": 80,
                "cellScaleValue": 5,
                "cellScaleUnit": "ft",
                "grid": { "baked": false, "type": "square", "colorHex": "#FFFFFF", "opacity": 0.2 }
              },
              "lighting": { "enabled": true, "activePresetId": "night", "ambientColorHex": "#101828", "ambientIntensity": 0.4, "shadowSoftness": 0.5, "presets": [] },
              "activeLevelId": "g1",
              "levels": [
                {
                  "id": "g1", "order": 0, "shortCode": "1F", "name": "Ground", "kind": "ground",
                  "elevationFt": 0, "elevationTopFt": 12, "isTransparent": false, "defaultVisible": true,
                  "images": { "player": "floors/01_1F.webp" },
                  "futureLevelProperty": [1, 2, 3]
                }
              ]
            }
            """;

            WriteRawDcvttZip(validZip, validManifestJson, new Dictionary<string, byte[]>
            {
                ["thumb.webp"] = EncodeSolidWebp(128, 128, new SKColor(20, 30, 50, 255)),
                ["floors/01_1F.webp"] = EncodeSolidWebp(800, 800, new SKColor(40, 50, 70, 255))
            });

            DcvttArchiveSummary summary = await DcvttImportService.InspectBundleAsync(validZip);
            Assert.Equal("Additive Test", summary.Scene.Name);
            Assert.NotNull(summary.Thumbnail);

            // 2. Wrong format identifier must fail
            string badFormat = Path.Combine(tempDir, "bad_format.dcvtt");
            WriteRawDcvttZip(badFormat, validManifestJson.Replace("\"dcvtt\"", "\"uvtt\""), new());
            await Assert.ThrowsAsync<InvalidDataException>(() => DcvttImportService.InspectBundleAsync(badFormat));

            // 3. SemVer 2.x must fail
            string badVer = Path.Combine(tempDir, "bad_ver.dcvtt");
            WriteRawDcvttZip(badVer, validManifestJson.Replace("\"1.2.3\"", "\"2.0.0\""), new());
            await Assert.ThrowsAsync<InvalidDataException>(() => DcvttImportService.InspectBundleAsync(badVer));

            // 4. Path traversal must fail
            string badPath = Path.Combine(tempDir, "bad_path.dcvtt");
            WriteRawDcvttZip(badPath, validManifestJson.Replace("floors/01_1F.webp", "../secret.webp"), new());
            await Assert.ThrowsAsync<InvalidDataException>(() => DcvttImportService.InspectBundleAsync(badPath));

            // 5. Missing manifest.json must fail
            string noManifest = Path.Combine(tempDir, "no_manifest.dcvtt");
            using (var zip = ZipFile.Open(noManifest, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("thumb.webp");
                using var s = e.Open();
                s.Write(EncodeSolidWebp(64, 64, SKColors.Black));
            }
            await Assert.ThrowsAsync<InvalidDataException>(() => DcvttImportService.InspectBundleAsync(noManifest));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void DcvttImporter_LazyThumbnail_DoesNotDecodeFloorPlates_AndResolvesCompositeStacks()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);

                var summary = await DcvttImportService.InspectBundleAsync(dcvttPath);
                var scene = new SceneViewModel(summary.Scene, dcvttSummary: summary);

                // Thumbnail is immediately available; NO floor plates decoded yet!
                Assert.NotNull(scene.Thumbnail);
                Assert.Equal(4, scene.Floors.Count);
                Assert.All(scene.Floors, f => Assert.False(f.HasAnyDecodedPlate));
                Assert.All(scene.Floors, f => Assert.Null(f.FogEngine));

                var manifest = scene.DcvttManifest!;
                var b1 = manifest.Levels.Single(l => l.ShortCode == "B1");
                var f1 = manifest.Levels.Single(l => l.ShortCode == "1F");
                var f2 = manifest.Levels.Single(l => l.ShortCode == "2F");
                var roof = manifest.Levels.Single(l => l.ShortCode == "ROOF");

                // Underground is strictly isolated
                Assert.Equal(["B1"], DcvttImportService.ResolveCompositeStack(manifest, b1).Select(l => l.ShortCode));
                // Ground renders ground
                Assert.Equal(["1F"], DcvttImportService.ResolveCompositeStack(manifest, f1).Select(l => l.ShortCode));
                // Upper composites ground + upper bottom-up
                Assert.Equal(["1F", "2F"], DcvttImportService.ResolveCompositeStack(manifest, f2).Select(l => l.ShortCode));
                // Roof composites ground + upper + roof bottom-up
                Assert.Equal(["1F", "2F", "ROOF"], DcvttImportService.ResolveCompositeStack(manifest, roof).Select(l => l.ShortCode));

                // Selecting 2F decodes 1F and 2F cleanly and initializes 2F fog while keeping B1 uninitialized
                await scene.SelectFloorAsync(f2.Id);
                var stack = scene.GetCompositeStackForView(isDmView: true);
                Assert.Equal(["1F", "2F"], stack.Select(s => s.Floor.ShortCode));
                Assert.False(stack[0].IsTransparent);
                Assert.True(stack[1].IsTransparent);
                Assert.NotNull(scene.DmActiveFloor!.FogEngine);

                scene.Dispose();
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void DcvttPerFloorVtt_SubPixelCoords_StrictFloorIsolation_AndLiveDoorToggleLighting()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;

                // Canvas is 20x10 cells at 1600x800 px => exact scaleX = 80, scaleY = 80
                var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
                var floor2 = scene.Floors.Single(f => f.ShortCode == "2F");

                // Switch to 1F and verify sub-pixel wall/light coordinates and zero cross-floor leakage
                await scene.SelectFloorAsync(floor1.Id);
                Assert.Single(floor1.Lights);
                Assert.Equal(400.0, floor1.Lights[0].Position.X, 3); // cell x=5 * 80
                Assert.Equal(400.0, floor1.Lights[0].Position.Y, 3); // cell y=5 * 80

                // Probe behind closed door at cell (13, 5) -> pixel (1040, 400); door blocks at x=800
                var closedOccluders = DynamicLightingEngine.CollectActiveOccluders(floor1.Walls, floor1.Portals);
                Point behindDoor = new(1040, 400);
                Assert.False(DynamicLightingEngine.IsPointLitByLight(behindDoor, floor1.Lights[0], closedOccluders));

                // Also verify live DynamicLosFogBitmap occlusion & reveal via SampleDynamicLosFogAlpha!
                scene.UseDynamicLosFog = true;
                var lightingParams = scene.GetEffectiveLightingParams();
                floor1.LightingEngine!.EnsureUpdated(
                    floor1.Id,
                    floor1.PortalStateVersion,
                    floor1.Walls,
                    floor1.Portals,
                    floor1.Lights,
                    lightingParams,
                    renderDynamicLosFog: true,
                    renderLightmap: false);
                Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(behindDoor.X, behindDoor.Y));

                // Open the door live via MainViewModel! Light + Dynamic LoS Fog now reveal behindDoor
                var door = Assert.Single(floor1.Portals);
                Assert.True(door.Closed);
                vm.TogglePortalClosed(scene, door);
                Assert.False(door.Closed);

                var openOccluders = DynamicLightingEngine.CollectActiveOccluders(floor1.Walls, floor1.Portals);
                Assert.True(DynamicLightingEngine.IsPointLitByLight(behindDoor, floor1.Lights[0], openOccluders));

                floor1.LightingEngine.EnsureUpdated(
                    floor1.Id,
                    floor1.PortalStateVersion,
                    floor1.Walls,
                    floor1.Portals,
                    floor1.Lights,
                    lightingParams,
                    renderDynamicLosFog: true,
                    renderLightmap: false);
                Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(behindDoor.X, behindDoor.Y) < 128);

                // Undo re-closes the door and restores occlusion!
                vm.Undo();
                Assert.True(door.Closed);
                var reclosedOccluders = DynamicLightingEngine.CollectActiveOccluders(floor1.Walls, floor1.Portals);
                Assert.False(DynamicLightingEngine.IsPointLitByLight(behindDoor, floor1.Lights[0], reclosedOccluders));

                floor1.LightingEngine.EnsureUpdated(
                    floor1.Id,
                    floor1.PortalStateVersion,
                    floor1.Walls,
                    floor1.Portals,
                    floor1.Lights,
                    lightingParams,
                    renderDynamicLosFog: true,
                    renderLightmap: false);
                Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(behindDoor.X, behindDoor.Y));

                // Verify party token vision occlusion with zero lights: blocked when door closed, revealed when open!
                floor1.LightingEngine.EnsureUpdated(
                    floor1.Id,
                    floor1.PortalStateVersion,
                    floor1.Walls,
                    floor1.Portals,
                    [],
                    lightingParams,
                    renderDynamicLosFog: true,
                    partyVisionPointsMapPx: [new Point(400, 400)],
                    partyVisionRadiusPx: 800,
                    renderLightmap: false);
                Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(behindDoor.X, behindDoor.Y));

                vm.TogglePortalClosed(scene, door);
                floor1.LightingEngine.EnsureUpdated(
                    floor1.Id,
                    floor1.PortalStateVersion,
                    floor1.Walls,
                    floor1.Portals,
                    [],
                    lightingParams,
                    renderDynamicLosFog: true,
                    partyVisionPointsMapPx: [new Point(400, 400)],
                    partyVisionRadiusPx: 800,
                    renderLightmap: false);
                Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(behindDoor.X, behindDoor.Y) < 128);

                // Floor 2 has directional spotlight pointing East (coneAngleDeg=60, directionRad=0)
                await scene.SelectFloorAsync(floor2.Id);
                Assert.Single(floor2.Lights);
                Assert.Empty(floor2.Portals); // Floor 1 door NEVER leaked to Floor 2!
                var spot = floor2.Lights[0];
                Point insideCone = new(spot.Position.X + 160, spot.Position.Y);
                Point outsideCone = new(spot.Position.X - 160, spot.Position.Y);
                Assert.True(DynamicLightingEngine.IsPointLitByLight(insideCone, spot, []));
                Assert.False(DynamicLightingEngine.IsPointLitByLight(outsideCone, spot, []));
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void DcvttSpoilerIsolation_HidesUnrevealedNotesAndDmLabelsFromPlayerView()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;
                await vm.PushStagedSceneToTvAsync();

                // Activate DM Reference plate — MUST NEVER appear in Player TV stack
                scene.UseDmReferencePlate = true;
                await scene.EnsureActiveStacksLoadedAsync();
                var dmStack = scene.GetCompositeStackForView(isDmView: true);
                var tvStack = scene.GetCompositeStackForView(isDmView: false);
                Assert.Same(scene.DmActiveFloor!.DmReferenceAsset, dmStack[0].Asset);
                Assert.Same(scene.TvActiveFloor!.PlayerAsset, tvStack[0].Asset);

                // Floor 1F has 1 unrevealed secret pin and 1 revealed pin
                var dmPins1F = scene.GetPinsForView(isDmView: true).ToList();
                var tvPins1F = scene.GetPinsForView(isDmView: false).ToList();
                Assert.Equal(2, dmPins1F.Count);
                Assert.Single(tvPins1F);
                Assert.True(tvPins1F[0].RevealedToPlayers);

                // Reveal the secret pin live -> Player TV immediately gains it!
                var secretPin = dmPins1F.Single(p => !p.RevealedToPlayers);
                vm.TogglePinRevealedToPlayers(secretPin);
                Assert.Equal(2, scene.GetPinsForView(isDmView: false).Count());

                // Verify Decoupled TV Floor Lock (`SyncTvFloor = false`) keeps TV on 1F when DM peeks at B1!
                scene.SyncTvFloor = false;
                var b1 = scene.Floors.Single(f => f.ShortCode == "B1");
                await vm.SelectDcvttFloorAsync(b1);
                Assert.Equal("B1", scene.DmActiveFloor!.ShortCode);
                Assert.Equal("1F", scene.TvActiveFloor!.ShortCode);
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void DcvttTvCalibration_UnbakedGrid_WorldOverlandRuler_AndCampaignRoundTrip()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                string worldPath = CreateSyntheticWorldAtlasDcvtt(tempDir);
                string campaignPath = Path.Combine(tempDir, "multi_floor_session.dicechaos");

                using (var vm = new MainViewModel())
                {
                    await vm.AddScenesFromFilesAsync([dcvttPath]);
                    var scene = vm.StagedScene!;

                    // 1. Verify 1-inch TV calibration auto-applied + non-baked grid auto-enabled
                    Assert.Equal(TvSyncMode.PhysicalOneInch, vm.TvProfile.SyncMode);
                    Assert.Equal(55.0, vm.TvProfile.DiagonalInches, 2);
                    Assert.True(scene.Grid.IsVisible);
                    Assert.Equal(80.0, scene.Grid.PixelsPerCell, 2);
                    double oneInchZoom = DisplayCalibrationService.CalculateOneInchZoom(80.11, 96.0, 80.1);
                    Assert.InRange(oneInchZoom, 0.99, 1.01);

                    // 2. Toggle door on 1F & reveal fog ONLY on B1
                    var door = scene.Floors.Single(f => f.ShortCode == "1F").Portals[0];
                    vm.TogglePortalClosed(scene, door);
                    Assert.False(door.Closed);

                    var b1 = scene.Floors.Single(f => f.ShortCode == "B1");
                    await scene.SelectFloorAsync(b1.Id);
                    scene.FogEngine!.ApplyRectangle(new Rect(100, 100, 200, 200), FogPaintOperation.Reveal);

                    // Save .dicechaos campaign (without polluting real user recent-files list)
                    await vm.SaveCampaignAsync(campaignPath, recordRecent: false);

                    // Verify World Atlas scene: dmOnly label filtering + overland distance/travel ruler
                    await vm.AddScenesFromFilesAsync([worldPath]);
                    var worldScene = vm.StagedScene!;
                    Assert.True(worldScene.IsWorldMode);
                    Assert.Equal(2, worldScene.GetWorldLabelsForView(isDmView: true).Count());
                    Assert.Single(worldScene.GetWorldLabelsForView(isDmView: false));
                    string rulerText = ViewportMath.FormatRulerLabel(
                        new Point(0, 0),
                        new Point(400, 0), // 4 cells * 6 miles = 24 miles at walk (24 mi/day) = 1 day!
                        worldScene.Grid,
                        worldScene.DcvttManifest!.World);
                    Assert.Contains("24 miles", rulerText);
                    Assert.Contains("1 days (walk)", rulerText);
                }

                // Reload .dicechaos campaign and verify per-floor fog + door states persisted!
                using (var vm2 = new MainViewModel())
                {
                    await vm2.LoadCampaignAsync(campaignPath, recordRecent: false);
                    var reloaded = vm2.Scenes[0];
                    await reloaded.EnsureHydratedAsync();

                    var floor1 = reloaded.Floors.Single(f => f.ShortCode == "1F");
                    var b1 = reloaded.Floors.Single(f => f.ShortCode == "B1");
                    Assert.False(floor1.Portals[0].Closed); // Toggled open persisted!
                    Assert.Equal(0, b1.FogEngine!.SampleAlphaAtMapPoint(200, 200)); // B1 fog persisted!

                    await reloaded.SelectFloorAsync(floor1.Id);
                    Assert.Equal(255, floor1.FogEngine!.SampleAlphaAtMapPoint(200, 200)); // 1F remained unrevealed!
                }
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void WorldAtlasSubMapPins_StrictFloorAndDmOnlyIsolation_NeverLeaksAcrossRealmsOnPlayerTv()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string path = Path.Combine(tempDir, "MultiRealm_WorldAtlas.dcvtt");
                string json = """
                {
                  "format": "dcvtt",
                  "schemaVersion": "1.0.0",
                  "generator": { "app": "DiceChaosCompass", "version": "1.0.0", "exportedAt": "2026-01-01T00:00:00Z" },
                  "id": "synth-world-multi-01",
                  "mode": "world",
                  "title": "Dual Realm Atlas",
                  "thumbnail": "thumb.webp",
                  "plateMode": "separate",
                  "imageFormat": "webp",
                  "canvas": {
                    "widthCells": 20, "heightCells": 10, "pixelWidth": 2000, "pixelHeight": 1000,
                    "pixelsPerCell": 100, "cellScaleValue": 6, "cellScaleUnit": "miles",
                    "grid": { "baked": true, "type": "hex_pointy", "colorHex": "#000000", "opacity": 0.2 }
                  },
                  "lighting": { "enabled": false, "activePresetId": "", "ambientColorHex": "#FFFFFF", "ambientIntensity": 1.0, "shadowSoftness": 0.5, "presets": [] },
                  "activeLevelId": "realm-1",
                  "levels": [
                    {
                      "id": "realm-1", "order": 0, "shortCode": "OVER", "name": "Overworld", "kind": "ground",
                      "elevationFt": 0, "elevationTopFt": 12, "isTransparent": false, "defaultVisible": true,
                      "images": { "player": "floors/01_OVER.webp" }
                    },
                    {
                      "id": "realm-2", "order": 1, "shortCode": "UNDER", "name": "Underdark", "kind": "underground",
                      "elevationFt": -500, "elevationTopFt": 0, "isTransparent": false, "defaultVisible": true,
                      "images": { "player": "floors/02_UNDER.webp" }
                    }
                  ],
                  "world": {
                    "themeId": "antique_parchment",
                    "scaleBar": { "unit": "miles", "milesPerCell": 6 },
                    "travelMode": "walk",
                    "subMapPins": [
                      { "id": "sp-r1-pub", "label": "Silverhaven", "x": 5, "y": 5, "targetKind": "battlemap", "colorHex": "#00E5FF", "levelId": "realm-1", "dmOnly": false },
                      { "id": "sp-r1-dm", "label": "Secret Cult Lair", "x": 8, "y": 5, "targetKind": "battlemap", "colorHex": "#FF4757", "levelId": "realm-1", "dmOnly": true },
                      { "id": "sp-r2-pub", "label": "Menzoberranzan Gate", "x": 12, "y": 6, "targetKind": "battlemap", "colorHex": "#9B5DE5", "levelId": "realm-2", "dmOnly": false },
                      { "id": "sp-global", "label": "World Anchor", "x": 10, "y": 2, "targetKind": "battlemap", "colorHex": "#FFD166" }
                    ],
                    "labels": []
                  }
                }
                """;

                WriteRawDcvttZip(path, json, new Dictionary<string, byte[]>
                {
                    ["thumb.webp"] = EncodeSolidWebp(256, 128, new SKColor(60, 50, 35, 255)),
                    ["floors/01_OVER.webp"] = EncodeSolidWebp(2000, 1000, new SKColor(210, 195, 160, 255)),
                    ["floors/02_UNDER.webp"] = EncodeSolidWebp(2000, 1000, new SKColor(40, 35, 65, 255))
                });

                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([path]);
                var scene = vm.StagedScene!;
                Assert.True(scene.IsWorldMode);

                // On realm-1: DM sees realm-1 public, realm-1 dmOnly, and global pins (never realm-2)
                var dmRealm1 = scene.GetWorldSubMapPinsForView(isDmView: true).Select(p => p.Id).ToArray();
                Assert.Equal(["sp-r1-pub", "sp-r1-dm", "sp-global"], dmRealm1);

                // Player TV on realm-1 MUST hide BOTH sp-r1-dm AND sp-r2-pub!
                var tvRealm1 = scene.GetWorldSubMapPinsForView(isDmView: false).Select(p => p.Id).ToArray();
                Assert.Equal(["sp-r1-pub", "sp-global"], tvRealm1);

                // Decouple TV floor and peek at realm-2 on DM: TV remains strictly isolated on realm-1
                scene.SyncTvFloor = false;
                var realm2 = scene.Floors.Single(f => f.Id == "realm-2");
                await vm.SelectDcvttFloorAsync(realm2);

                var dmRealm2 = scene.GetWorldSubMapPinsForView(isDmView: true).Select(p => p.Id).ToArray();
                Assert.Equal(["sp-r2-pub", "sp-global"], dmRealm2);

                var tvStillRealm1 = scene.GetWorldSubMapPinsForView(isDmView: false).Select(p => p.Id).ToArray();
                Assert.Equal(["sp-r1-pub", "sp-global"], tvStillRealm1);

                // Smoke-render Player TV viewport to verify DrawPlayerSafeDcvttOverlays executes cleanly
                var tvViewport = new DiceChaosDisplay.Controls.MapViewportControl
                {
                    ViewModel = vm,
                    IsDmView = false,
                    Width = 640,
                    Height = 360
                };
                tvViewport.Measure(new Size(640, 360));
                tvViewport.Arrange(new Rect(0, 0, 640, 360));
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(640, 360, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(tvViewport);
                tvViewport.DetachViewModel();
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void MediumHardening_FogUndoCapSync_ToggleRoomOverridesLos_PinWikiLinksAndDirtyTracking()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;
                var fog = scene.FogEngine!;

                // 1. Fog Undo Cap Sync: 30 fog edits (> MaxUndoSteps = 25) MUST stay 1:1 synced with FogEngine
                for (int i = 0; i < 30; i++)
                {
                    fog.ApplyRectangle(new Rect(10 + i * 20, 10, 16, 16), FogPaintOperation.Reveal);
                    scene.RecordFogHistoryStep($"Rect {i}");
                }
                int undone = 0;
                while (scene.CanUndo)
                {
                    Assert.True(scene.Undo());
                    undone++;
                }
                Assert.Equal(FogEngine.MaxUndoSteps, undone);

                // 2. ToggleRoomReveal MUST override UseDynamicLosFog and restore it on Undo
                var room = new FogRoomRegion
                {
                    Name = "Vault",
                    Points = [new(100, 100), new(300, 100), new(300, 300), new(100, 300)],
                    IsRevealed = false
                };
                scene.Rooms.Add(room);
                scene.UseDynamicLosFog = true;
                scene.ToggleRoomReveal(room);
                Assert.False(scene.UseDynamicLosFog);
                Assert.True(room.IsRevealed);

                vm.Undo();
                Assert.True(scene.UseDynamicLosFog);
                Assert.False(room.IsRevealed);

                // 3. Pin Wiki-Links live update on both .dcvtt pins AND newly placed pins + dirty tracking
                vm.HasUnsavedChanges = false;
                var dcvttPin = scene.DmPins.First();
                vm.SelectedDmPin = dcvttPin;
                dcvttPin.Notes = "Investigate [[Funicular Engine|Main Engine]] tonight.";
                Assert.True(vm.HasUnsavedChanges);
                Assert.Contains(vm.SelectedPinWikiLinks, chip => chip.DisplayText == "Main Engine" && chip.Target == "Funicular Engine");

                var newPin = vm.PlaceNewDmPinAt(new Point(420, 420));
                newPin.Notes = "Leads to [[Secret Cellar]]";
                Assert.Contains(vm.SelectedPinWikiLinks, chip => chip.Target == "Secret Cellar");

                // 4. Grid & scene lighting mutations MUST mark campaign dirty
                vm.HasUnsavedChanges = false;
                scene.Grid.PixelsPerCell = 92.0;
                Assert.True(vm.HasUnsavedChanges);

                vm.HasUnsavedChanges = false;
                scene.IsDynamicLightingEnabled = !scene.IsDynamicLightingEnabled;
                Assert.True(vm.HasUnsavedChanges);
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void DcvttRealFixture_BerlinFunicular_IfPresent_UnpacksAll7FloorsAndVerifiesContract()
    {
        string? fixturePath = FindBerlinFixturePath();
        if (fixturePath is null)
        {
            _output.WriteLine("Berlin_Magipunk_Funicular_4K_55in.dcvtt fixture not present; skipping real-bundle test.");
            return;
        }

        RunOnStaAsync(async () =>
        {
            using var vm = new MainViewModel();
            await vm.AddScenesFromFilesAsync([fixturePath]);
            var scene = vm.StagedScene!;

            Assert.Equal(SceneMediaType.DcvttBundle, scene.MediaType);
            Assert.Equal(7, scene.Floors.Count);
            Assert.Equal(3845, scene.PixelWidth);
            Assert.Equal(2163, scene.PixelHeight);
            Assert.Equal(80.1, scene.Grid.PixelsPerCell, 2);
            Assert.True(scene.Grid.IsVisible); // baked == false
            Assert.Equal(55.0, vm.TvProfile.DiagonalInches, 2);
            Assert.Equal(TvSyncMode.PhysicalOneInch, vm.TvProfile.SyncMode);

            int totalWalls = scene.Floors.Sum(f => f.Walls.Count);
            int totalPortals = scene.Floors.Sum(f => f.Portals.Count);
            int totalLights = scene.Floors.Sum(f => f.Lights.Count);
            int totalNotes = scene.DmPins.Count;

            Assert.Equal(225, totalWalls);
            Assert.Equal(54, totalPortals);
            Assert.Equal(107, totalLights);
            Assert.Equal(31, totalNotes);

            // Verify composite stacks & lighting across all 7 real floors (including Sky 3 stacking 6 plates)
            var sky3 = scene.Floors.Last();
            await scene.SelectFloorAsync(sky3.Id);
            var skyStack = scene.GetCompositeStackForView(isDmView: true);
            Assert.Equal(6, skyStack.Count);

            var b1 = scene.Floors.Single(f => f.ShortCode == "B1");
            await scene.SelectFloorAsync(b1.Id);
            Assert.Single(scene.GetCompositeStackForView(isDmView: true));

            // Turn Light ON on 1F (38 lights) and verify cold vs warm portal toggle + raycast lightmap latency
            var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
            await scene.SelectFloorAsync(floor1.Id);
            scene.IsDynamicLightingEnabled = true;

            var coldSw = Stopwatch.StartNew();
            floor1.LightingEngine!.EnsureUpdated(
                floor1.Id,
                floor1.PortalStateVersion,
                floor1.Walls,
                floor1.Portals,
                floor1.Lights,
                scene.GetEffectiveLightingParams(),
                renderDynamicLosFog: true);
            coldSw.Stop();

            var warmSw = Stopwatch.StartNew();
            var targetPortal = floor1.Portals.First();
            vm.TogglePortalClosed(scene, targetPortal);
            floor1.LightingEngine.EnsureUpdated(
                floor1.Id,
                floor1.PortalStateVersion,
                floor1.Walls,
                floor1.Portals,
                floor1.Lights,
                scene.GetEffectiveLightingParams(),
                renderDynamicLosFog: true);
            warmSw.Stop();

            _output.WriteLine(
                $"Berlin 1F 38-light raycast + LoS fog update: cold={coldSw.Elapsed.TotalMilliseconds:0.00} ms, warm={warmSw.Elapsed.TotalMilliseconds:0.00} ms");
            Assert.True(
                warmSw.Elapsed.TotalMilliseconds < 80.0,
                $"Warm raycast took too long: {warmSw.Elapsed.TotalMilliseconds:0.00} ms");

            // Verify Spoiler Isolation: zero unrevealed pins leak onto Player TV
            var tvPins = scene.GetPinsForView(isDmView: false).ToList();
            Assert.All(tvPins, p => Assert.True(p.RevealedToPlayers));
        });
    }

    [Fact]
    public void DcvttUxControls_FogCoverageDetection_RevealAllOverridesLosFog_AndBulkFloorDoors()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                using var vm = new MainViewModel();
                await vm.AddScenesFromFilesAsync([dcvttPath]);
                var scene = vm.StagedScene!;
                await vm.PushStagedSceneToTvAsync();

                // 1. Fog starts completely hidden; opening TV without blackout surfaces 100% FOGGED warning
                Assert.True(scene.FogEngine!.IsCompletelyHidden);
                vm.IsTvBlackedOut = false;
                vm.IsPlayerWindowOpen = true;
                vm.RefreshTvVisibilityBannerState();
                Assert.True(vm.IsTvFullyFoggedWarningVisible);
                Assert.False(vm.IsTvBlackoutBannerVisible);
                Assert.Contains("100% FOGGED", vm.PlayerPreviewWindowTitle);

                // 2. Brush/Rect reveal clears IsCompletelyHidden and dismisses warning; Undo restores it!
                scene.FogEngine.ApplyRectangle(new Rect(100, 100, 160, 160), FogPaintOperation.Reveal);
                vm.RefreshTvVisibilityBannerState();
                Assert.False(scene.FogEngine.IsCompletelyHidden);
                Assert.False(vm.IsTvFullyFoggedWarningVisible);

                scene.FogEngine.Undo();
                vm.RefreshTvVisibilityBannerState();
                Assert.True(scene.FogEngine.IsCompletelyHidden);
                Assert.True(vm.IsTvFullyFoggedWarningVisible);

                // 3. Enabling Dynamic LoS Fog dismisses the 100%-fogged banner
                scene.UseDynamicLosFog = true;
                Assert.False(vm.IsTvFullyFoggedWarningVisible);

                // 4. Reveal All while LoS Fog is active overrides UseDynamicLosFog & reveals floor; Undo restores LoS Fog!
                vm.RevealAllFog();
                Assert.False(scene.UseDynamicLosFog);
                Assert.False(scene.FogEngine.IsCompletelyHidden);
                Assert.False(vm.IsTvFullyFoggedWarningVisible);

                vm.Undo();
                Assert.True(scene.UseDynamicLosFog);
                Assert.True(scene.FogEngine.IsCompletelyHidden);

                // 5. HideAllFog resets manual fog and restores the warning
                vm.HideAllFog();
                Assert.False(scene.UseDynamicLosFog);
                Assert.True(scene.FogEngine.IsCompletelyHidden);
                Assert.True(vm.IsTvFullyFoggedWarningVisible);

                // 6. Blackout banner takes precedence when IsTvBlackedOut == true
                vm.IsTvBlackedOut = true;
                Assert.True(vm.IsTvBlackoutBannerVisible);
                Assert.False(vm.IsTvFullyFoggedWarningVisible);
                Assert.Contains("BLACKED OUT", vm.PlayerPreviewWindowTitle);

                // 7. Bulk Open/Close All Doors operates strictly on active floor with Undo/Redo
                var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
                await scene.SelectFloorAsync(floor1.Id);
                Assert.All(floor1.Portals, p => Assert.True(p.Closed));

                vm.SetAllFloorPortalsClosed(scene, closed: false);
                Assert.All(floor1.Portals, p => Assert.False(p.Closed));

                vm.Undo();
                Assert.All(floor1.Portals, p => Assert.True(p.Closed));
                vm.Redo();
                Assert.All(floor1.Portals, p => Assert.False(p.Closed));
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void WallAwareFog_ExteriorReveal_DoorAutoReveal_EnclosedRoomToggle_AndZeroLeakDynamicLos()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticEnclosedBuildingDcvtt(tempDir);
                string campaignPath = Path.Combine(tempDir, "wall_aware_session.dicechaos");

                using (var vm = new MainViewModel())
                {
                    await vm.AddScenesFromFilesAsync([dcvttPath]);
                    var scene = vm.StagedScene!;
                    var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
                    var b1 = scene.Floors.Single(f => f.ShortCode == "B1");

                    // 1. Exterior LoS defaults ON for ground floor, OFF for underground dungeon!
                    Assert.True(floor1.IncludeExteriorInLos);
                    Assert.True(scene.DynamicLosIncludeExterior);
                    Assert.True(scene.HasVttWalls);
                    Assert.False(b1.IncludeExteriorInLos);

                    Point outsideWest = new(160, 400);  // (2, 5) cells
                    Point outsideEast = new(1200, 400); // (15, 5) cells
                    Point insideRoom = new(640, 400);   // (8, 5) cells — dead center of sealed building!

                    // 2. 1-Click Reveal Outside reveals exterior while keeping building 100% hidden
                    //    (even though left wall has a closed window with blocksLightWhenClosed=false!)
                    vm.RevealExteriorFog();
                    Assert.False(scene.UseDynamicLosFog);
                    Assert.Equal(0, floor1.FogEngine!.SampleAlphaAtMapPoint(outsideWest.X, outsideWest.Y));
                    Assert.Equal(0, floor1.FogEngine.SampleAlphaAtMapPoint(outsideEast.X, outsideEast.Y));
                    Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(insideRoom.X, insideRoom.Y));

                    // Undo restores full fog cleanly
                    vm.Undo();
                    Assert.True(floor1.FogEngine.IsCompletelyHidden);
                    vm.Redo();
                    Assert.Equal(0, floor1.FogEngine.SampleAlphaAtMapPoint(outsideWest.X, outsideWest.Y));
                    Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(insideRoom.X, insideRoom.Y));

                    // 3. Clicking the closed door open auto-reveals the enclosed room behind it (bundled in 1 Undo step!)
                    var door = floor1.Portals.Single(p => p.Kind == "door");
                    Assert.True(door.Closed);
                    vm.AutoRevealRoomOnDoorOpen = true;
                    vm.TogglePortalClosed(scene, door);
                    Assert.False(door.Closed);
                    Assert.True(floor1.FogEngine.SampleAlphaAtMapPoint(insideRoom.X, insideRoom.Y) < 64);

                    // Single Undo simultaneously re-closes the door AND re-fogs the room!
                    vm.Undo();
                    Assert.True(door.Closed);
                    Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(insideRoom.X, insideRoom.Y));
                    Assert.Equal(0, floor1.FogEngine.SampleAlphaAtMapPoint(outsideEast.X, outsideEast.Y));

                    vm.Redo();
                    Assert.False(door.Closed);
                    Assert.True(floor1.FogEngine.SampleAlphaAtMapPoint(insideRoom.X, insideRoom.Y) < 64);

                    // 4. Right-click / context-menu enclosed-room toggle hides ONLY the room without re-fogging outside!
                    vm.TogglePortalClosed(scene, door); // Re-close door first
                    Assert.True(door.Closed);
                    vm.RevealOrHideEnclosedRoomAt(scene, insideRoom, FogPaintOperation.Hide);
                    Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(insideRoom.X, insideRoom.Y));
                    Assert.Equal(0, floor1.FogEngine.SampleAlphaAtMapPoint(outsideWest.X, outsideWest.Y));

                    // 5. Dynamic LoS with Exterior Lit: ZERO leak from bright indoor lamp while door is closed!
                    scene.UseDynamicLosFog = true;
                    var lightingParams = scene.GetEffectiveLightingParams();
                    floor1.LightingEngine!.EnsureUpdated(
                        floor1.Id,
                        floor1.PortalStateVersion,
                        floor1.Walls,
                        floor1.Portals,
                        floor1.Lights,
                        lightingParams,
                        renderDynamicLosFog: true,
                        renderLightmap: false,
                        includeExteriorInLos: scene.GetEffectiveLosIncludeExterior(isDmView: false));

                    Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(outsideWest.X, outsideWest.Y) < 64);
                    Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(outsideEast.X, outsideEast.Y) < 64);
                    Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(insideRoom.X, insideRoom.Y));

                    // Opening the door immediately floods that room open in Dynamic LoS!
                    vm.TogglePortalClosed(scene, door);
                    floor1.LightingEngine.EnsureUpdated(
                        floor1.Id,
                        floor1.PortalStateVersion,
                        floor1.Walls,
                        floor1.Portals,
                        floor1.Lights,
                        lightingParams,
                        renderDynamicLosFog: true,
                        renderLightmap: false,
                        includeExteriorInLos: scene.GetEffectiveLosIncludeExterior(isDmView: false));
                    Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(insideRoom.X, insideRoom.Y) < 64);

                    // Closing the door immediately re-hides the building in Dynamic LoS!
                    vm.TogglePortalClosed(scene, door);
                    floor1.LightingEngine.EnsureUpdated(
                        floor1.Id,
                        floor1.PortalStateVersion,
                        floor1.Walls,
                        floor1.Portals,
                        floor1.Lights,
                        lightingParams,
                        renderDynamicLosFog: true,
                        renderLightmap: false,
                        includeExteriorInLos: scene.GetEffectiveLosIncludeExterior(isDmView: false));
                    Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(insideRoom.X, insideRoom.Y));

                    // 6. Toggle per-floor IncludeExteriorInLos & verify campaign persistence round-trip
                    scene.DynamicLosIncludeExterior = false;
                    Assert.False(floor1.IncludeExteriorInLos);
                    await vm.SaveCampaignAsync(campaignPath, recordRecent: false);
                }

                using (var vm2 = new MainViewModel())
                {
                    await vm2.LoadCampaignAsync(campaignPath, recordRecent: false);
                    var reloaded = vm2.Scenes[0];
                    await reloaded.EnsureHydratedAsync();
                    var floor1 = reloaded.Floors.Single(f => f.ShortCode == "1F");
                    var b1 = reloaded.Floors.Single(f => f.ShortCode == "B1");
                    Assert.False(floor1.IncludeExteriorInLos);
                    Assert.False(b1.IncludeExteriorInLos);
                }
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void DcvttRealFixture_BerlinFunicular_WallAwareExteriorAndDoorReveal_IfPresent()
    {
        string? fixturePath = FindBerlinFixturePath();
        if (fixturePath is null)
        {
            _output.WriteLine("Berlin_Magipunk_Funicular_4K_55in.dcvtt fixture not present; skipping real-bundle exterior fog test.");
            return;
        }

        RunOnStaAsync(async () =>
        {
            using var vm = new MainViewModel();
            await vm.AddScenesFromFilesAsync([fixturePath]);
            var scene = vm.StagedScene!;
            var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
            var b1 = scene.Floors.Single(f => f.ShortCode == "B1");
            await scene.SelectFloorAsync(floor1.Id);

            // 1F defaults Exterior Lit ON, B1 defaults OFF
            Assert.True(floor1.IncludeExteriorInLos);
            Assert.False(b1.IncludeExteriorInLos);

            double ppc = scene.Grid.PixelsPerCell; // ~80.1
            Point outdoorCanal = new(24.0 * ppc, 13.5 * ppc);
            Point hotelInterior = new(5.5 * ppc, 5.0 * ppc);
            Point bakeryInterior = new(5.0 * ppc, 22.0 * ppc);

            // Seal all doors/windows on 1F
            vm.SetAllFloorPortalsClosed(scene, closed: true);

            // 1. Manual 1-Click Reveal Outside: outdoors visible, closed Hotel & Bakery 100% hidden!
            vm.RevealExteriorFog();
            Assert.Equal(0, floor1.FogEngine!.SampleAlphaAtMapPoint(outdoorCanal.X, outdoorCanal.Y));
            Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(hotelInterior.X, hotelInterior.Y));
            Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(bakeryInterior.X, bakeryInterior.Y));

            // 2. Open a Bakery exterior door -> Bakery auto-reveals while Hotel remains 100% fogged!
            var bakeryDoor = floor1.Portals.First(p =>
                string.Equals(p.Kind, "door", StringComparison.OrdinalIgnoreCase) &&
                p.Position.X < 11.0 * ppc &&
                p.Position.Y > 17.0 * ppc);
            vm.TogglePortalClosed(scene, bakeryDoor);
            Assert.False(bakeryDoor.Closed);
            Assert.True(floor1.FogEngine.SampleAlphaAtMapPoint(bakeryInterior.X, bakeryInterior.Y) < 64);
            Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(hotelInterior.X, hotelInterior.Y));

            // Undo re-closes Bakery door AND re-fogs Bakery!
            vm.Undo();
            Assert.True(bakeryDoor.Closed);
            Assert.Equal(255, floor1.FogEngine.SampleAlphaAtMapPoint(bakeryInterior.X, bakeryInterior.Y));

            // 3. Dynamic LoS with Exterior Lit: zero indoor light leak across all 38 lights on 1F!
            scene.UseDynamicLosFog = true;
            floor1.LightingEngine!.EnsureUpdated(
                floor1.Id,
                floor1.PortalStateVersion,
                floor1.Walls,
                floor1.Portals,
                floor1.Lights,
                scene.GetEffectiveLightingParams(),
                renderDynamicLosFog: true,
                renderLightmap: false,
                includeExteriorInLos: scene.GetEffectiveLosIncludeExterior(isDmView: false));

            Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(outdoorCanal.X, outdoorCanal.Y) < 64);
            Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(hotelInterior.X, hotelInterior.Y));
            Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(bakeryInterior.X, bakeryInterior.Y));

            // Opening Bakery door in Dynamic LoS immediately reveals Bakery while Hotel stays fogged!
            vm.TogglePortalClosed(scene, bakeryDoor);
            floor1.LightingEngine.EnsureUpdated(
                floor1.Id,
                floor1.PortalStateVersion,
                floor1.Walls,
                floor1.Portals,
                floor1.Lights,
                scene.GetEffectiveLightingParams(),
                renderDynamicLosFog: true,
                renderLightmap: false,
                includeExteriorInLos: scene.GetEffectiveLosIncludeExterior(isDmView: false));

            Assert.True(floor1.LightingEngine.SampleDynamicLosFogAlpha(bakeryInterior.X, bakeryInterior.Y) < 64);
            Assert.Equal(255, floor1.LightingEngine.SampleDynamicLosFogAlpha(hotelInterior.X, hotelInterior.Y));
        });
    }

    [Fact]
    public void LowPolish_UndoableSceneFogReset_PortalBlocksLightPersistence_AndCleanDmPinJson()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                string campaignPath = Path.Combine(tempDir, "low_polish_roundtrip.dicechaos");

                string portalId;
                bool expectedBlocksLight;

                using (var vm = new MainViewModel())
                {
                    await vm.AddScenesFromFilesAsync([dcvttPath]);
                    var scene = vm.StagedScene!;
                    var floor1 = scene.Floors.Single(f => f.ShortCode == "1F");
                    await scene.SelectFloorAsync(floor1.Id);

                    // 1. HideAllFogForScene must be fully undoable (restoring Fog, UseDynamicLosFog, and Room states)
                    scene.FogEngine!.ApplyRectangle(new Rect(100, 100, 200, 200), FogPaintOperation.Reveal);
                    var room = new FogRoomRegion { Name = "Gallery", IsRevealed = true };
                    scene.Rooms.Add(room);
                    scene.UseDynamicLosFog = true;

                    vm.HideAllFogForScene(scene);
                    Assert.False(scene.UseDynamicLosFog);
                    Assert.True(scene.FogEngine.IsCompletelyHidden);
                    Assert.False(room.IsRevealed);

                    vm.Undo();
                    Assert.True(scene.UseDynamicLosFog);
                    Assert.Equal(0, scene.FogEngine.SampleAlphaAtMapPoint(200, 200));
                    Assert.True(room.IsRevealed);

                    vm.Redo();
                    Assert.False(scene.UseDynamicLosFog);
                    Assert.True(scene.FogEngine.IsCompletelyHidden);
                    Assert.False(room.IsRevealed);

                    // 2. TogglePortalBlocksLight must persist cleanly across .dicechaos save/reload
                    var portal = floor1.Portals[0];
                    portalId = portal.Id;
                    expectedBlocksLight = !portal.BlocksLightWhenClosed;
                    vm.TogglePortalBlocksLight(scene, portal);
                    Assert.Equal(expectedBlocksLight, portal.BlocksLightWhenClosed);

                    // Add a rich DM pin with ReadAloud, Tags, and WikiLinks to check [JsonIgnore] cleanliness
                    scene.DmPins.Add(new DmPinModel
                    {
                        Code = "#99",
                        Title = "Hidden Vault",
                        ReadAloud = "You hear clockwork ticking behind [[Gear Door]].",
                        Notes = "DC 18 Investigation.",
                        Tags = ["trap", "secret"],
                        LevelId = floor1.Id
                    });

                    await vm.SaveCampaignAsync(campaignPath, recordRecent: false);
                }

                // 3. Serialized .dicechaos JSON must NOT contain derived [JsonIgnore] DmPinModel properties
                string rawJson = await File.ReadAllTextAsync(campaignPath);
                Assert.DoesNotContain("\"HasReadAloud\"", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("\"HasTags\"", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("\"TagsDisplay\"", rawJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("\"HasWikiLinks\"", rawJson, StringComparison.OrdinalIgnoreCase);

                // 4. Reload campaign and confirm BlocksLightWhenClosed override persisted
                using (var vm2 = new MainViewModel())
                {
                    await vm2.LoadCampaignAsync(campaignPath, recordRecent: false);
                    var reloaded = vm2.Scenes[0];
                    await reloaded.EnsureHydratedAsync();
                    var reloadedFloor1 = reloaded.Floors.Single(f => f.ShortCode == "1F");
                    var reloadedPortal = reloadedFloor1.Portals.Single(p => p.Id == portalId);
                    Assert.Equal(expectedBlocksLight, reloadedPortal.BlocksLightWhenClosed);
                }
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    [Fact]
    public void MainViewModel_OpenStartupFilesAsync_LoadsCampaignAndDcvtt_IgnoresFlagsAndMissingPaths()
    {
        RunOnStaAsync(async () =>
        {
            string tempDir = CreateTempDir();
            try
            {
                string dcvttPath = CreateSyntheticMultiFloorDcvtt(tempDir);
                string campaignPath = Path.Combine(tempDir, "startup_test.dicechaos");

                // 1. Unknown CLI flags & missing paths return false and leave Scenes empty
                using (var vm = new MainViewModel { SuppressUserSettingsPersistence = true })
                {
                    bool handled = await vm.OpenStartupFilesAsync(
                        ["--unknown-flag", "/silent", Path.Combine(tempDir, "does_not_exist.dcvtt")],
                        recordRecent: false);
                    Assert.False(handled);
                    Assert.Empty(vm.Scenes);

                    // 2. Quoted .dcvtt path imports & stages cleanly
                    bool dcvttHandled = await vm.OpenStartupFilesAsync([$"\"{dcvttPath}\""], recordRecent: false);
                    Assert.True(dcvttHandled);
                    Assert.Single(vm.Scenes);
                    Assert.NotNull(vm.StagedScene);
                    Assert.True(vm.StagedScene!.IsDcvttScene);

                    await vm.SaveCampaignAsync(campaignPath, recordRecent: false);
                }

                // 3. Double-clicked .dicechaos file opens the saved campaign without touching real settings.json
                using (var vm2 = new MainViewModel { SuppressUserSettingsPersistence = true })
                {
                    bool campHandled = await vm2.OpenStartupFilesAsync([campaignPath], recordRecent: false);
                    Assert.True(campHandled);
                    Assert.Single(vm2.Scenes);
                    Assert.Equal(campaignPath, vm2.CurrentCampaignFilePath);
                    Assert.False(vm2.HasUnsavedChanges);
                }
            }
            finally
            {
                CleanupDir(tempDir);
            }
        });
    }

    #region Helpers & Synthetic Fixtures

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

    private static string CreateSyntheticMultiFloorDcvtt(string dir)
    {
        string path = Path.Combine(dir, "Synthetic_MultiFloor.dcvtt");
        // Map is 20x10 cells @ 80px/cell = 1600x800 px.
        // Floor 1F has vertical wall at x=10 (800px) with doorway opening y=4..6 (320..480px) and closed door at x=10,y=5.
        // Floor 1F light sits at (5,5) = (400,400) casting East to behindDoor (13,5) = (1040,400).
        // Floor 2F has directional spotlight at (6,5) cone=60deg facing East.
        string manifestJson = """
        {
          "format": "dcvtt",
          "schemaVersion": "1.0.0",
          "generator": { "app": "Dice Chaos Compass", "version": "1.0.0", "exportedAt": "2026-11-29T00:00:00Z" },
          "id": "synth-dungeon-1",
          "mode": "battlemap",
          "title": "Synthetic Funicular",
          "author": "DiceChaos",
          "thumbnail": "thumb.webp",
          "plateMode": "separate",
          "imageFormat": "webp",
          "canvas": {
            "widthCells": 20,
            "heightCells": 10,
            "pixelWidth": 1600,
            "pixelHeight": 800,
            "pixelsPerCell": 80,
            "cellScaleValue": 5,
            "cellScaleUnit": "ft",
            "grid": { "baked": false, "type": "square", "colorHex": "#CBD5E1", "opacity": 0.2 },
            "tvCalibration": { "diagonalInches": 55, "resolutionWidth": 3840, "resolutionHeight": 2160, "exactPpi": 80.11 }
          },
          "lighting": {
            "enabled": true,
            "activePresetId": "night",
            "ambientColorHex": "#162038",
            "ambientIntensity": 0.35,
            "shadowSoftness": 0.5,
            "presets": [
              { "id": "night", "name": "Blue Hour", "ambientColorHex": "#162038", "ambientIntensity": 0.35 },
              { "id": "day", "name": "Overcast", "ambientColorHex": "#D2DCE8", "ambientIntensity": 0.88 }
            ]
          },
          "activeLevelId": "lvl-1f",
          "levels": [
            {
              "id": "lvl-b1", "order": 0, "shortCode": "B1", "name": "Basement", "kind": "underground",
              "elevationFt": -12, "elevationTopFt": 0, "isTransparent": false, "defaultVisible": false,
              "images": { "player": "floors/01_B1.webp" },
              "vtt": { "walls": [], "portals": [], "lights": [] },
              "dmNotes": [
                { "id": "n-b1", "pinNumber": 1, "floorNumber": 1, "x": 3, "y": 3, "badge": "SECRET", "title": "Cistern", "body": "Link to [[Entry Door]]", "colorHex": "#10B981", "revealedToPlayers": false }
              ]
            },
            {
              "id": "lvl-1f", "order": 1, "shortCode": "1F", "name": "Ground Hall", "kind": "ground",
              "elevationFt": 0, "elevationTopFt": 12, "isTransparent": false, "defaultVisible": true,
              "images": { "player": "floors/02_1F.webp", "daylight": "floors/02_1F_day.webp", "dmReference": "floors/02_1F_dm.webp" },
              "vtt": {
                "walls": [
                  { "a": { "x": 10, "y": 0 }, "b": { "x": 10, "y": 4 }, "blocksLight": true, "blocksMove": true, "source": "wall" },
                  { "a": { "x": 10, "y": 6 }, "b": { "x": 10, "y": 10 }, "blocksLight": true, "blocksMove": true, "source": "wall" }
                ],
                "portals": [
                  { "id": "p-door-1", "kind": "door", "position": { "x": 10, "y": 5 }, "bounds": [{ "x": 10, "y": 4 }, { "x": 10, "y": 6 }], "rotationRad": 1.5708, "widthCells": 2.0, "closed": true, "locked": false, "blocksLightWhenClosed": true }
                ],
                "lights": [
                  { "id": "lt-1", "name": "Hall Lantern", "position": { "x": 5, "y": 5 }, "range": 10, "intensity": 1.12, "colorHex": "#FFB854", "castShadows": true, "coneAngleDeg": 360, "directionRad": 0, "flicker": true }
                ]
              },
              "dmNotes": [
                { "id": "n-1f-sec", "pinNumber": 2, "floorNumber": 2, "x": 14, "y": 5, "badge": "TRAP", "title": "Hidden Ambush", "body": "DC 15 Trap", "readAloud": "Shadows stir ahead.", "tags": ["trap", "boss"], "colorHex": "#FF4757", "revealedToPlayers": false },
                { "id": "n-1f-pub", "pinNumber": 3, "floorNumber": 2, "x": 5, "y": 4, "badge": "LORE", "title": "Entry Door", "body": "Brass Plaque", "colorHex": "#00E5FF", "revealedToPlayers": true }
              ]
            },
            {
              "id": "lvl-2f", "order": 2, "shortCode": "2F", "name": "Upper Mezzanine", "kind": "upper",
              "elevationFt": 12, "elevationTopFt": 24, "isTransparent": true, "defaultVisible": false,
              "images": { "player": "floors/03_2F.webp" },
              "vtt": {
                "walls": [],
                "portals": [],
                "lights": [
                  { "id": "lt-spot", "name": "Searchlight", "position": { "x": 6, "y": 5 }, "range": 5, "intensity": 1.0, "colorHex": "#00E5FF", "castShadows": true, "coneAngleDeg": 60, "directionRad": 0, "flicker": false }
                ]
              },
              "dmNotes": []
            },
            {
              "id": "lvl-roof", "order": 3, "shortCode": "ROOF", "name": "Roofline", "kind": "roof",
              "elevationFt": 24, "elevationTopFt": 36, "isTransparent": true, "defaultVisible": false,
              "images": { "player": "floors/04_ROOF.webp" },
              "vtt": { "walls": [], "portals": [], "lights": [] },
              "dmNotes": []
            }
          ]
        }
        """;

        WriteRawDcvttZip(path, manifestJson, new Dictionary<string, byte[]>
        {
            ["thumb.webp"] = EncodeSolidWebp(256, 128, new SKColor(18, 26, 44, 255)),
            ["floors/01_B1.webp"] = EncodeSolidWebp(1600, 800, new SKColor(15, 22, 34, 255)),
            ["floors/02_1F.webp"] = EncodeSolidWebp(1600, 800, new SKColor(28, 36, 52, 255)),
            ["floors/02_1F_day.webp"] = EncodeSolidWebp(1600, 800, new SKColor(80, 96, 120, 255)),
            ["floors/02_1F_dm.webp"] = EncodeSolidWebp(1600, 800, new SKColor(52, 24, 34, 255)),
            ["floors/03_2F.webp"] = EncodeSolidWebp(1600, 800, new SKColor(0, 0, 0, 0)),
            ["floors/04_ROOF.webp"] = EncodeSolidWebp(1600, 800, new SKColor(0, 0, 0, 0))
        });

        return path;
    }

    private static string CreateSyntheticWorldAtlasDcvtt(string dir)
    {
        string path = Path.Combine(dir, "World_Atlas.dcvtt");
        string json = """
        {
          "format": "dcvtt",
          "schemaVersion": "1.0.0",
          "generator": { "app": "Dice Chaos Compass", "version": "1.0.0", "exportedAt": "2026-11-29T00:00:00Z" },
          "id": "atlas-1",
          "mode": "world",
          "title": "Sword Coast Atlas",
          "author": "DiceChaos",
          "thumbnail": "thumb.webp",
          "plateMode": "stacked",
          "imageFormat": "webp",
          "canvas": {
            "widthCells": 20,
            "heightCells": 10,
            "pixelWidth": 2000,
            "pixelHeight": 1000,
            "pixelsPerCell": 100,
            "cellScaleValue": 6,
            "cellScaleUnit": "miles",
            "grid": { "baked": true, "type": "hex_pointy", "colorHex": "#FFFFFF", "opacity": 0.25 }
          },
          "lighting": { "enabled": false, "activePresetId": "", "ambientColorHex": "#FFFFFF", "ambientIntensity": 1.0, "shadowSoftness": 0.5, "presets": [] },
          "activeLevelId": "realm-1",
          "levels": [
            {
              "id": "realm-1", "order": 0, "shortCode": "MAP", "name": "Overworld", "kind": "ground",
              "elevationFt": 0, "elevationTopFt": 12, "isTransparent": false, "defaultVisible": true,
              "images": { "player": "floors/01_MAP.webp" }
            }
          ],
          "world": {
            "themeId": "antique_parchment",
            "scaleBar": { "unit": "miles", "milesPerCell": 6 },
            "travelMode": "walk",
            "subMapPins": [
              { "id": "sp1", "label": "Silverhaven", "x": 10, "y": 5, "targetKind": "battlemap", "linkedDocTitle": "Synthetic Funicular", "colorHex": "#00E5FF" }
            ],
            "labels": [
              { "id": "lbl-pub", "text": "Silverhaven", "x": 10, "y": 5, "category": "city", "dmOnly": false, "levelId": "realm-1" },
              { "id": "lbl-dm", "text": "Hidden LichesVault", "x": 15, "y": 7, "category": "secret", "dmOnly": true, "levelId": "realm-1" }
            ]
          }
        }
        """;

        WriteRawDcvttZip(path, json, new Dictionary<string, byte[]>
        {
            ["thumb.webp"] = EncodeSolidWebp(256, 128, new SKColor(60, 50, 35, 255)),
            ["floors/01_MAP.webp"] = EncodeSolidWebp(2000, 1000, new SKColor(210, 195, 160, 255))
        });

        return path;
    }

    private static void WriteRawDcvttZip(string zipPath, string manifestJson, Dictionary<string, byte[]> binaryEntries)
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        var mEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
        using (var ms = mEntry.Open())
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(manifestJson);
            ms.Write(utf8);
        }

        foreach (var kv in binaryEntries)
        {
            var entry = zip.CreateEntry(kv.Key, CompressionLevel.NoCompression);
            using var es = entry.Open();
            es.Write(kv.Value);
        }
    }

    private static string CreateSyntheticEnclosedBuildingDcvtt(string dir)
    {
        string path = Path.Combine(dir, "Synthetic_EnclosedBuilding.dcvtt");
        // Map is 20x12 cells @ 80px/cell = 1600x960 px.
        // 1F (ground) has a sealed rectangular building from (4,2) to (12,8):
        //   - Left wall has a closed window (x=4, y=4..6, blocksLightWhenClosed=false)
        //   - Right wall has a closed door (x=12, y=4..6, blocksLightWhenClosed=true)
        //   - Bright indoor lamp at (8,5) inside the building!
        // B1 (underground) has 1 wall & 1 light.
        string manifestJson = """
        {
          "format": "dcvtt",
          "schemaVersion": "1.0.0",
          "generator": { "app": "Dice Chaos Compass", "version": "1.0.0", "exportedAt": "2026-12-12T00:00:00Z" },
          "id": "synth-enclosed-01",
          "mode": "battlemap",
          "title": "Courtyard & Sealed Tavern",
          "author": "QA Suite",
          "thumbnail": "thumb.webp",
          "plateMode": "separate",
          "imageFormat": "webp",
          "canvas": {
            "widthCells": 20,
            "heightCells": 12,
            "pixelWidth": 1600,
            "pixelHeight": 960,
            "pixelsPerCell": 80,
            "cellScaleValue": 5,
            "cellScaleUnit": "ft",
            "grid": { "baked": false, "type": "square", "colorHex": "#FFFFFF", "opacity": 0.2 }
          },
          "lighting": {
            "enabled": true,
            "activePresetId": "night",
            "ambientColorHex": "#101830",
            "ambientIntensity": 0.35,
            "shadowSoftness": 0.5,
            "presets": [
              { "id": "night", "name": "Night", "ambientColorHex": "#101830", "ambientIntensity": 0.35 }
            ]
          },
          "activeLevelId": "lv_1f",
          "levels": [
            {
              "id": "lv_b1",
              "order": 0,
              "shortCode": "B1",
              "name": "Cellar",
              "kind": "underground",
              "elevationFt": -12,
              "elevationTopFt": 0,
              "isTransparent": false,
              "defaultVisible": false,
              "images": { "player": "levels/b1.webp" },
              "vtt": {
                "walls": [
                  { "a": { "x": 10, "y": 0 }, "b": { "x": 10, "y": 12 }, "blocksLight": true, "blocksMove": true, "source": "wall" }
                ],
                "portals": [],
                "lights": [
                  { "id": "lb1", "name": "Cellar Torch", "position": { "x": 5, "y": 6 }, "range": 5, "intensity": 1.0, "colorHex": "#FFB854", "castShadows": true, "coneAngleDeg": 360, "directionRad": 0, "flicker": false }
                ]
              }
            },
            {
              "id": "lv_1f",
              "order": 1,
              "shortCode": "1F",
              "name": "Courtyard",
              "kind": "ground",
              "elevationFt": 0,
              "elevationTopFt": 12,
              "isTransparent": false,
              "defaultVisible": true,
              "images": { "player": "levels/1f.webp" },
              "vtt": {
                "walls": [
                  { "a": { "x": 4, "y": 2 }, "b": { "x": 12, "y": 2 }, "blocksLight": true, "blocksMove": true, "source": "wall" },
                  { "a": { "x": 4, "y": 8 }, "b": { "x": 12, "y": 8 }, "blocksLight": true, "blocksMove": true, "source": "wall" },
                  { "a": { "x": 4, "y": 2 }, "b": { "x": 4, "y": 4 }, "blocksLight": true, "blocksMove": true, "source": "wall" },
                  { "a": { "x": 4, "y": 6 }, "b": { "x": 4, "y": 8 }, "blocksLight": true, "blocksMove": true, "source": "wall" },
                  { "a": { "x": 12, "y": 2 }, "b": { "x": 12, "y": 4 }, "blocksLight": true, "blocksMove": true, "source": "wall" },
                  { "a": { "x": 12, "y": 6 }, "b": { "x": 12, "y": 8 }, "blocksLight": true, "blocksMove": true, "source": "wall" }
                ],
                "portals": [
                  {
                    "id": "win_west",
                    "kind": "window",
                    "position": { "x": 4, "y": 5 },
                    "bounds": [ { "x": 4, "y": 4 }, { "x": 4, "y": 6 } ],
                    "rotationRad": 1.570796,
                    "widthCells": 2.0,
                    "closed": true,
                    "locked": false,
                    "blocksLightWhenClosed": false
                  },
                  {
                    "id": "door_east",
                    "kind": "door",
                    "position": { "x": 12, "y": 5 },
                    "bounds": [ { "x": 12, "y": 4 }, { "x": 12, "y": 6 } ],
                    "rotationRad": 1.570796,
                    "widthCells": 2.0,
                    "closed": true,
                    "locked": false,
                    "blocksLightWhenClosed": true
                  }
                ],
                "lights": [
                  { "id": "indoor_lamp", "name": "Tavern Chandelier", "position": { "x": 8, "y": 5 }, "range": 10, "intensity": 1.2, "colorHex": "#FFCC66", "castShadows": true, "coneAngleDeg": 360, "directionRad": 0, "flicker": false }
                ]
              }
            }
          ]
        }
        """;

        WriteRawDcvttZip(path, manifestJson, new Dictionary<string, byte[]>
        {
            ["thumb.webp"] = EncodeSolidWebp(160, 96, new SKColor(35, 50, 70, 255)),
            ["levels/b1.webp"] = EncodeSolidWebp(1600, 960, new SKColor(28, 22, 34, 255)),
            ["levels/1f.webp"] = EncodeSolidWebp(1600, 960, new SKColor(52, 74, 58, 255))
        });
        return path;
    }

    private static byte[] EncodeSolidWebp(int w, int h, SKColor color)
    {
        using var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(color);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Webp, 90);
        return data.ToArray();
    }

    private static string CreateTempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), $"DiceChaosDcvttTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }

    private static void CleanupDir(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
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

    #endregion
}
