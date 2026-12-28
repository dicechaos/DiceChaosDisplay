# Dice Chaos Display — Complete Front-End & Back-End Architecture Blueprint

> **Document Purpose:** Code-verified, read-only architectural reference covering **every file (57 files / 22,798 lines)** across the **Dice Chaos Display** codebase (`v1.1.0-beta.1`, `.NET 10` / WPF / SkiaSharp / LibVLCSharp on Windows `x64`). Use this guide to onboard quickly, trace data and render flows, honor non-negotiable invariants, and locate the exact files to edit for bug fixes and new features.
>
> **Audit Methodology:** Synthesized from 6 specialized read-only code review passes: *(1) System & Lifecycle Architect*, *(2) WPF Front-End & Touch Specialist*, *(3) Canvas & Graphics Pipeline Engineer*, *(4) VTT Lighting & Fog Engine Architect*, *(5) MVVM State & Storage Architect*, and *(6) QA & Invariants Reviewer*.

---

## Table of Contents

1. [System Architecture Overview](#1-system-architecture-overview)
2. [Complete Repository File & Module Inventory](#2-complete-repository-file--module-inventory)
3. [Front-End Architecture (WPF Views, Themes, Touch & Dual-Window Shell)](#3-front-end-architecture-wpf-views-themes-touch--dual-window-shell)
4. [Canvas, Graphics Pipeline & Display Calibration](#4-canvas-graphics-pipeline--display-calibration)
5. [Back-End Core Engines (Fog, Dynamic Lighting, Multi-Floor & Performance)](#5-back-end-core-engines-fog-dynamic-lighting-multi-floor--performance)
6. [State Management, Data Contracts & Storage](#6-state-management-data-contracts--storage)
7. [Application Lifecycle, Self-Updater, Dialogs & CI/CD Pipeline](#7-application-lifecycle-self-updater-dialogs--cicd-pipeline)
8. [Automated Test Suite Coverage Matrix](#8-automated-test-suite-coverage-matrix)
9. [Critical Invariants, Footguns & Tech-Debt Watchlist](#9-critical-invariants-footguns--tech-debt-watchlist)
10. [Bug-Fix & Feature Extension Cookbook ("Where to Edit For…")](#10-bug-fix--feature-extension-cookbook-where-to-edit-for)

---

## 1. System Architecture Overview

**Dice Chaos Display** is a local-first, offline-capable Windows desktop application (`net10.0-windows`, `UseWPF=true`, `AllowUnsafeBlocks=true`, Per-Monitor V2 DPI aware) using an **MVVM + Custom GPU/SkiaSharp Viewport** architecture with **strict dual-screen spoiler isolation**:

- **Front End (Presentation & Canvas Layer):** Two coordinated WPF windows sharing one `MainViewModel`:
  - **`MainWindow` (DM Control Screen):** Full dark-themed tabletop studio with menus, contextual tool strip, 12-tool rail, floating multi-floor `FLR` switcher, collapsible scene strip, 4-tab inspector dock, touch density scaling, and an interactive `MapViewportControl` (`IsDmView="True"`).
  - **`PlayerWindow` (Zero-Spoiler Player TV):** Borderless secondary-display window (or smart 16:9 single-monitor floating preview) hosting a read-only `MapViewportControl` (`IsDmView="False"`) underneath a rotatable overlay container for Blackout/Standby Splash, Art Handouts, and Live On-TV 1-Inch Physical Calibration shapes.
- **Back End (State, Engines, Formats & Platform Layer):**
  - **MVVM State Orchestration:** `MainViewModel` owns the active `CampaignProject`, `StagedScene` (DM), `LiveTvScene` (TV), cameras, tools, monitor/calibration profiles, performance budgets, and update notifications; each `SceneViewModel` owns asset hydration, unified Undo/Redo, and per-floor `DcvttFloorRuntime` instances.
  - **Core Real-Time Engines:** Zero-copy SkiaSharp `WriteableBitmap` pipelines (`FogEngine`, `DynamicLightingEngine`, `WallAwareFogService`), frustum-culled 2048px GPU tile pyramids (`MapAssetService`), dual airspace-free video playback (`VideoMapService`), and hardware-aware `PerformanceProfileService` budgets.
  - **Persistence & Importers:** `.dicechaos` JSON campaigns (inline Base64 PNG fog masks, relative media paths), `%LocalAppData%\DiceChaosDisplay\settings.json`, `.dcvtt` (`v1.0.0`) multi-floor ZIP bundles, `.dd2vtt`/`.uvtt`/`.df2vtt` imports, and SHA-256-verified GitHub Releases self-updater (`GitHubUpdateService`).

```mermaid
flowchart TD
    subgraph FE["FRONT END — WPF Presentation & Input Layer"]
        MW["MainWindow (DM Control Screen)"]
        PW["PlayerWindow (Player TV / Floating Preview)"]
        DLG["Secondary Dialogs (UpdateDialog, CampaignPromptDialog, ShortcutsWindow)"]
        THM["Themes & Converters (DarkControls, Icons, TouchThemeService, InverseBoolConverter)"]
        TGP["TouchGestureProcessor (2-Finger Pinch/Pan & 480ms Long-Press)"]
    end

    subgraph REND["RENDERING BRIDGE — Custom Canvas & Calibration"]
        MVC_DM["MapViewportControl (IsDmView = true)"]
        MVC_TV["MapViewportControl (IsDmView = false)"]
        GR["GridRenderer & GridGeometryCache"]
        TOR["TacticalOverlayRenderer (AoEs, Glow Rings, Ruler, Pings)"]
        VPM["ViewportMath (Screen <-> Map <-> TV Matrix)"]
        DCS["DisplayCalibrationService (Win32 Monitors, PerMonitorV2, 1-Inch PPI)"]
    end

    subgraph VM["BACK END — MVVM State & Orchestration"]
        MVM["MainViewModel (Campaign, Cameras, Tools, Repaint Isolation, Updates)"]
        SVM["SceneViewModel (Hydration, Composite Stack, Unified Undo/Redo)"]
        DFR["DcvttFloorRuntime (Isolated Per-Floor Walls, Portals, Lights, Engines)"]
    end

    subgraph ENG["BACK END — Core Graphics, VTT & Media Engines"]
        FOG["FogEngine (SkiaSharp Zero-Copy WriteableBitmap + Brotli Undo)"]
        WAF["WallAwareFogService (512px Barrier Grid + BFS Exterior/Door Reveal)"]
        DLE["DynamicLightingEngine (2D Visibility Raycast + Localized Door Cache + LoS)"]
        MAS["MapAssetService (2048px Frozen GPU Tile Pyramid + Transparent Culling)"]
        VMS["VideoMapService (WPF MediaPlayer + LibVLC Offscreen RV32)"]
        PPS["PerformanceProfileService (Auto / Balanced / Eco / Static Lights)"]
    end

    subgraph IO["BACK END — Data Models, Importers & Platform"]
        MOD["Models (CampaignProject, DcvttModels, TacticalElements, GridSettings, Enums)"]
        CSS["CampaignStorageService (.dicechaos JSON + LocalAppData settings.json)"]
        DIS["DcvttImportService (.dcvtt v1.0.0 ZIP) & UvttImportService (.dd2vtt/.uvtt)"]
        GUS["GitHubUpdateService (GitHub API + SHA-256 + apply_update.ps1)"]
    end

    MW --> MVC_DM
    PW --> MVC_TV
    MW --> DLG
    THM --> MW
    THM --> PW
    TGP --> MVC_DM

    MVC_DM --> GR
    MVC_DM --> TOR
    MVC_DM --> VPM
    MVC_TV --> GR
    MVC_TV --> TOR
    MVC_TV --> VPM

    MW <--> MVM
    PW <--> MVM
    MVC_DM <--> MVM
    MVC_TV <--> MVM
    MVM --> DCS
    MVM --> PPS
    MVM --> GUS
    MVM --> CSS
    MVM --> SVM
    SVM --> DFR
    SVM --> DIS
    SVM --> MAS
    SVM --> VMS
    SVM --> FOG
    DFR --> FOG
    DFR --> DLE
    MVM --> WAF
    DLE --> WAF
    SVM --> MOD
    CSS --> MOD
    DIS --> MOD
```

### Runtime & NuGet Stack (`DiceChaosDisplay.csproj`)

| Component | Version / Value | Purpose |
| :--- | :--- | :--- |
| Target Framework | `net10.0-windows` (`UseWPF=true`, `WinExe`) | Native Windows x64 WPF desktop runtime |
| `SkiaSharp` | `4.156.0` | High-speed 2D decode/tile slicing, zero-copy `FogEngine`, `WallAwareFogService`, `DynamicLightingEngine`, `AppIconGenerator` |
| `LibVLCSharp` | `3.10.2` | Managed wrapper for offscreen hardware-decoded video maps (`.webm`, `.mkv`, fallback) |
| `VideoLAN.LibVLC.Windows` | `3.0.24` | Bundled native `libvlc/win-x64` DLLs & codecs (zero external VLC install required) |
| DPI Awareness (`app.manifest`) | `PerMonitorV2, PerMonitor` (`true/pm`) | Exact physical 1-inch miniature calibration across heterogeneous DPI displays |
| Unsafe Code | `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` | Pointer-level BGRA pixel scans (`MapAssetService` culling, `FogEngine`, LibVLC staging buffer copies) |
| License | `GPL-3.0-only` | Open-source license; user campaigns/assets belong 100% to the user |

---

## 2. Complete Repository File & Module Inventory

Exact verified inventory of all **57 non-build files (22,798 lines)** as of `v1.1.0-beta.1` (excluding `bin/`, `obj/`, `publish/`, `Releases/`, `.git/`, and binary assets in `Assets/` and `docs/screenshots/`):

### A. Bootstrap, Build, Installer, Manifest & CI/CD (8 files)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [App.xaml](../App.xaml) | 21 | Shell | Entry `StartupUri="MainWindow.xaml"`, merges `Icons.xaml` & `DarkControls.xaml`, registers 6 global value converters |
| [App.xaml.cs](../App.xaml.cs) | 13 | Shell | Partial `App` class (startup CLI args handled in `MainWindow.Loaded` via `MainViewModel.OpenStartupFilesAsync`) |
| [app.manifest](../app.manifest) | 10 | Platform | Declares Per-Monitor V2 DPI awareness (`PerMonitorV2, PerMonitor`); non-elevated default |
| [AssemblyInfo.cs](../AssemblyInfo.cs) | 10 | Platform | Standard WPF `ThemeInfo` assembly attribute |
| [DiceChaosDisplay.csproj](../DiceChaosDisplay.csproj) | 44 | Build | `.NET 10` WPF project config, `1.1.0-beta.3` version metadata, Win32/pack icon resources, excludes `Tests\**`, NuGet refs |
| [installer/DiceChaosDisplay.iss](../installer/DiceChaosDisplay.iss) | 85 | Installer | Inno Setup 6 Windows x64 installer (`DiceChaosDisplay-<tag>-setup.exe`): per-user default (`PrivilegesRequired=lowest`, optional all-users), Start Menu/Desktop icons, `.dicechaos`/`.dcvtt` `HKA` file associations |
| [.github/workflows/ci.yml](../.github/workflows/ci.yml) | 90 | CI/CD | Runs Release `dotnet test` on push/PR; on `v*` tags publishes self-contained `win-x64` ZIP + Inno Setup `setup.exe` + dual-entry `SHA256SUMS.txt` + GitHub Release |
| [Tests/DiceChaosDisplay.Tests.csproj](../Tests/DiceChaosDisplay.Tests.csproj) | 24 | Tests | xUnit `2.9.2` + `Microsoft.NET.Test.Sdk 17.12.0` test project referencing `DiceChaosDisplay.csproj` |

### B. Front-End WPF Windows, Dialogs, Themes & Converters (14 files — 4,849 lines)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [MainWindow.xaml](../MainWindow.xaml) | 1,861 | Front End | Complete DM Control Screen layout (Header/Menus/TV Bar, Contextual Tool Strip, Left Tool Rail, FLR Rail, Canvas, Scene Strip, 4-Tab Inspector, Status Bar) |
| [MainWindow.xaml.cs](../MainWindow.xaml.cs) | 1,237 | Front End | DM window lifecycle, responsive brand badge, `dicechaos.com` prompt, drag-and-drop, global hotkeys, `PlayerWindow` hosting, `Window_Closing` save/exit machine |
| [PlayerWindow.xaml](../PlayerWindow.xaml) | 87 | Front End | Zero-spoiler Player TV layout: `TvViewport` (`IsDmView="False"`) + rotatable Blackout/Standby, Handout Presenter, and 1-Inch Calibration Overlay |
| [PlayerWindow.xaml.cs](../PlayerWindow.xaml.cs) | 127 | Front End | Smart Single-Monitor Floating Preview vs. Secondary Borderless Fullscreen placement, preview title sync, `Esc`/`F12`/`B` hotkeys |
| [Views/ShortcutsWindow.xaml](../Views/ShortcutsWindow.xaml) | 319 | Front End | Unified `F1` Help window: 2-column Controls/Touch cheat sheet + full-width green `PerformanceTipsCard` for older laptops & tablets |
| [Views/ShortcutsWindow.xaml.cs](../Views/ShortcutsWindow.xaml.cs) | 34 | Front End | `ShortcutsWindow(bool focusPerformanceTips = false)` with auto-scroll to `PerformanceTipsCard` and `Esc`/`F1`/`Enter` close |
| [Views/UpdateDialog.xaml](../Views/UpdateDialog.xaml) | 109 | Front End | Dark GitHub update dialog with BETA badge, channel checkbox, release notes viewer, download/SHA-256 progress bar, skip & install actions |
| [Views/UpdateDialog.xaml.cs](../Views/UpdateDialog.xaml.cs) | 274 | Front End | Async update check, cancellable download/staging progress reporting, skip tag return, `ReadyStagedUpdate` output |
| [Views/CampaignPromptDialog.xaml](../Views/CampaignPromptDialog.xaml) | 65 | Front End | Dark-themed 2- or 3-button modal confirmation dialog (Save-on-Exit, Clean Exit, `dicechaos.com` website prompt) |
| [Views/CampaignPromptDialog.xaml.cs](../Views/CampaignPromptDialog.xaml.cs) | 76 | Front End | `CampaignPromptChoice` enum (`Cancel`, `SaveAndContinue`, `DiscardAndContinue`) and optional positive emerald primary styling |
| [Themes/DarkControls.xaml](../Themes/DarkControls.xaml) | 540 | Front End | 12 `DynamicResource` touch tokens, 13 dark palette brushes, and custom templates for all WPF controls |
| [Themes/Icons.xaml](../Themes/Icons.xaml) | 29 | Front End | 22 vector `Geometry` icon paths (`24×24` viewbox: 12 tool icons + 10 utility icons) |
| [InverseBoolConverter.cs](../InverseBoolConverter.cs) | 81 | Front End | 5 custom `IValueConverter`s: `InverseBoolConverter`, `EnumMatchToBoolConverter`, `EnumMatchToVisibilityConverter`, `NotNullToVisibilityConverter`, `HexToSolidBrushConverter` |
| [Services/TouchThemeService.cs](../Services/TouchThemeService.cs) | 67 | Front End | Live Desktop vs. Touch resource dictionary updater across all 12 `Ui*` `DynamicResource` sizing tokens |

### C. Custom Canvas & Rendering Controls (3 files — 3,332 lines)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [Controls/MapViewportControl.cs](../Controls/MapViewportControl.cs) | 2,676 | Rendering | Unified GPU-transformed DM & Player TV canvas: Z-order `OnRender`, multi-touch/mouse/stylus/keyboard input, hit-testing, wall/glyph caches, 3×3 grid matcher, context menus |
| [Controls/GridRenderer.cs](../Controls/GridRenderer.cs) | 278 | Rendering | Cached vector grid renderer (`Square`, `HexPointyTop`, `HexFlatTop`, `LatLon`), `GridGeometryCache`, and `ParsedColorCache` |
| [Controls/TacticalOverlayRenderer.cs](../Controls/TacticalOverlayRenderer.cs) | 378 | Rendering | Renders 5e AoE shapes (`Sphere`, `Cone`, `Cube`, `Line`), under-miniature glow rings & auras, numbered tokens, pencil strokes, ruler, sonar pings, and screen-scaled pills |

### D. MVVM ViewModels (4 files — 3,919 lines)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [ViewModels/MainViewModel.cs](../ViewModels/MainViewModel.cs) | 2,498 | Back End (VM) | Central application state: scenes, staged/live TV decoupling, cameras, tools, repaint isolation (`ViewportRepaintTarget`), handouts, touch/perf/update prefs, campaign I/O |
| [ViewModels/SceneViewModel.cs](../ViewModels/SceneViewModel.cs) | 1,223 | Back End (VM) | Per-scene runtime lifecycle: hydration/dehydration, multi-floor `.dcvtt` stacks & LRU plate eviction, unified Undo/Redo (`SceneHistoryEntry`), spoiler-filtered getters |
| [ViewModels/DcvttFloorRuntime.cs](../ViewModels/DcvttFloorRuntime.cs) | 145 | Back End (VM) | Isolated per-floor runtime state inside a `.dcvtt` bundle (own `FogEngine`, `DynamicLightingEngine`, walls, portals, lights, plate caches, LRU timestamp) |
| [ViewModels/MvvmPrimitives.cs](../ViewModels/MvvmPrimitives.cs) | 53 | Back End (VM) | Lightweight `ObservableObject` (`INotifyPropertyChanged`) and `RelayCommand` (`ICommand`) |

### E. Back-End Engines, Services & Platform Modules (14 files — 5,708 lines)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [Services/FogEngine.cs](../Services/FogEngine.cs) | 535 | Engine | Zero-copy SkiaSharp `WriteableBitmap` fog engine, feathered painting, Brotli-compressed 25-step undo/redo, full-scan coverage check, Base64 PNG persistence |
| [Services/WallAwareFogService.cs](../Services/WallAwareFogService.cs) | 396 | Engine | Pooled 512px barrier grid rasterization, 4-connected BFS `ComputeExteriorMask`, portal side probes, connected room flood reveal, 2-ring barrier dilation |
| [Services/DynamicLightingEngine.cs](../Services/DynamicLightingEngine.cs) | 766 | Engine | Lazy lightmap & `DynamicLosFogBitmap`, 2D visibility polygon raycaster, localized dirty-radius door recomputation, spotlight cones, flicker, zero-leak `Exterior Lit` LoS |
| [Services/MapAssetService.cs](../Services/MapAssetService.cs) | 394 | Engine | Async SkiaSharp `Bgra8888/Premul` decoder, display-aware Eco resolution capping, 2048px frozen GPU tile pyramid, transparent-tile culling & tight bounding-box trimming |
| [Services/VideoMapService.cs](../Services/VideoMapService.cs) | 454 | Engine | Dual airspace-free video engine: WPF `MediaPlayer`/`DrawingBrush` (MP4 primary) + LibVLC offscreen `RV32` callback `WriteableBitmap` (WebM/MKV & fallback) |
| [Services/PerformanceProfileService.cs](../Services/PerformanceProfileService.cs) | 123 | Engine | Hardware probing (RAM, cores, WPF render tier), `Auto`/`Balanced`/`LowPowerEco` + `StaticLights` `PerformanceBudget`, display-aware `ResolveMaxPlateDimension` |
| [Services/ViewportMath.cs](../Services/ViewportMath.cs) | 224 | Math | `MapToScreen`/`ScreenToMap` matrices across `0°/90°/180°/270°`, cursor zoom, touch pinch/pan anchor preservation, 5e & world overland ruler math |
| [Services/DisplayCalibrationService.cs](../Services/DisplayCalibrationService.cs) | 481 | Platform | Win32 P/Invoke monitor enumeration, EDID/friendly names, Per-Monitor V2 DPI queries, borderless vs. floating preview placement, 1-inch PPI & zoom math |
| [Services/TouchGestureProcessor.cs](../Services/TouchGestureProcessor.cs) | 199 | Input | Pure timer-free multi-touch state machine: 2-finger pinch/pan midpoint & scale, 220ms staggered single-stroke rollback, sticky lift suppression, 480ms/12-DIP long-press |
| [Services/DcvttImportService.cs](../Services/DcvttImportService.cs) | 420 | Storage | `.dcvtt` (`v1.0.0`) ZIP inspector, schema & path-traversal validator, cell→pixel VTT converter, bottom-up floor sorting & alpha composite stack resolver |
| [Services/UvttImportService.cs](../Services/UvttImportService.cs) | 93 | Storage | `.dd2vtt`/`.uvtt`/`.df2vtt` JSON parser, Base64 image extraction, `PixelsPerCell` grid alignment, wall & portal polyline scaling |
| [Services/CampaignStorageService.cs](../Services/CampaignStorageService.cs) | 227 | Storage | `.dicechaos` v2 JSON save/load with relative asset path normalization + `%LocalAppData%\DiceChaosDisplay\settings.json` (`AppUserSettings`) persistence |
| [Services/GitHubUpdateService.cs](../Services/GitHubUpdateService.cs) | 796 | Platform | `AppSemVer`, GitHub Releases API client (beta/stable), trusted HTTPS host check, SHA-256 verification, ZIP-slip defense, `apply_update.ps1` generator & launcher |
| [Services/AppIconGenerator.cs](../Services/AppIconGenerator.cs) | 898 | Tooling | Offline/test-only SkiaSharp procedural icon generator emitting multi-frame transparent `.ico`, 256/1024 `.png`, `.svg`, and comparison sheets |

### F. Data Models (7 files — 1,105 lines)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [Models/CampaignProject.cs](../Models/CampaignProject.cs) | 149 | Model | `CampaignProject` (`SchemaVersion = 2`), `MapScene`, `HandoutItemModel`, `TvDisplayProfile` |
| [Models/DcvttModels.cs](../Models/DcvttModels.cs) | 536 | Model | 19 `.dcvtt` v1.0.0 JSON DTOs + pixel-space runtime models (`RuntimeWallSegment`, `RuntimePortalModel`, `RuntimeLightModel`, `DcvttFloorStatePersistence`) |
| [Models/TacticalElements.cs](../Models/TacticalElements.cs) | 137 | Model | `PencilStrokeModel`, `AoeTemplateModel`, `TokenMarkerModel`, `DmPinModel` (with `ReadAloud`, `Tags`, `RevealedToPlayers`, `HasWikiLinks`) |
| [Models/GridSettings.cs](../Models/GridSettings.cs) | 101 | Model | `Point2D` readonly record struct + `GridSettings` (`GridType`, `PixelsPerCell`, offsets, opacity, `FeetPerCell`, `CellScaleUnit`, `DiagonalRule`) |
| [Models/Enums.cs](../Models/Enums.cs) | 67 | Model | 8 domain enums (`DmToolMode`, `FogPaintOperation`, `GridType`, `DiagonalRule`, `AoeShape`, `TokenMarkerKind`, `TvSyncMode`, `SceneMediaType`) |
| [Models/UvttDocument.cs](../Models/UvttDocument.cs) | 63 | Model | `.dd2vtt`/`.uvtt` JSON deserialization DTOs (`UvttDocument`, `UvttResolution`, `UvttPoint`, `UvttPortal`) |
| [Models/FogRoomRegion.cs](../Models/FogRoomRegion.cs) | 56 | Model | 1-Click pre-pped dungeon room polygon (`Name`, `Points`, `IsRevealed`, computed `Centroid`) |

### G. Automated Test Suites & Documentation (8 files — 3,706 lines)

| File | Lines | Layer | Role |
| :--- | ---: | :--- | :--- |
| [Tests/DcvttIntegrationTests.cs](../Tests/DcvttIntegrationTests.cs) | 1,178 | Tests | 9 `[Fact]` tests: `.dcvtt` schema/ZIP security, lazy decoding, per-floor VTT & lighting, spoiler isolation, TV calibration, World Atlas, wall-aware fog, Berlin real-bundle E2E |
| [Tests/EngineAnd8KStressTests.cs](../Tests/EngineAnd8KStressTests.cs) | 591 | Tests | 11 methods (17 cases): `ViewportMath`, DPI 1-inch scale (96–192 DPI), 8K Fog benchmark, 8K tile pyramid, UVTT/campaign round-trip, ICO validation, Undo/Redo, Player TV toggle |
| [Tests/UxAndTouchInteractionTests.cs](../Tests/UxAndTouchInteractionTests.cs) | 487 | Tests | 6 methods (9 cases): touch pinch/pan & long-press state machine, `TouchThemeService`, branding & menu structure, polygon drafts, `WriteableBitmap` non-freeze render test |
| [Tests/GitHubUpdateTests.cs](../Tests/GitHubUpdateTests.cs) | 404 | Tests | 5 `[Fact]` tests: `AppSemVer`, beta/stable/offline/403 API checks, SHA-256 & ZIP-slip security, real PowerShell `apply_update.ps1` E2E, `UpdateDialog` & skip |
| [Tests/PerformanceOptimizationTests.cs](../Tests/PerformanceOptimizationTests.cs) | 314 | Tests | 5 `[Fact]` tests: Eco hardware detect & display-aware 4K cap, transparent tile culling, DM/TV repaint isolation, localized door raycast, Berlin Eco LRU eviction |
| [README.md](../README.md) | 180 | Docs | Public GitHub overview, Dice Chaos suite links, 9-screenshot gallery, quick shortcuts, build instructions |
| [FEATURES.md](../FEATURES.md) | 139 | Docs | Exhaustive capability reference *(note: pre-`v1.1.0`; see Watchlist)* |
| [RELEASE_NOTES.md](../RELEASE_NOTES.md) | 53 | Docs | Release notes body uploaded by CI to GitHub Releases (`v1.1.0-beta.1`) |

---

## 3. Front-End Architecture (WPF Views, Themes, Touch & Dual-Window Shell)

### 3.1 `MainWindow.xaml` Layout Hierarchy (`MainWindow.xaml`, 1,861 lines)

The DM shell (`1540×900`, `MinWidth=1120`, `MinHeight=660`, `AllowDrop=True`) uses a 4-row root `Grid`:

| Region | Lines | Key Elements & Bindings |
| :--- | :--- | :--- |
| **Row 0: Header, Menu & Broadcast Bar** | [L27–L378](../MainWindow.xaml#L27-L378) | Left: Clickable `BrandWebsiteButton` (`BrandBadgeText` switches `"DICE CHAOS DISPLAY"` ↔ `"DICE CHAOS"` at `1340 DIP` Desktop / `1460 DIP` Touch), 6-menu `MainMenuBar` (`_File`, `_Edit` w/ `ClearLayerMenu`, `_View` w/ `PerformanceModeMenu` & `MapOverlaysMenu`, `_Scenes`, `_TV`, `_Help` w/ `HelpMenu`), Campaign Title `TextBox`, `+ Add Map`, Undo/Redo.<br>Right: Monitor `ComboBox`, `↻` Refresh, 3-state TV Power pill (Slate `TV Off` / Emerald `● TV Live` / Cyan `● TV Preview`), `Push TV` (turns amber when `IsStagedDifferentFromLive`), `Blackout` toggle, conditional `✕ Hide Handout`, `⚡ Eco`, `👆 Touch`, `◫` Inspector toggle. |
| **Row 1: Dynamic Contextual Tool Strip** | [L380–L627](../MainWindow.xaml#L380-L627) | Right-pinned quick strip (`HasStagedScene`, stays visible in Focus Mode): `☀ Reveal`, `🌤 Outside`, `🌑 Hide`, plus `.dcvtt` `☀ Light` & `👁 LoS`.<br>Left horizontal `ScrollViewer` switching among **9 tool option panels** via `EnumMatchVis` (`PanSelect`, `FogBrush\|FogBox\|FogPolygon`, `RoomPrep`, `GridAlign3x3`, `Pencil\|Ping`, `Ruler`, `PlaceAoe`, `PlaceToken`, `PlaceDmPin`). |
| **Row 2A: Left Tool Rail** | [L637–L756](../MainWindow.xaml#L637-L756) | `Width="{DynamicResource UiToolRailWidth}"` (`70` → `84` DIP), scrollable vertical rail of 12 `ToolRailButton` `RadioButton`s (`GroupName="DmTools"`) in 4 groups: Navigation (`1`), Fog & Rooms (`2–5`), Grid & Utilities (`6–9`), Tactical & DM Pins (`A`, `T`, `N`). |
| **Row 2B (Top): Center Viewport & 7 Floating Overlays** | [L765–L1026](../MainWindow.xaml#L765-L1026) | Hosts `<controls:MapViewportControl x:Name="DmViewport" IsDmView="True"/>` underneath 7 floating HUD elements:<br>1. Top-left scene/broadcast status pill (`● LIVE ON TV` / `◌ QUEUED` / `● STAGED ON DM ONLY`)<br>2. Top-center TV visibility alert banners (`IsTvBlackoutBannerVisible` & `IsTvFullyFoggedWarningVisible` w/ quick fix buttons)<br>3. Top-right `.dcvtt` 1-inch calibration badge (jumps to Tab 3) + Focus-mode `Ambient:` dropdown (`IsAmbientTopRightVisible`)<br>4. Left-edge floating **`FLR` Floor Switcher Rail** (`FloorsTopDown`, amber active DM floor, green dot TV floor, `Sync TV` toggle)<br>5. Collapsed `FLR ›` restore pill<br>6. Bottom-center touch Polygon Draft pill (`Finish`, `Undo Pt`, `Cancel`)<br>7. Bottom-right Camera & Focus pill (`−`, `DmZoomPercentText`, `+`, `Fit`, `Center TV`, `Focus`) |
| **Row 2B (Bottom): Collapsible Scene Strip** | [L1028–L1157](../MainWindow.xaml#L1028-L1157) | Toggleable (`IsSceneStripExpanded`) `106px` horizontal strip of `170px` scene cards (`LIVE`/`QUEUED`/`DM` badges, double-click to push, `⋮` upward context menu, `✕` remove) + trailing `+ Add Map / Video` card. |
| **Row 2C: 4-Tab Right Inspector Dock** | [L1160–L1839](../MainWindow.xaml#L1160-L1839) | `Width="322"`, `TabControl x:Name="InspectorTabControl"`:<br>• **Tab 0 (`Fog & Layers`, L1191):** Fog of War & Vision card (`Manual Fog`/`Dynamic LoS`, `Exterior Lit`, `Auto-Reveal Room on Door Open`), `.dcvtt` Lighting & Atmosphere card (`Static Lights`, Daylight/DM plates, Ambient Preset, Open/Close All Doors), Scene Layers checklist, conditional Selected Ring/AoE/DM Encounter Dossier (`ReadAloud` + Copy + `[[Wiki-Links]]`), conditional World Atlas Navigator (`FilteredWorldLabels`, `WorldSubMapPins`), and 1-Click Fog Rooms list.<br>• **Tab 1 (`Handouts`, L1618):** Pre-staged artwork gallery, active TV projection banner, 1-click `📺 Project on TV`.<br>• **Tab 2 (`Grid & Media`, L1682):** 3×3 Grid Matcher, geometry (`Square`/`HexPointyTop`/`HexFlatTop`/`LatLon`), `PixelsPerCell`/Offset/Opacity/Color, Diagonal Rule, and conditional `VideoMap` Play/Pause/Mute/Volume controls.<br>• **Tab 3 (`TV & 1"`, L1768):** TV sync modes, `0°/90°/180°/270°` rotation, diagonal presets (`32"–65"`), Live 1-Inch Calibration slider (`30–260 DIPs`) + `Lock 1" Scale` / `Use Diagonal`, Standby Splash Art & Banner Title. |
| **Row 3: Bottom Status Bar** | [L1842–L1859](../MainWindow.xaml#L1842-L1859) | Left: `StatusMessage`. Right: conditional GitHub update badge (`HasAvailableUpdate`), `PerformanceStatusBadge`, gesture hint, clickable `F1: Controls`. |

### 3.2 Named `x:Name` UI Hooks

| Window & Line | `x:Name` | Type | Purpose / Consumer |
| :--- | :--- | :--- | :--- |
| `MainWindow.xaml:32` | `BrandWebsiteButton` | `Button` | Clickable logo pill (`BrandLogo_Click` → confirms opening `https://dicechaos.com`) |
| `MainWindow.xaml:41` | `BrandBadgeText` | `TextBlock` | Mutated by `MainWindow.UpdateResponsiveBrandBadge` (`:64-69`) |
| `MainWindow.xaml:46` | `MainMenuBar` | `Menu` | Verified in `UxAndTouchInteractionTests` (`6` top menus) |
| `MainWindow.xaml:50` | `RecentCampaignsMenu` | `MenuItem` | Dynamically rebuilt on `SubmenuOpened` (`MainWindow.xaml.cs:151-177`) |
| `MainWindow.xaml:73, 84, 107, 159` | `ClearLayerMenu`, `PerformanceModeMenu`, `MapOverlaysMenu`, `HelpMenu` | `MenuItem` | Structured submenus verified in `UxAndTouchInteractionTests` |
| `MainWindow.xaml:767` | `DmViewport` | `MapViewportControl` | Called from `MainWindow.xaml.cs` for `FitDmToCurrentScene`, `ZoomByStep`, `SetZoomOneToOne`, `CenterTvAtCursorOrViewCenter`, and `Focus()` on `Esc` from `TextBox` |
| `MainWindow.xaml:1163` | `InspectorTabControl` | `TabControl` | `JumpToTvCalibrationTab_Click` & `OpenTvRulerCalibration_Click` both set `SelectedIndex = 3` |
| `PlayerWindow.xaml:16` | `TvViewport` | `MapViewportControl` | Bound to shared `MainViewModel` with `IsDmView="False"` |

### 3.3 `PlayerWindow` Dual-Mode Chrome & Rotatable Overlays (`PlayerWindow.xaml` & `.cs`)

- **Overlay Z-Order (`PlayerWindow.xaml:14-89`):**
  1. `TvViewport` (`IsDmView="False"`) — map, video, grid, player-safe tokens/AoEs, lighting, 100% solid Fog of War.
  2. Rotatable `Grid` (`IsHitTestVisible="False"`, `LayoutTransform = RotateTransform(TvProfile.RotationAngle)` so 90°/270° rotated TVs reflow layout bounds cleanly):
     - **Handout Presenter (`HandoutPresenterOverlay`, `IsHandoutVisible`):** Translucent `#D8080A10` scrim + gold-framed `ActiveHandoutBitmap` (`Max 1600×900`) + `ActiveHandoutTitle`.
     - **Blackout / Standby Splash (`BlackoutSplashOverlay`, `IsTvBlackedOut`):** Solid black + optional `StandbyArtworkBitmap` + gold bottom pill `TvProfile.StandbyTitle` *(layered above Handout Presenter so pressing `B` acts as a true instant panic curtain hiding both maps and active handouts)*.
     - **Live 1-Inch Calibration Overlay (`IsTvCalibrationRulerVisible`):** `#AA000000` scrim + side-by-side cyan square & emerald circle sized to `CalibrationRulerDips`.
- **Smart Preview vs. Secondary Borderless Fullscreen (`PlayerWindow.xaml.cs:35-107`):**
  - `ShouldUseFloatingPreview(target)` = `!ForceFullscreenOnSameMonitor && DisplayCalibrationService.IsSameMonitorAsWindow(_dmOwnerWindow, target)`.
  - **Two-stage placement:** `ConfigureInitialChromeBeforeShow()` sets pre-show properties (`ShowActivated = false`, `ShowInTaskbar = false`, `WindowStyle = None` for secondary TV so DM keeps keyboard focus; `ShowActivated = true`, `ShowInTaskbar = true` for floating preview). Once HWND exists (`OnSourceInitialized`) or displays change (`DisplaySettingsChanged`), `ApplyDisplayPlacement()` executes pixel-accurate `SetWindowPos`.
  - **Hotkeys (`PlayerWindow.xaml.cs:109-125`):** `Escape` / `F12` closes `PlayerWindow` and re-activates `MainWindow`; `B` (unmodified) toggles `IsTvBlackedOut`.

### 3.4 Global Hotkey Matrix

| Input | Handler | Active in `TextBox`? | Action |
| :--- | :--- | :---: | :--- |
| `F12` | `MainWindow` (`:1034`) / `PlayerWindow` (`:111`) | **Yes** | Toggle Player TV Screen ON / OFF |
| `Esc` | `MainWindow` (`:1041`) / `MapViewportControl` (`:2402`) / `PlayerWindow` (`:111`) | Returns focus to `DmViewport` | In DM canvas: cancels polygon draft → disables ruler → clears selection. On TV: closes TV & focuses DM |
| `Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z` | `MainWindow` (`:1054-1064`) | No | Unified Undo (`Ctrl+Z`) / Redo (`Ctrl+Y` or `Ctrl+Shift+Z`) |
| `Ctrl+S` / `Ctrl+Shift+S` | `MainWindow` (`:1063-1066`) | No | Save Campaign / Save Campaign As |
| `Ctrl+N` / `Ctrl+O` / `Ctrl+I` | `MainWindow` (`:1067-1078`) | No | New Campaign / Open Campaign / Import Map or Video |
| `Ctrl+Enter` | `MainWindow` (`:1079-1082`) | No | Push Staged Scene to Live TV |
| `Ctrl+0` / `Ctrl+NumPad0` | `MainWindow` (`:1083-1087`) | No | Zoom DM 100% (`1:1`) |
| `1`–`9`, `A`, `T`, `N` | `MainWindow` (`:1096-1107`) | No | Switch `ActiveTool` (`PanSelect`, `FogBrush`, `FogBox`, `FogPolygon`, `RoomPrep`, `GridAlign3x3`, `Pencil`, `Ping`, `Ruler`, `PlaceAoe`, `PlaceToken`, `PlaceDmPin`) |
| `B` / `C` / `F` / `Tab` / `F1` / `F11` | `MainWindow` (`:1108-1113`) | No | Blackout / Center TV / Fit DM Map / Focus Mode / Controls Help / Fullscreen DM |
| `PageUp` / `PageDown` | `MainWindow` (`:1114-1126`) | No | Step up / down `.dcvtt` floors (`StepActiveFloorAsync`) |
| `Enter` / `Del` / `[` / `]` | `MapViewportControl` (`:2402-2448`) | No | Finish polygon (`>= 3` pts) / Delete selected element / Shrink or grow fog brush (`×0.85` / `×1.18`) |
| `Space+Drag` / `Alt+Click` / `Shift+Wheel` | `MapViewportControl` (`:1629`, `:1620`, `:1367`) | No | Pan DM from any tool / Sonar Ping from any tool / Resize fog brush or rotate selected AoE `±15°` |

### 3.5 Theme, Converters & Live `TouchThemeService` Tokens

- **Value Converters (`InverseBoolConverter.cs`, registered in `App.xaml:13-18`):** `BoolToVis`, `InverseBool` (2-way negation), `EnumMatchBool` (radio binding), `EnumMatchVis` (supports pipe-separated lists e.g. `"FogBrush|FogBox|FogPolygon"`), `NotNullVis` (supports `ConverterParameter="Invert"`), `HexToBrush` *(currently unused in XAML)*.
- **Palette (`Themes/DarkControls.xaml:20-32`):** 13 brushes (`BgCanvasBrush #0D1017` → `BgCardBrush #21283B`, accents `Purple #6C5CE7`, `Cyan #00D2FF`, `Emerald #2ED573`, `Danger #FF4757`).
- **Live Touch Density Scaling (`Services/TouchThemeService.cs`, L1–67):** Mutates all 12 `DynamicResource` keys in `Application.Current.Resources` (guarded against cross-thread writes in tests):

| `DynamicResource` Key | Desktop (`false`) | Touch (`true`) |
| :--- | :--- | :--- |
| `UiControlMinHeight` | `28.0` | `40.0` |
| `UiMenuItemPadding` | `10, 6, 10, 6` | `14, 11, 14, 11` |
| `UiButtonPadding` | `10, 5, 10, 5` | `12, 9, 12, 9` |
| `UiTabPadding` | `10, 8, 10, 8` | `13, 12, 13, 12` |
| `UiSliderThumbSize` | `15.0` | `26.0` |
| `UiCheckBoxSize` | `17.0` | `22.0` |
| `UiScrollBarSize` | `9.0` | `16.0` |
| `UiToolRailWidth` | `70.0` | `84.0` |
| `UiSwatchSize` | `24.0` | `34.0` |
| `UiRow0Height` / `UiRow1Height` / `UiStatusBarHeight` | `44` / `42` / `26` | `52` / `50` / `32` |

### 3.6 Multi-Touch Gesture State Machine (`Services/TouchGestureProcessor.cs`)

Pure, timer-free state machine paired with `MapViewportControl`'s `500 ms` `_longPressTimer` (the processor threshold is `480.0 ms`, deliberately giving a `20 ms` cushion against Windows `DispatcherTimer` tick jitter). OS stylus flicks and press-and-hold rings are explicitly disabled (`MapViewportControl.cs:151-152`).

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> SingleTouch : 1st finger down - arm 500ms timer
    SingleTouch --> SingleTouchDragging : Move > 12 DIPs - cancel long-press
    SingleTouch --> LongPressTriggered : Held >= 480ms within 12 DIPs - suppress tools and open menu
    SingleTouch --> MultiTouchPinchPan : 2nd finger down within 220ms - rollback staggered stroke
    SingleTouchDragging --> MultiTouchPinchPan : 2nd finger down - suppress tools and keep stroke
    MultiTouchPinchPan --> MultiTouchPinchPan : Move midpoint pan + scale 0.5..2.0 or 3-to-2 re-anchor
    MultiTouchPinchPan --> StickySuppressed : Drop to 1 finger - keep IsSuppressingPointerTool = true
    StickySuppressed --> MultiTouchPinchPan : 2nd finger returns
    SingleTouch --> Idle : All fingers up - Reset
    SingleTouchDragging --> Idle : All fingers up - Reset
    LongPressTriggered --> Idle : All fingers up - Reset
    StickySuppressed --> Idle : Final finger up - Reset
```

---

## 4. Canvas, Graphics Pipeline & Display Calibration

### 4.1 `MapViewportControl.OnRender` Z-Order Stack (`Controls/MapViewportControl.cs`, L392–L1175)

Before entering world space, `OnRender` clears the background (`#10131A` DM / `#000000` TV), returns early on TV when `IsTvBlackedOut == true`, and pushes `MatrixTransform(ViewportMath.BuildMapToScreenMatrix(cam, RenderSize))` so every layer below draws in **Map Pixel Coordinates**:

| Z | Layer | DM View (`IsDmView == true`) | Player TV View (`IsDmView == false`) | Key Rules & Transforms |
| :-: | :--- | :--- | :--- | :--- |
| **1** | **Base Map / Multi-Floor / Video** ([L590–L676](../Controls/MapViewportControl.cs#L590-L676)) | `StagedScene`: `.dcvtt` composite stack (`GetCompositeStackForView(true)`), `VideoMap`, or `LoadedAsset` | `LiveTvScene`: `.dcvtt` stack (`GetCompositeStackForView(false)`), `VideoMap`, or `LoadedAsset` | Switches to frustum-culled `2048px` tiles when `cam.Zoom * pixelsPerDip > overviewRatio * 0.85`. **Opaque plates:** draw `OverviewBitmap` underneath tiles. **Transparent plates:** NEVER stack tiles over `OverviewBitmap`, and `PushClip(tile.ClipMapRect)` per tile to prevent double-alpha seams on `±2px` overlaps. |
| **2** | **Tactical Grid** ([L430](../Controls/MapViewportControl.cs#L430)) | `GridRenderer.DrawGrid(..., _gridCache)` | Same (independent `_gridCache`) | Clipped to `fullMapRect`; culled if `PixelsPerCell * Zoom < 4px`. |
| **3a** | **5e Spell AoEs** ([L433–L445](../Controls/MapViewportControl.cs#L433-L445)) | All AoEs (hidden dashed, alpha `40`), origin anchors, gold rotation handle, labels | Only `VisibleToPlayers == true`; no handles or labels | Drawn *under* Fog of War. |
| **3b** | **Glow Rings & Tokens** ([L447–L457](../Controls/MapViewportControl.cs#L447-L457)) | All tokens/rings (hidden dashed) + dotted gold selection ring | Only `VisibleToPlayers == true`; no selection ring | `ConditionRing` uses dual-pass hollow glow + optional outer 5e emanation aura (`radius + AuraRadiusFeet * pxPerFoot`). |
| **3.5** | **2D Raycast Lighting** ([L460–L499](../Controls/MapViewportControl.cs#L460-L499)) | Active DM `.dcvtt` floor `LightmapBitmap` (if `IsDynamicLightingEnabled`) + updates `DynamicLosFogBitmap` (if `UseDynamicLosFog`) | Active TV `.dcvtt` floor (`GetActiveFloorForView(false)`) | Calls `LightingEngine.EnsureUpdated(...)` synchronously; vision points = `Tokens.Where(t => t.VisibleToPlayers)` at radius `max(40, PixelsPerCell * 6)`. |
| **4** | **Fog of War** ([L501–L545](../Controls/MapViewportControl.cs#L501-L545)) | `DynamicLosFogBitmap` or `FogBitmap`, gated by `ShowFogOnDm`, translucent (`DmFogOpacity`) + optional diagonal hatch `OpacityMask` | **UNCONDITIONAL** 100% solid opaque `DrawImage` (cannot be hidden or faded) | **CRITICAL:** DM hatch `fogMaskBrush = new ImageBrush(activeFogBitmap)` is NEVER frozen; hatch skipped in Eco mode and during active drags. |
| **5a–c** | **Pencil, Ruler, Pings** ([L548–L573](../Controls/MapViewportControl.cs#L548-L573)) | Drawn above fog on `StagedScene` | Drawn only when `ReferenceEquals(LiveTvScene, StagedScene)` (Ruler also gated by `ShowRulerOnTv`) | Sonar pings animate 2 staggered cubic-ease rings over `1.85 s`. |
| **5d** | **Player-Safe `.dcvtt` Overlays** ([L678–L711](../Controls/MapViewportControl.cs#L678-L711)) | *Skipped* (DM renders full overlays in Layer 6) | `RevealedToPlayers == true` pins (`Code` + `Title` pill only — never notes/read-aloud) + floor/spoiler-filtered World sub-map dots (`GetWorldSubMapPinsForView(false)`) | Enforces both `LevelId` and forward-compatible `DmOnly` isolation. |
| **6** | **DM-Exclusive Overlays** ([L713–L1148](../Controls/MapViewportControl.cs#L713-L1148)) | 11 sub-layers: map border, UVTT guides, `.dcvtt` cached walls + lights + clickable portals, 1-click Fog Rooms, Secret DM Pins, World Sub-Map Pins, 3×3 Grid Box, Fog Box preview, Polygon draft, Fog Brush cursor, Draggable TV Frame + `✥ TV VIEW` pill | **NEVER RENDERED** | Rebuilds `_portalHits`, `_roomBadgeHits`, `_subMapPinHits`, and `_tvBadgeMapHitRect` every DM render pass. |

### 4.2 Canvas Hit-Testing Priority & Repaint Timers (`MapViewportControl.cs`)

- **Hit multiplier (`L1177`):** `1.55×` for touch/stylus or `IsTouchMode == true` (`1.0×` mouse), plus `8 * invZoom` rect padding.
- **Exact Left/Middle/Right Click Dispatch Priority (`OnMouseDown`, L1577–L2005):**
  1. `Middle` (DM pan) / `Ctrl+Middle` (TV pan, switches `MirrorDm → IndependentTv`)
  2. `Alt+Left` (Sonar Ping from any tool) → `Space+Left` (DM pan from any tool)
  3. **`✥ TV VIEW` Top Pill** (`_tvBadgeMapHitRect`, draggable from any tool)
  4. **1-Click Room Badges** (`_roomBadgeHits`, reverse Z-order, unless `ActiveTool == RoomPrep`)
  5. **`.dcvtt` Portals** (`HitTestPortal` in `PanSelect`/`FogBrush`/`PlaceToken`/`PlaceAoe`/`PlaceDmPin`) → **World Sub-Map Pins** (`PanSelect` only)
  6. **Right-Click:** inverse paint in `FogBrush`; finish/clear polygon in `FogPolygon`/`RoomPrep`; otherwise context menu with priority **Portal → DM Pin → Token/Ring → AoE (origin, then body) → Empty Canvas**
  7. **`PanSelect` Left-Click Priority (`L1923–L2005`):** Selected AoE rotation handle → DM Pin → Token/Ring → AoE origin/body → TV Frame body → Empty canvas pan & deselect.
- **Timers:**
  - `_longPressTimer` (`500 ms`): triggers touch context menu via `TouchGestureProcessor.TryTriggerLongPress`.
  - `_animationTimer` (`DispatcherPriority.Render`): dynamically switches between `PingIntervalMs` (`42 ms` Balanced / `55 ms` Eco) and `FlickerIntervalMs` (`110 ms` / `180 ms`), stopping completely when idle (**0% idle CPU**).
  - `_interactiveRepaintTimer`: throttles high-frequency fog brush/hover repaints to `InteractiveRepaintIntervalMs` (`32 ms` / `50 ms`).
- **Render Caches:**
  - `GridGeometryCache` (`GridRenderer.cs:8-23`): caches frozen grid `StreamGeometry` + `Pen` + `FullMapClip` padded by `min(2*PixelsPerCell, 256)` px to amortize micro-pans.
  - `.dcvtt` Wall Cache (`MapViewportControl.cs:764-805`): caches frozen standard + cave dashed `StreamGeometry` keyed on `(_cachedWallSceneId, _cachedWallFloorId, _cachedWallCount)` for strict cross-scene isolation.
  - `_glyphTextCache` (`L1201-1232`): quarter-pixel-quantized `FormattedText` cache keyed on `(Text, SizeTenths, Argb)`, invalidated on DPI change or `Count > 256`.

### 4.3 Coordinate Transforms, Tile Pyramids, Video & 1-Inch Display Math

- **Coordinate Transform (`Services/ViewportMath.cs`, L21–L165):**
  - `BuildMapToScreenMatrix` applies `Translate(-CenterMap)` → `Scale(Clamp(Zoom, 0.02, 16.0))` → `Rotate(RotationDegrees)` → `Translate(ViewportW/2, ViewportH/2)`.
  - `ScreenToMap`, `ZoomAroundScreenPoint`, `PanByScreenDelta`, `ApplyTouchManipulation`, and `GetVisibleMapBounds` (4-corner inverse AABB) are all exact across `0°/90°/180°/270°`.
  - Ruler (`L170-223`): supports `Standard5e_5_5_5` (`max(dx,dy)`), `Variant_5_10_5` (`max + 0.5*min`), `Euclidean`, and `.dcvtt` World Atlas `MilesPerCell` + `TravelMode` pace (`walk=24`, `horse=30`, `wagon=18`, `ship=48`, `airship=144`, `carpet=120` mi/day).
- **4K/8K Tile Pyramid & Transparent-Tile Culling (`Services/MapAssetService.cs`, L36–L393):**
  - Decodes directly to SkiaSharp `Bgra8888 / Premul` (matching WPF `Pbgra32`) on background `Task.Run`.
  - Applies `maxPlateDimension` downscale only if source exceeds `maxPlateDimension + 64 px` (keeping `3845×2163` native on 4K TVs), while **preserving original logical `PixelWidth`/`PixelHeight`** on `LoadedMapAsset` and scaling tile `DestMapRect`/`ClipMapRect` back to logical coordinates.
  - Maps `> 2048px` slice into frozen `2048×2048` tiles with `±2px` overlap. `TryFindOpaqueTileBounds` uses an `O(1)` 4-corner fast-path, then unsafe `uint*` inward row scans to **cull 100% transparent tiles** (`CulledEmptyTileCount`) and tight-trim sparse tiles whose opaque area is `<= 85%`.
- **Dual Airspace-Free Video Engine (`Services/VideoMapService.cs`, L1–L454):**
  - **Primary (`.mp4`/`.avi`/`.mov`):** WPF `MediaPlayer` → `VideoDrawing` → `DrawingBrush` (`VideoBrush`), zero-copy GPU shared across both viewports.
  - **LibVLC Offscreen Path (`.webm`/`.mkv` & fallback):** Lazy `SharedLibVlc` (`--no-osd --no-video-title-show --quiet --avcodec-hw=any`), caps decode size to `MaxLibVlcDecodeDimension` (`1920` Balanced / `1280` Eco) and FPS to `MaxVideoFps` (`24` / `15`), writes `RV32` frames through a POH-pinned 3-slot `VlcFrameMailbox` (`_lockCb` → `_unlockCb` swap → lazy UI-thread `WriteableBitmap` copy with zero `_dispatcher.Invoke` deadlock), and tears down LibVLC on a background worker with callback delegates rooted via `GC.KeepAlive`.
  - **Suspension (`MainViewModel.UpdateVideoSuspensionState`):** Always suspends inactive scenes; in Eco mode also suspends live TV video during Blackout or Handout projection.
- **Per-Monitor V2 1-Inch Physical Calibration (`Services/DisplayCalibrationService.cs`, L1–L481):**
  - Queries Win32 `EnumDisplayMonitors`, `shcore!GetDpiForMonitor` (`EffectiveDpi` + `RawDpi`), and `QueryDisplayConfig` (friendly display names).
  - Physical PPI: `sqrt(physW² + physH²) / diagonalInches` (or `TvProfile.ManualPhysicalPpi` when `> 5.0` after On-TV Ruler lock: `CalibrationRulerDips * (EffectiveDpiX / 96.0)`).
  - 1-Inch Zoom: `CalculateOneInchZoom(physPpi, effDpi, mapPixelsPerCell) = Clamp((physPpi / (effDpi / 96.0)) / mapPixelsPerCell, 0.02, 20.0)` so `mapPixelsPerCell * zoom * (effDpi / 96.0) == physPpi` (exact `1.00"` physical square on glass across 96–192+ DPI).

---

## 5. Back-End Core Engines (Fog, Dynamic Lighting, Multi-Floor & Performance)

### 5.1 `FogEngine` (`Services/FogEngine.cs`, L1–L535)
- **Zero-Copy Backbuffer:** Caps `MaskWidth`/`MaskHeight` proportionally to `budget.FogMaxDimension` (`2048` Balanced / `1024` Eco, never upscaling), allocates a `Pbgra32` `WriteableBitmap` (`FogBitmap`) and wraps `FogBitmap.BackBuffer` directly in `SKSurface.Create(...)` inside `Lock()`/`Unlock()`.
- **Operations:** `Reveal` uses `SKBlendMode.DstOut`, `Hide` uses `SKBlendMode.SrcOver`, optional `SKMaskFilter.CreateBlur(Normal, sigma)` feathering (`Brush`, `Rectangle`, `Polygon`, `ApplyFloodMask`, `ApplyExteriorReveal`).
- **Brotli Undo/Redo (`MaxUndoSteps = 25`):** Compresses alpha-only bytes (`_alphaScratch`) with `BrotliStream(CompressionLevel.Fastest)` into `_undoStack`/`_redoStack` (`PushUndoSnapshot`, `Undo`, `Redo`).
- **Coverage & Persistence:** `RecomputeIsCompletelyHidden()` performs a full pixel scan (`alpha < 250` → `false`) to drive the DM's `"Player TV is 100% covered by Fog of War"` warning banner. `ExportPngBase64()` / `TryImportPngBase64()` persist/restore losslessly across different Balanced/Eco mask sizes via linear stretch.

### 5.2 `WallAwareFogService` (`Services/WallAwareFogService.cs`, L1–L396)
- **512px Pooled Barrier Grid (`BuildBarrierGridPooled`, L190–L277):** Scales map to `<= 512px` using `ArrayPool<byte>.Shared`.
  - **Walls (`StrokeWidth = 3.0f`, aliased):** Drawn unless `!BlocksLight && !BlocksMove` (both opaque and glass walls block fog flood).
  - **Portals (`StrokeWidth = 3.6f`, aliased):** Drawn for **ALL `p.Closed == true` portals** (doors, gates, hatches, **AND closed windows** — deliberately ignoring `BlocksLightWhenClosed` so closed windows don't leak fog into sealed buildings!). Extends `BoundA`/`BoundB` outward by `+1.0f` grid pixel to seal wall-jamb diagonal gaps.
- **Exterior Flood (`ComputeExteriorMask`, L42–L84):** Seeds all 4 map perimeter edges where `barriers == 0`, runs 4-connected BFS, then calls `DilateIntoBarrierThickness(..., rings: 2)` strictly into barrier pixels so wall/door art on the revealed side looks crisp without crossing into adjacent rooms.
- **Door-Click Auto-Reveal & Connected Room Flood:**
  - `GetPortalSideProbePoints(portal, pixelsPerCell)` probes `±normal * Clamp(ppc * 0.48, 18, 64)`.
  - `ComputeConnectedRegionMask` snaps wall-hitting seeds (`TryFindNearestOpenCell`, radius `5`), runs 4-connected BFS + 2-ring barrier dilation.

### 5.3 `DynamicLightingEngine` (`Services/DynamicLightingEngine.cs`, L1–L766)
- **Lazy Bitmaps:** `LightmapBitmap` and `DynamicLosFogBitmap` (capped to `budget.LightmapMaxDimension`: `1024` Balanced / `640` Eco) allocate only when first requested (`HasLightmapAllocated` / `HasDynamicLosFogAllocated`).
- **2D Visibility Raycaster (`L290–L490`):**
  - Occluders = walls with `BlocksLight == true` + portals with `Closed && BlocksLightWhenClosed` (light/LoS passes cleanly through glass walls and closed transparent windows!).
  - AABB pre-filter → emits 21 arc steps (spotlight `coneAngleDeg < 359.5`) or 36 omnidirectional steps + `{angle - 0.00025, angle, angle + 0.00025}` around every nearby segment endpoint → ray-segment intersection with `u in [-0.0005, 1.0005]` micro-crack tolerance.
- **Localized Door-Toggle Recomputation (`InvalidatePortals`, L90–L183):** Caches per-light polygons & `SKPath`s. On portal toggle, adds `±4px` portal AABB to `_pendingDirtyPortalBounds` and only re-raycasts shadow-casting lights whose radius intersects a dirty portal rect (`LastRecomputedLightCount`).
- **2-Pass Lightmap (`L495–L598`):** Fills ambient hue-tinted veil (`ambAlpha` up to `240`), then inside each light's raycast clip path runs (1) `DstOut` radial darkness cutout softened by `ShadowSoftness`, and (2) `Plus` colored glow halo (`ColorHex`), modulated by per-light sinusoidal flicker (`[0.80..1.00]`) when `enableFlickerAnimation` is true.
- **Zero-Leak 3-Regime Dynamic LoS (`L599–L696`):** Clears `DynamicLosFogBitmap` to opaque black, then: (1) if `includeExteriorInLos`, cuts `_cachedExteriorMask` (zero leak into sealed rooms even with bright indoor chandeliers!); (2) else if no party tokens, cuts raycast floor lights (underground dungeon mode); (3) ALWAYS layers player-visible token raycasts (`VisibleToPlayers == true`, radius `6 cells`) additively on top.

```mermaid
flowchart LR
    CLK["DM Clicks Closed Door (MapViewportControl)"] --> TOG["MainViewModel.TogglePortalClosed"]
    TOG --> PROBE["WallAwareFogService.GetPortalSideProbePoints (Sample SideA & SideB Alpha)"]
    PROBE --> BFS["WallAwareFogService.ComputeConnectedRegionMask (Run WHILE Portal Still Closed)"]
    BFS --> FLIP["Flip portal.Closed = false + floor.NotifyPortalGeometryChanged"]
    FLIP --> INV["DynamicLightingEngine.InvalidatePortals (Dirty Portal AABB Only)"]
    FLIP --> APPLY["FogEngine.ApplyFloodMask (Reveal Room)"]
    APPLY --> UNDO["SceneViewModel.RecordCustomHistoryStep (Single Atomic Undo/Redo)"]
    INV --> REPAINT["RequestViewportRepaint (ViewportRepaintTarget.Both)"]
    REPAINT --> RAY["OnRender -> EnsureUpdated (Re-Raycast Only Nearby Lights)"]
```

### 5.4 `PerformanceProfileService` & `DcvttFloorRuntime`

- **Hardware Auto-Detection (`Services/PerformanceProfileService.cs`, L50–L76):** `Auto` recommends Eco when `TotalAvailableMemoryBytes <= 8.5 GiB` **OR** `ProcessorCount <= 4` **OR** WPF `RenderCapability.Tier < 2`.

| Budget Parameter | `Balanced` (`IsEcoEffective = false`) | `LowPowerEco` (`IsEcoEffective = true`) |
| :--- | :---: | :---: |
| `FogMaxDimension` | `2048` px | `1024` px |
| `LightmapMaxDimension` | `1024` px | `640` px |
| `MaxExtraCachedFloors` (above active composite stack) | `1` | `0` |
| `EnableAdjacentFloorPrefetch` | `true` | `false` |
| `EnableFlickerAnimation` | `!staticLightsEnabled` | `!staticLightsEnabled` |
| `FlickerIntervalMs` / `PingIntervalMs` / `InteractiveRepaintIntervalMs` | `110 ms` / `42 ms` / `32 ms` | `180 ms` / `55 ms` / `50 ms` |
| `UseDmFogHatchOpacityMask` | `true` | `false` |
| `MaxVideoFps` / `MaxLibVlcDecodeDimension` | `24 FPS` / `1920 px` | `15 FPS` / `1280 px` |
| `CapPlateToTvResolution` (`ResolveMaxPlateDimension`) | `false` (`0` = unlimited) | `true` (`<=2048→2048`, `<=2600→2560`, `>2600→max(3840, tvLongEdge)` — **preserves native 4K on 4K TVs!**) |

- **Per-Floor Isolation (`ViewModels/DcvttFloorRuntime.cs`, L1–L145):** Each floor owns its own `FogEngine`, `DynamicLightingEngine`, `Walls`, `Portals`, `Lights`, `PortalStateVersion`, `LastAccessedUtc`, and plate slots (`PlayerAsset`, `DaylightAsset`, `DmReferenceAsset`). `IncludeExteriorInLos` defaults `false` on `Kind == "underground"` and `true` on ground/upper/roof/sky. `GetBestAssetForView(isDmView, ...)` strictly refuses to return `DmReferenceAsset` when `isDmView == false`.

---

## 6. State Management, Data Contracts & Storage

### 6.1 MVVM Ownership & Notification Graph (`MainViewModel` → `SceneViewModel` → `DcvttFloorRuntime`)

```mermaid
classDiagram
    class MainViewModel {
        +CampaignProject _campaign
        +ObservableCollection~SceneViewModel~ Scenes
        +SceneViewModel StagedScene
        +SceneViewModel LiveTvScene
        +ObservableCollection~HandoutItemModel~ Handouts
        +CameraState DmCamera
        +CameraState TvCamera
        +PerformanceBudget ActivePerformanceBudget
        +bool IsPlayerWindowOpen
        +bool IsTvBlackedOut
        +ViewportRepaintRequested(ViewportRepaintTarget) void
    }
    class SceneViewModel {
        +MapScene Model
        +LoadedMapAsset LoadedAsset
        +VideoMapInstance VideoInstance
        +FogEngine FogEngine
        +DcvttManifestV1 DcvttManifest
        +ObservableCollection~DcvttFloorRuntime~ Floors
        +DcvttFloorRuntime DmActiveFloor
        +DcvttFloorRuntime TvActiveFloor
        +bool SyncTvFloor
        +Stack~SceneHistoryEntry~ _undoHistory
        +Stack~SceneHistoryEntry~ _redoHistory
        +VisualContentInvalidated(ViewportRepaintTarget) void
    }
    class DcvttFloorRuntime {
        +DcvttLevelEntry Entry
        +LoadedMapAsset PlayerAsset
        +LoadedMapAsset DaylightAsset
        +LoadedMapAsset DmReferenceAsset
        +FogEngine FogEngine
        +DynamicLightingEngine LightingEngine
        +List~RuntimeWallSegment~ Walls
        +ObservableCollection~RuntimePortalModel~ Portals
        +List~RuntimeLightModel~ Lights
        +int PortalStateVersion
        +DateTime LastAccessedUtc
    }
    class CampaignProject {
        +int SchemaVersion
        +TvDisplayProfile TvProfile
        +List~MapScene~ Scenes
        +List~HandoutItemModel~ Handouts
    }

    MainViewModel "1" *-- "1" CampaignProject : persists
    MainViewModel "1" *-- "0..*" SceneViewModel : owns
    MainViewModel "1" --> "0..1" SceneViewModel : StagedScene DM
    MainViewModel "1" --> "0..1" SceneViewModel : LiveTvScene TV
    SceneViewModel "1" *-- "0..*" DcvttFloorRuntime : dcvtt floors
```

### 6.2 Staged vs. Live TV Decoupling & `ViewportRepaintTarget` Isolation

- **Two-Stage Broadcast:** Selecting a scene card stages it on `StagedScene` (DM only) unless `AutoPushSceneOnSelect == true` (or it is the first scene added). `PushStagedSceneToTvAsync()` hydrates and promotes `StagedScene` to `LiveTvScene`. Inside `.dcvtt` bundles, toggling `SyncTvFloor = false` lets the DM inspect `DmActiveFloor` independently while `TvActiveFloor` stays locked for players.
- **Repaint Isolation (`MainViewModel.cs:16-22, 2410-2417`; `MapViewportControl.cs:206-222`):**
  - `enum ViewportRepaintTarget { None = 0, Dm = 1, Tv = 2, Both = Dm | Tv }`.
  - **DM-Only (`Dm`, zero Player TV redraws):** `DmCamera` (unless `MirrorDm && Staged == Live`), `DmViewportSize`, `ActiveTool`, `FogOperation`, `FogBrushRadius`, `DmFogOpacity`, `ShowFogOnDm`, `ShowUvttWallGuides`, `ShowDmRoomBadges`, `ShowDmPinsLayer`, `ShowTvFrameGuide`, `ShowAoeLabelsAlways`, `SelectedAoeTemplate`, `SelectedToken`, `SelectedDmPin`, `SetTouchMode`, `UseDmReferencePlate`, `DmActiveFloor` (when `!SyncTvFloor`).
  - **Conditional (`ShowRulerOnTv ? Both : Dm`):** `IsRulerActive`, `RulerStartMapPt`, `RulerEndMapPt`.
  - **Both (`Both`):** `StagedScene`, `LiveTvScene`, `IsPlayerWindowOpen`, `IsTvBlackedOut`, `TvCamera`, `TvViewportSize`, `SetPerformanceMode`, `SetStaticLightsEnabled`, `ShowTokensLayer`, `ShowAoeLayer`, `ShowPencilLayer`, `ShowRulerOnTv`, `TogglePortalClosed`, `Grid.PropertyChanged`, `TvProfile` changes, `Undo`/`Redo`.
- **Inactive Scene Dehydration (`CleanupInactiveScenes`, `MainViewModel.cs:2455-2459`):** Any scene where `!IsStaged && !IsLiveOnTv` persists runtime fog/portal/element state to `Model`, clears undo/redo, disposes `VideoInstance`, and frees plate/fog/lighting bitmaps so memory stays bounded across large campaigns.

### 6.3 Unified Undo / Redo & Side-Effecting Setters

- **Architecture (`SceneViewModel.cs:10-15, 863-921`):** Dual per-scene `_undoHistory`/`_redoHistory` stacks of `SceneHistoryEntry(IsFogStep, Description, UndoAction, RedoAction, TargetFogEngine)`:
  - **Direct Fog (`IsFogStep = true`):** Fog Brush, Fog Box, Fog Polygon — binds `TargetFogEngine` so Undo after switching `.dcvtt` floors still reverts the original floor.
  - **Atomic Composite (`IsFogStep = false`):** `RevealAllFog`, `HideAllFog`, `RevealExteriorFog`, `RevealOrHideEnclosedRoomAt`, `ToggleRoomReveal`, `TogglePortalClosed` (single Undo reverses both door open AND auto-revealed room fog!), `SetAllFloorPortalsClosed`.
  - **Element Actions:** Add/Move/Rotate/Delete/Clear for Tokens, AoEs, Rooms, DM Pins, and Pencil Strokes.
  - **Non-Undoable:** `TogglePortalLocked`, `TogglePortalBlocksLight`, `TogglePinRevealedToPlayers`, `ApplyConditionPreset`, `NewAoeShape/SizeFeet/WidthFeet`, Grid edits, Lighting presets.
- **Key Non-Obvious Property Setter Side Effects (`MainViewModel.cs`):**
  - `NewAoeShape`, `NewAoeSizeFeet`, `NewAoeWidthFeet` (`L990-1030`): if `SelectedAoeTemplate != null`, **immediately mutates** the selected AoE (and overwrites `Label` on Shape/Size edits) without recording Undo. Always clear `SelectedAoeTemplate = null` before configuring a new AoE programmatically.
  - `ApplyConditionPreset` (`L1281-1311`): mutates `SelectedToken` in-place if one is selected.
  - `SetTouchMode`, `SetPerformanceMode`, `SetStaticLightsEnabled`, `SkipUpdateVersion`: accept `bool persist = true` (use `persist: false` in tests/previews to avoid mutating `settings.json`). By contrast, `CheckForUpdatesOnStartup` and `IncludePrereleaseUpdates` setters always persist.
  - `TvProfile.PropertyChanged` (`L2461-2479`): changing `DiagonalInches` resets `ManualPhysicalPpi = 0`, recalculates `UpdateTvCameraSync()`, and writes `DefaultTvProfile` to `settings.json`.
  - `CenterTvAtMapPoint` (`L1432-1450`): auto-switches `TvSyncMode.MirrorDm → IndependentTv` so manual TV positioning sticks.

### 6.4 File Formats, Persistence Schemas & Multi-Floor `.dcvtt` Rules

1. **Campaign File (`.dicechaos`, `Services/CampaignStorageService.cs:1-227`):**
   - Indented JSON (`SchemaVersion = 2`, enums serialized as strings via `JsonStringEnumConverter`).
   - **Fog Masks Stored Inline (No Sidecar Files):** Single-floor fog is Base64 PNG in `MapScene.FogMaskPngBase64`; `.dcvtt` per-floor fog & portal states live in `MapScene.DcvttFloorStates[levelId]` (`FogMaskPngBase64`, `IncludeExteriorInLos`, `PortalClosedStates`, `PortalLockedStates`).
   - **Relative Path Normalization (`L191-226`):** On save, paths on the same drive root within `< 3` parent directory climbs (`!StartsWith("..\\..\\..")`) are stored relative to the `.dicechaos` directory; resolved back to absolute paths on load.
2. **Global User Settings (`%LocalAppData%\DiceChaosDisplay\settings.json`):**
   - Serialized `AppUserSettings` (`CampaignStorageService.cs:8-19`): `DefaultTvProfile`, `RecentCampaignFiles` (deduplicated, capped at `10`, filtered by `File.Exists` on menu display), `TouchModeEnabled`, `PerformanceMode` (default `Auto`), `StaticLightsEnabled`, `CheckForUpdatesOnStartup` (`true`), `IncludePrereleaseUpdates` (`true`), `SkippedUpdateVersion`, `LastUpdateCheckUtc` (12-hour background check throttle).
3. **Multi-Floor `.dcvtt` (`v1.0.0`) Bundles (`Services/DcvttImportService.cs`, L1–420; `SceneViewModel.cs`, L603–746):**
   - **Validation:** `format == "dcvtt"`, `schemaVersion` matches `^1\.\d+\.\d+$` (forward-compatible additive fields ignored), normalized ZIP paths blocking `.`/`..` traversal.
   - **Lazy Import & LRU Eviction:** Only `manifest.json` + `thumbnail` (`<=512px`) decode on import. Active floor stacks decode serialized via `_floorLoadLock` (`SemaphoreSlim(1,1)`). `EvictDistantFloorPlates` protects the union of DM + TV composite stacks and evicts non-protected plates oldest-`LastAccessedUtc`-first beyond `protectedFloorIds.Count + budget.MaxExtraCachedFloors` (`+1` Balanced / `+0` Eco).
   - **Sub-Pixel VTT Conversion (`L311-384`):** Converts cell coordinates via `scaleX = plateW / widthCells`, `scaleY = plateH / heightCells`, `avgScale = (scaleX + scaleY) * 0.5`. Auto-applies `canvas.tvCalibration` (`DiagonalInches` + `PhysicalOneInch`) when `ManualPhysicalPpi <= 0.01`, and enables grid overlay if `canvas.grid.baked == false`.
   - **Bottom-Up Alpha Composite Stacking (`ResolveCompositeStack`, L230–309):**
     - `plateMode == "stacked"` or `mode == "world"` → `[target]` only.
     - `plateMode == "separate"` (default, levels sorted by `(Order, KindRank[underground=0, ground=1, upper=2, roof=3, sky=4], ElevationFt)`):
       - `underground` → `[target]` only (isolated basement).
       - `ground` → `ground` levels with `Order <= target.Order`.
       - `upper` → all `ground` + `upper` levels at/below `target.ElevationFt` (tie-break `Order <= target.Order`).
       - `roof` → all `ground` + all `upper` + `roof` with `Order <= target.Order`.
       - `sky` → all `ground` + `upper` + `roof` + `sky` below/at target.
   - **`manifest.world` & `[[Wiki-Links]]`:** Supports overland scale bar/pace, searchable `WorldLabels` (`DmOnly` filtered for TV), `WorldSubMapPins` (switches scene by `TargetDocId`/`LinkedDocTitle` or pans DM camera), and clickable `[[Target|Display]]` chips in DM dossiers resolving against `DmPins → WorldSubMapPins → WorldLabels`.
4. **Universal VTT (`.dd2vtt` / `.uvtt` / `.df2vtt`, `Services/UvttImportService.cs`, L1–93):** Decodes Base64 `image`, aligns `PixelsPerCell = resolution.pixels_per_grid` & `OffsetX/Y`, merges `line_of_sight` + `objects_line_of_sight` into `UvttWalls`, and converts `portals` bounds to map pixels.

### 6.5 Strict Zero-Spoiler Boundary Specification

| Data Path | DM Screen (`IsDmView == true`) | Player TV (`IsDmView == false`) | Enforcement Location |
| :--- | :--- | :--- | :--- |
| Active Scene & Floor | `StagedScene` / `DmActiveFloor` | `LiveTvScene` / `TvActiveFloor` | `MapViewportControl.cs:420`, `SceneViewModel.cs:783` |
| Startup Blackout Guard | Map stays editable on DM | Auto-engages Blackout if TV opens with `LiveTvScene == null`; `OnRender` returns early | `MainViewModel.cs:629`, `MapViewportControl.cs:411` |
| `.dcvtt` DM Reference Plate | Shown if `UseDmReferencePlate` | **Strictly blocked** (never loaded or returned as fallback) | `SceneViewModel.cs:622,792`, `DcvttFloorRuntime.cs:115` |
| Fog of War | Translucent (`DmFogOpacity`), toggleable `ShowFogOnDm` | **Always 100% solid opaque black** | `MapViewportControl.cs:501-545` |
| Tokens & Spell AoEs | All shown (+ hidden dashed, handles, labels) | Only `VisibleToPlayers == true`; no selection handles or labels | `TacticalOverlayRenderer.cs:33,104,144` |
| DM Note Pins (`DmPins`) | All floor pins + full dossier (`ReadAloud`, `Notes`, `Tags`, `[[Wiki-Links]]`) | Non-`.dcvtt`: **none**. `.dcvtt`: ONLY `RevealedToPlayers == true`, showing **only** `Code` + `Title` pill | `SceneViewModel.cs:822-833`, `MapViewportControl.cs:685-693` |
| VTT Walls, Doors, Lights, Rooms | Drawn as interactive DM guides & handles | **Never drawn** (only lighting/shadow/fog effects visible) | `MapViewportControl.cs:713-920` |
| World Labels (`WorldLabels`) | All labels (`DmOnly` badge) | `GetWorldLabelsForView(false)` excludes `DmOnly` | `SceneViewModel.cs:835-842` |
| Pencil, Ruler, Sonar Pings | Drawn on `StagedScene` | Drawn only when `LiveTvScene == StagedScene` (Ruler also requires `ShowRulerOnTv`) | `MapViewportControl.cs:548-573` |
| World Sub-Map Pins | Filtered to `DmActiveFloor?.Id` via `GetWorldSubMapPinsForView(true)` | Filtered to `TvActiveFloor?.Id` & `!DmOnly` via `GetWorldSubMapPinsForView(false)` (unlabeled dots) | `SceneViewModel.cs:847`, `MapViewportControl.cs:717` |

---

## 7. Application Lifecycle, Self-Updater, Dialogs & CI/CD Pipeline

### 7.1 Startup, Update Check & Async Save-on-Exit Sequence

```mermaid
sequenceDiagram
    participant OS as Windows OS
    participant MW as MainWindow
    participant VM as MainViewModel
    participant GUS as GitHubUpdateService
    participant DLG as CampaignPromptDialog

    OS->>MW: Launch via App.xaml StartupUri MainWindow.xaml
    MW->>VM: new MainViewModel - loads LocalAppData settings.json
    MW->>MW: MainWindow_Loaded - DisplaySettingsChanged, offline TV size, brand badge
    MW->>GUS: CleanupResidualUpdateFiles and ConsumeLastUpdateError
    MW->>VM: After 2500ms - CheckForUpdatesBackgroundAsync with 12h throttle
    Note over MW,DLG: Later - User clicks Close or Alt+F4
    MW->>MW: Window_Closing when _isExitConfirmed is false
    MW->>DLG: ShowDialog - 3 buttons if HasUnsavedChanges, else 2 buttons
    alt Cancel
        MW-->>OS: e.Cancel = true - abort exit
    else Save and Exit
        MW-->>OS: e.Cancel = true - defer close
        MW->>VM: Dispatcher.InvokeAsync SaveCampaignInteractiveAsync
        MW->>MW: If saved set _isExitConfirmed = true and Close
    else Exit Without Saving or Clean Exit
        MW->>MW: _isExitConfirmed = true - ClosePlayerWindow, VM.Dispose, Shutdown
    end
```

*Note:* `MainWindow.Loaded` handles CLI startup arguments via `MainViewModel.OpenStartupFilesAsync(Environment.GetCommandLineArgs().Skip(1))` so double-clicking an associated `.dicechaos` campaign or `.dcvtt` map bundle opens it directly on launch. `App.xaml.cs` currently has no global `DispatcherUnhandledException` hook.

### 7.2 `GitHubUpdateService` Architecture (`Services/GitHubUpdateService.cs`, L1–796)

- **`AppSemVer` (`L15-99`):** Parses `v?Major.Minor(.Patch)?(.4th)?(-prerelease)?(+build)?`. Enforces SemVer 2.0 ordering: `stable > prerelease`, numeric prerelease segments compare numerically (`beta.10 > beta.2`), `+commitsha` build metadata stripped. `GetCurrentAppVersion()` reads `AssemblyInformationalVersionAttribute` → `AssemblyName.Version` → `1.0.0`.
- **API & Channel Logic (`L214-289`):**
  - `includePrereleases == true` → `GET /repos/dicechaos/DiceChaosDisplay/releases?per_page=15` (filters out drafts, picks max `AppSemVer`).
  - `includePrereleases == false` → `GET /repos/dicechaos/DiceChaosDisplay/releases/latest` (404 returns `UpToDate` gracefully).
  - Unauthenticated public API (`15 s` API timeout, `15 min` download timeout); maps HTTP `403`/`429` to friendly rate-limit guidance and `HttpRequestException`/timeout to `UpdateCheckStatus.Error`.
- **Security & Integrity Pipeline (`L200-212, L291-466`):**
  1. **HTTPS Trusted Host Allowlist (`IsTrustedDownloadUri`):** Requires `https://` on `github.com`, `api.github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`, or `*.githubusercontent.com`. Checked pre-download and on final redirected ZIP URI (`resp.RequestMessage?.RequestUri`).
  2. **SHA-256 Verification (`L348-416`):** Prefers GitHub API asset `digest` field (`NativeSha256Digest`), falling back to `SHA256SUMS.txt` (`ParseExpectedSha256`). On hash mismatch, throws `InvalidDataException` and deletes the partial ZIP & staging directory.
  3. **ZIP-Slip Defense & Unwrapping (`ExtractZipSafely`, L418-466):** Normalizes every entry against `Path.GetFullPath(extractDir) + DirectorySeparatorChar`, rejecting escapes with `InvalidDataException`. Supports both flat-root ZIPs and single-folder wrapped ZIPs containing `DiceChaosDisplay.exe`.
- **Staging & Non-Destructive Replacement (`L507-673`):**
  - Writes `%LocalAppData%\DiceChaosDisplay\Updates\apply_update.ps1`.
  - Waits up to `20 s` for the running PID to exit (`+350 ms` settle), runs `robocopy $StagedDir $TargetDir /E /IS /IT /R:8 /W:1` (**intentionally omitting `/PURGE` and `/MIR`** so user `.dicechaos` campaigns and map files inside the portable folder are never deleted), cleans up staged files on exit code `< 8` (or writes `update_error.log` on `>= 8`), and relaunches `DiceChaosDisplay.exe`.
  - Uses `CanWriteToDirectory` probe (`L468-482`) to request UAC elevation (`Verb = "runas"`) only when installed in a read-only directory; `IsRunningFromDevBuildDirectory` (`L484-505`) warns developers before overwriting `bin/` outputs.

### 7.3 Secondary Dialogs & Offline Icon Tooling

- **`UpdateDialog` (`Views/UpdateDialog.xaml/.cs`):** Cancellable download/SHA-256 progress UI, beta channel toggle, raw release notes box, `Skip This Version` (`SkippedVersionTag`), `Install & Restart` (`ReadyStagedUpdate`).
- **`CampaignPromptDialog` (`Views/CampaignPromptDialog.xaml/.cs`):** Dark modal prompt supporting 3-button unsaved-changes mode, 2-button destructive confirm, and 2-button positive emerald primary mode (`BrandLogo_Click` → `dicechaos.com`).
- **`ShortcutsWindow` (`Views/ShortcutsWindow.xaml/.cs`):** Unified `F1` Help guide (`ShortcutsWindow(bool focusPerformanceTips = false)`) featuring the 2-column Controls/Touch cheat sheet plus the full-width emerald `PerformanceTipsCard` (6 tips for older laptops/Surface tablets, jumped to directly via `Help → Performance Tips`).
- **`AppIconGenerator` (`Services/AppIconGenerator.cs`, 898 lines):** Offline SkiaSharp procedural icon generator emitting 7-frame transparent 32bpp `AppIcon.ico` (`16–256px`), `AppIcon-256.png`, `AppIcon-1024.png`, and `AppIcon.svg`. Never invoked at app runtime; verified by `EngineAnd8KStressTests`.

### 7.4 GitHub Actions Release Pipeline (`.github/workflows/ci.yml`, L1–90)

1. Runs on `windows-latest` for every push to `main`, push to `v*` tags, and PR to `main` (`.NET 10.0.x`).
2. **Test Gate:** `dotnet test Tests/DiceChaosDisplay.Tests.csproj --configuration Release --verbosity normal`.
3. **Tag Release (`refs/tags/v*` only):** Parses SemVer tag → publishes self-contained `win-x64` (`-p:DebugType=none -p:DebugSymbols=false`) → zips flat-root `Releases/DiceChaosDisplay-<tag>-win-x64.zip` → compiles Inno Setup 6 installer `Releases/DiceChaosDisplay-<tag>-setup.exe` via `ISCC.exe` (`installer/DiceChaosDisplay.iss`) → writes UTF-8 `Releases/SHA256SUMS.txt` with checksums for both `.exe` and `.zip` → publishes GitHub Release via `softprops/action-gh-release@v2` using `RELEASE_NOTES.md`, auto-marking hyphenated tags (`-beta.3`) as `prerelease: true`.

---

## 8. Automated Test Suite Coverage Matrix

Total automated suite: **50 test methods (`47 [Fact]` + `3 [Theory]` × 4 rows) = 59 xUnit test cases** (`56` always-run synthetic cases + `3` optional real-fixture E2E tests using `Berlin_Magipunk_Funicular_4K_55in.dcvtt` when present in `Tests\Fixtures\` or `%USERPROFILE%\Downloads\`).

| Test File | `[Collection]` | Cases | Subsystems & Key Invariants Guarded |
| :--- | :--- | :-: | :--- |
| [Tests/DcvttIntegrationTests.cs](../Tests/DcvttIntegrationTests.cs) | `WpfUi` | 13 | `.dcvtt` v1.x schema/additive fields/ZIP-slip; lazy thumbnail decode; bottom-up composite stacks; per-floor VTT isolation & live door lighting + Undo; DM plate/pin/floor & multi-realm `WorldSubMapPins` (`LevelId` + `DmOnly`) spoiler isolation; `tvCalibration` + unbaked grid + World Atlas ruler + `.dicechaos` round-trip; fog coverage banners & `RevealAll` overriding LoS; zero-leak `RevealExterior` + atomic door auto-reveal + enclosed room toggle; 25-step fog undo cap sync, `ToggleRoomReveal` LoS override, live pin `[[Wiki-Links]]` & dirty tracking; undoable `HideAllFogForScene`, `PortalBlocksLightStates` round-trip & `[JsonIgnore]` pin JSON cleanliness; CLI `OpenStartupFilesAsync` `.dicechaos`/`.dcvtt` loading & flag filtering; 2 Berlin Funicular 7-floor E2E contracts (`< 80 ms` 38-light warm toggle) |
| [Tests/EngineAnd8KStressTests.cs](../Tests/EngineAnd8KStressTests.cs) | `WpfUi` | 20 | `ViewportMath` round-trips across `0°/90°/180°/270°`, cursor zoom anchor, 90° aspect swap, 5e ruler rules; 1-inch physical scale exact across `96/120/144/192` DPI; 8K `FogEngine` (`2048×1152` cap, `< 5 ms/step`, undo/PNG); 8K `MapAssetService` (`12` frozen `2048px` tiles); `.dd2vtt` & `.dicechaos` relative-path round-trip; `AppIconGenerator` 7-frame transparent ICO; unified Undo/Redo, Focus Mode & window icons; Player TV blackout auto-guard, queueing & Smart Floating Preview; `RemoveSceneAsync` detach-before-dispose & live TV blackout; concurrent `VlcFrameMailbox` zero-tear stress + non-blocking `VideoMapInstance.Dispose()`; pixel-exact 5e Cone tip hit-testing vs. `StreamGeometry.FillContains`, unified `[0.02, 20.0]` zoom clamp & crash-safe atomic `.dicechaos`/`settings.json` saves |
| [Tests/UxAndTouchInteractionTests.cs](../Tests/UxAndTouchInteractionTests.cs) | `WpfUi` | 13 | `ApplyTouchManipulation` pinch/pan across all 4 rotations; `TouchGestureProcessor` 220ms staggered cancel, sticky lift suppression & 500ms/12-DIP long-press; `TouchThemeService` tokens, 6-menu structure, `PerformanceTipsCard`, zero legacy `"DM Studio"` branding, all 3 `CampaignPromptDialog` modes; polygon drafts, AoE rotate buttons, Focus ambient visibility & floor stepping; **`MapViewportControl` render non-freeze test on mutable `WriteableBitmap`s**; `PlayerWindow` GC leak / event detachment check; Ruler mouse-capture release & `LostMouseCapture` hardening; scene-keyed wall cache isolation & single-fire `DiagonalInches` cascade; `PlayerWindow` Blackout-over-Handout Z-order, `.dcvtt` `kind` schema & zero real `settings.json` pollution |
| [Tests/GitHubUpdateTests.cs](../Tests/GitHubUpdateTests.cs) | `WpfUi` | 7 | `AppSemVer` numeric prerelease & stable precedence; beta/stable/draft/offline/403 API checks via `MockHttpHandler`; SHA-256 verify & tamper deletion, fail-closed missing-checksum rejection, UTF-8 BOM parsing, checksum redirect blocking, single-folder unwrap, ZIP-slip & untrusted HTTP rejection; multi-asset release (`setup.exe` + `.zip` + 2-line `SHA256SUMS.txt`) ZIP selection & `installer/DiceChaosDisplay.iss` contract; live `powershell.exe` execution of `apply_update.ps1` preserving user `.dicechaos`/`.dcvtt` files + `-RelaunchUnelevated` (`explorer.exe`) & recursive empty folder cleanup; `UpdateDialog` & `SkipUpdateVersion` |
| [Tests/PerformanceOptimizationTests.cs](../Tests/PerformanceOptimizationTests.cs) | `WpfUi` | 6 | Eco auto-detect thresholds, display-aware `ResolveMaxPlateDimension` (`3840` on 4K, `2048` on 1080p) & `StaticLights`; sparse 4K transparent tile culling (`3` culled) & logical coord preservation; DM-only repaint isolation (`tvRepaints == 0`); lazy lightmap/LoS allocation & localized door raycast (`10 → 2` lights); flicker LoS isolation, `Dispose()` cache reset & symmetric portrait/upscale lightmap resizing; Berlin Funicular Eco LRU floor eviction (`6 → 1` loaded floor) |

### Test Harness Patterns & Manual Verification Gaps
- **STA / Dispatcher Helpers:** WPF tests run via `RunOnSta` / `RunOnStaAsync` (`DispatcherSynchronizationContext` + `DispatcherFrame`) and lazily bootstrap `new App().InitializeComponent()`. Always pass `persist: false` to touch/perf/skip setters in tests.
- **Not Covered by Automated Tests (Verify Manually Before Releases):**
  1. `VideoMapService` live MP4 (`MediaPlayer`) and WebM/MKV (`LibVLC`) playback, looping, mute/volume, and Eco blackout suspension.
  2. Live multi-monitor Win32 `EnumDisplayMonitors`, `QueryDisplayConfig`, and cross-DPI `SetWindowPos` borderless placement.
  3. End-to-end interactive mouse/touch drags on `MapViewportControl`, `Window_Drop` file drag-and-drop, and `MainWindow_Closing` interactive exit prompts.
  4. Handout projection UI (`AddHandoutsFromFilesAsync`, `ProjectHandoutItem`, `ShowAdHocHandoutOnTv`) and visual rendering of `PlayerWindow`, hex grids, daylight plates, pencil strokes, and pings.
  5. Live `LaunchStagedUpdateInstaller` UAC elevation & PID-wait relaunch.

---

## 9. Critical Invariants, Footguns & Tech-Debt Watchlist

### 9.1 Non-Negotiable Engineering Invariants ("Never Break These")

1. **NEVER `.Freeze()` an `ImageBrush` wrapping a mutable `WriteableBitmap`:** `FogEngine.FogBitmap`, `DynamicLightingEngine.LightmapBitmap`, and `DynamicLightingEngine.DynamicLosFogBitmap` are live mutable `WriteableBitmap`s (`MapViewportControl.cs:521-525`). Freezing any `ImageBrush` pointing to them freezes the bitmap recursively and crashes subsequent `WriteableBitmap.Lock()` calls.
2. **ALWAYS `.Freeze()` background-decoded static map & tile bitmaps:** `MapAssetService` decodes on `Task.Run` threads; `OverviewBitmap`, `Thumbnail`, and every `MapTile.Bitmap` MUST remain frozen (`IsFrozen == true`) for cross-thread WPF rendering.
3. **Preserve Logical `PixelWidth`/`PixelHeight` When Downscaling Plates:** Eco capping (`maxPlateDimension`) scales physical tile bitmaps down while keeping `LoadedMapAsset.PixelWidth`/`PixelHeight` and tile `DestMapRect`/`ClipMapRect` in original logical pixel space so walls, doors, lights, tokens, and 1-inch grid calibration never drift.
4. **Never Double-Blend Transparent `.dcvtt` Plates:** When `IsTransparent == true`, `MapViewportControl.DrawSingleLoadedAsset` (`L633-675`) MUST NOT draw `HighResTiles` over `OverviewBitmap` and MUST clip every tile to `ClipMapRect` (excluding the `±2px` overlap strips).
5. **Run Door Auto-Reveal BFS While `portal.Closed` Is Still `true`:** `MainViewModel.TogglePortalClosed` (`L2008-2014`) MUST compute `WallAwareFogService.ComputeConnectedRegionMask` *before* setting `portal.Closed = false` so the room flood stops cleanly at the doorway instead of leaking across the map.
6. **Pair `InvalidatePortals` With `NotifyPortalGeometryChanged`:** Calling `LightingEngine.InvalidatePortals([portal])` without `floor.NotifyPortalGeometryChanged()` leaves stale cached raycast polygons (`DynamicLightingEngine.cs:90-106, 139`).
7. **Maintain Strict Player TV Spoiler Isolation:** Never pass `DmReferenceAsset`, unrevealed `DmPins`, `dmOnly` world labels, VTT guides, room badges, or translucent/disabled fog to `IsDmView == false`.
8. **Respect `ViewportRepaintTarget` Isolation:** DM-only camera, tool, selection, and overlay toggles MUST call `RequestViewportRepaint(ViewportRepaintTarget.Dm)` so 4K Player TV GPU surfaces aren't re-rendered unnecessarily.
9. **Keep `apply_update.ps1` Non-Destructive:** Never add `/PURGE` or `/MIR` to `robocopy` in `GitHubUpdateService.WriteApplyUpdateScript` (`L542`), or user `.dicechaos` campaigns and battlemaps stored beside the portable `.exe` will be wiped on update.
10. **Preserve `"Dice Chaos Display"` Branding & `persist: false` Test Hygiene:** Zero legacy `"DM Studio"` strings (enforced by `UxAndTouchInteractionTests`); always pass `persist: false` in tests for `SetTouchMode`, `SetPerformanceMode`, `SetStaticLightsEnabled`, and `SkipUpdateVersion`.

### 9.2 Verified Bugs, Footguns & Subtle Edge Cases (Prioritized Read-Only Audit)

| Severity | Location | Finding & Impact |
| :--- | :--- | :--- |
| **RESOLVED (was CRITICAL)** | `Models/DcvttModels.cs`, `ViewModels/SceneViewModel.cs`, `Controls/MapViewportControl.cs` | **Player TV `WorldSubMapPins` Floor & `DmOnly` Filtering:** Fixed via shared `SceneViewModel.GetWorldSubMapPinsForView(bool isDmView)` enforcing active `LevelId` and forward-compatible `DmOnly` isolation across both DM and Player TV (guarded by `WorldAtlasSubMapPins_StrictFloorAndDmOnlyIsolation_*`). |
| **RESOLVED (was HIGH)** | `Controls/MapViewportControl.cs`, `PlayerWindow.xaml.cs` | **Strong-Event Memory Leak on Player TV Toggle:** Fixed via idempotent `_subscribedVm` tracking (`Loaded`/`Unloaded`/`DetachViewModel`) and deterministic `PlayerWindow.Closed` teardown clearing `TvViewport` + `DataContext` (guarded by `PlayerWindow_OpenCloseCycle_DetachesTvViewport_AndAllowsGcCollection`). |
| **RESOLVED (was HIGH)** | `Services/VideoMapService.cs` | **LibVLC Threading / Shutdown Risks:** Fixed via POH-pinned 3-slot `VlcFrameMailbox` (`_lockCb` → `_unlockCb` → UI copy), lazy UI-thread `_vlcBitmap` creation (eliminating `_dispatcher.Invoke` deadlocks in `_formatCb`), `_vlcLifecycleLock` around `EndReached`, and non-blocking background LibVLC disposal keeping callbacks rooted via `GC.KeepAlive` (guarded by `VlcFrameMailbox_ConcurrentProducerConsumer_*`). |
| **RESOLVED (was HIGH)** | `ViewModels/MainViewModel.cs`, `MainWindow.xaml.cs` | **`RemoveScene` Detach-Before-Dispose & Safe TV Transition:** Fixed via `RemoveSceneAsync` atomically detaching both `LiveTvScene` and `StagedScene` before emitting notifications or disposing `scene`, auto-engaging TV Blackout when the live scene is removed while TV is open, and hydrating the replacement staged scene cleanly (guarded by `MainViewModel_RemoveSceneAsync_*`). |
| **RESOLVED (was HIGH)** | `Controls/MapViewportControl.cs` | **Ruler Tool Mouse-Capture Leak & `OnLostMouseCapture`:** Fixed via `_isDraggingRuler`, explicit left-button `ReleaseMouseCapture()` in `OnMouseUp` (keeping dragged line pinned; clearing on single tap), touch-abort cleanup, and defensive `OnLostMouseCapture` drag-state reset (guarded by `MapViewportControl_RulerDrag_*`). |
| **RESOLVED (was MEDIUM)** | `Services/GitHubUpdateService.cs` | **Updater Security & Staging Hardening:** Enforced fail-closed `requireSha256 = true` (rejecting releases lacking a verified hash), validated `sumResp` final redirected URI against `IsTrustedDownloadUri`, stripped UTF-8 BOM (`\uFEFF`) in `ParseExpectedSha256`, added `-RelaunchUnelevated` (`explorer.exe`) de-elevation after UAC updates, and added wrapped `staged\` parent + recursive empty staging pruning (`CleanupResidualUpdateFiles`). |
| **RESOLVED (was MEDIUM)** | `Services/DynamicLightingEngine.cs` | **Flicker LoS Isolation & `Dispose()` Reset:** Split `_lastLightmapSignature` and `_lastLosSignature` so flicker ticks never re-rasterize `DynamicLosFogBitmap` or re-raycast player vision tokens (`TotalLosRasterizations`), and reset all floor/portal/signature state inside `Dispose()`. |
| **RESOLVED (was MEDIUM)** | `Controls/MapViewportControl.cs` | **Scene-Scoped Wall Geometry Cache:** Added `_cachedWallSceneId` alongside `_cachedWallFloorId` and `_cachedWallCount` (and cleared it on `Unloaded`/`DetachViewModel`), eliminating cross-scene wall cache collisions. |
| **RESOLVED (was MEDIUM)** | `ViewModels/SceneViewModel.cs`, `ViewModels/MainViewModel.cs` | **Symmetric Lightmap Resize, 25-Step Fog Undo Sync & Room Reveal LoS Override:** `ApplyPerformanceBudget` now resizes symmetrically on both portrait maps and `Eco → Balanced` upscales (`640 ↔ 1024`); `TrimOverflowedFogHistory` keeps `_undoHistory` 1:1 synced with `FogEngine.MaxUndoSteps` (25); `ToggleRoomReveal` overrides `UseDynamicLosFog` and restores it cleanly on Undo. |
| **RESOLVED (was MEDIUM)** | `ViewModels/MainViewModel.cs` | **Collection Pin Wiring, Dirty Tracking & Single-Fire `DiagonalInches`:** Wired `CollectionChanged` on `Tokens`, `AoeTemplates`, and `DmPins` (refreshing live `[[Wiki-Links]]` on both `.dcvtt`-hydrated and newly placed pins); added `_isSuppressingDirtyTracking`-guarded dirty tracking for Grid & scene lighting; added `_isUpdatingTvProfile` re-entrancy guard and campaign-scoped `_suppressTvProfileSave` for `.dcvtt` `tvCalibration`. |
| **RESOLVED (was MEDIUM)** | `Services/FogEngine.cs`, `Services/WallAwareFogService.cs` | **Deterministic `SKMaskFilter` Disposal:** Wrapped `SKPaint` + optional `SKMaskFilter` in `FogPaintScope` (`FogEngine`) and explicit `using var blurFilter` (`WallAwareFogService.DrawMaskToCanvas`) to eliminate native mask filter finalizer churn. |
| **RESOLVED (was LOW)** | `MainWindow.xaml.cs`, `PlayerWindow.xaml`, `TacticalOverlayRenderer.cs`, `ViewportMath.cs`, `CampaignStorageService.cs`, `DcvttModels.cs`, `TacticalElements.cs`, `FEATURES.md`, `Tests/*.cs` | **All 11 UX, Geometry, Atomic Storage, Docs & Test Hygiene Items:** Routed `SceneMenu_ResetFog_Click` through undoable `HideAllFogForScene`; switched `OpenTvRulerCalibration_Click` to `InspectorTabControl.SelectedIndex = 3`; routed `Ctrl+Shift+Z` to Redo (+ updated `ShortcutsWindow.xaml`); layered `BlackoutSplashOverlay` above `HandoutPresenterOverlay` in `PlayerWindow.xaml`; unified pixel-exact 5e Cone hit-testing in `TacticalOverlayRenderer.IsPointInAoe` (matching `BuildConeGeometry`); unified zoom clamp on `ViewportMath.MaxZoom = 20.0`; upgraded `CampaignStorageService` to atomic temp-file replacement; persisted `PortalBlocksLightStates`; added `[JsonIgnore]` on `DmPinModel` computed properties; refreshed `FEATURES.md` to `v1.1.0`; added `[Collection("WpfUi")]` to `DcvttIntegrationTests`, suppressed startup/test `settings.json` writes, and fixed `CreateTwoFloorBundle` schema keys. |

### 9.3 Structural Hotspots & Safe Refactoring Guidance

Five files account for **~41% of the entire codebase**:
1. **`Controls/MapViewportControl.cs` (`2,676` lines):** Combines rendering (`OnRender`), 12-tool mouse/touch/keyboard input state machines, hit-testing, 3×3 grid alignment, and dynamic context menu construction. *Safe split:* extract `ViewportContextMenuBuilder`, `ViewportHitTester`, and `GridAlign3x3Controller` without altering `OnRender` Z-order.
2. **`ViewModels/MainViewModel.cs` (`2,498` lines):** Acts as God-ViewModel spanning campaign I/O, scene/floor orchestration, camera/TV sync, tactical tool defaults, fog/door helpers, handouts, touch/perf settings, and updater state. *Safe split:* extract `TvCalibrationViewModel` and `UpdateCheckCoordinator` while keeping `MainWindow` binding paths intact via delegating properties.
3. **`MainWindow.xaml` (`1,861` lines) & `MainWindow.xaml.cs` (`1,237` lines):** Monolithic single-window XAML with inline control styles and 70+ code-behind click handlers. *Safe split:* extract the 4 Right Inspector tabs and Floating `FLR` Rail into dedicated `UserControl`s sharing the inherited `DataContext`.
4. **`ViewModels/SceneViewModel.cs` (`1,223` lines):** Mixes generic scene hydration, `.dcvtt` multi-floor decoding/LRU eviction, World Atlas search, and unified Undo/Redo. *Safe split:* extract `DcvttFloorCacheManager`.

---

## 10. Bug-Fix & Feature Extension Cookbook ("Where to Edit For…")

| Task / Bug Scenario | Primary File(s) & Symbols to Edit | Watch Out For / Tests to Run |
| :--- | :--- | :--- |
| **Add a new DM Canvas Tool** | `Models/Enums.cs` (`DmToolMode`) → `Themes/Icons.xaml` → `MainWindow.xaml` (Left Tool Rail + Row 1 `EnumMatchVis` strip) → `MainWindow.xaml.cs` (`Window_PreviewKeyDown` hotkey) → `Controls/MapViewportControl.cs` (`OnMouseDown`/`Move`/`Up` + `DrawDmExclusiveOverlays`) → `Views/ShortcutsWindow.xaml` | Ensure touch gestures (`TouchGestureProcessor` / `EndOrAbortActiveSingleTouchAction`) cleanly cancel/rollback the new tool on 2-finger pinch. Run `UxAndTouchInteractionTests`. |
| **Fix a Fog of War / Exterior Reveal / Door Auto-Reveal Bug** | `Services/FogEngine.cs` (painting/feather/undo), `Services/WallAwareFogService.cs` (512px barriers, jamb extension, BFS, side probes), `ViewModels/MainViewModel.cs` (`RevealExteriorFog`, `TogglePortalClosed`, `RevealOrHideEnclosedRoomAt`) | Keep `ComputeConnectedRegionMask` running *before* flipping `portal.Closed = false`. Never freeze `FogBitmap` or its DM hatch `ImageBrush`. Run `DcvttIntegrationTests` + `EngineAnd8KStressTests`. |
| **Fix Dynamic Lighting, Door Shadows, Flicker, or Dynamic LoS** | `Services/DynamicLightingEngine.cs` (`CollectActiveOccluders`, `ComputeVisibilityPolygon`, `InvalidatePortals`, `RasterizeLightmap`, `RasterizeDynamicLosFog`), `Controls/MapViewportControl.cs` (`L460-499`, `HasActiveFlickerNow`) | Always pair `InvalidatePortals` with `floor.NotifyPortalGeometryChanged()`. Remember closed windows pass light (`!BlocksLightWhenClosed`) while blocking fog flood. Run `DcvttIntegrationTests` + `PerformanceOptimizationTests`. |
| **Fix a Player TV Spoiler Leak** | `Controls/MapViewportControl.cs` (`OnRender` `IsDmView` gates, `DrawPlayerSafeDcvttOverlays`), `ViewModels/SceneViewModel.cs` (`GetActiveFloorForView`, `GetCompositeStackForView`, `GetPinsForView`, `GetWorldLabelsForView`), `ViewModels/DcvttFloorRuntime.cs` (`GetBestAssetForView`), `PlayerWindow.xaml` | Verify all 13 paths in Section 6.5. Run `DcvttIntegrationTests.DcvttSpoilerIsolation_*`. |
| **Add a `.dcvtt` Manifest Field or World Atlas Feature** | `Models/DcvttModels.cs` (camelCase `[JsonPropertyName]`) → `Services/DcvttImportService.cs` (`ValidateManifest`, `InspectBundleAsync`, `ConvertLevelVttToPixels`) → `ViewModels/SceneViewModel.cs` & `DcvttFloorRuntime.cs` → `MainWindow.xaml` / `MapViewportControl.cs` | Maintain SemVer `1.x` backward compatibility (new fields must be nullable/optional). Run `DcvttIntegrationTests`. |
| **Add a Persistent User Setting** | `Services/CampaignStorageService.cs` (`AppUserSettings`) → `ViewModels/MainViewModel.cs` (load in ctor, add `Set*(..., bool persist = true)` helper) → `MainWindow.xaml` (menu/toggle binding) | Always support `persist: false` so unit tests never pollute `%LocalAppData%\DiceChaosDisplay\settings.json`. |
| **Add a Campaign-Level Persisted Field (`.dicechaos`)** | `Models/CampaignProject.cs` (`CampaignProject` or `MapScene`) → `Services/CampaignStorageService.cs` (`CreateNormalizedShallowCopy` if path-normalized!) → `ViewModels/SceneViewModel.cs` (`PersistRuntimeStateToModel`) → `MainViewModel.cs` (dirty flag) | Add `[JsonIgnore]` on computed helper properties so JSON stays clean. Verify round-trip in `EngineAnd8KStressTests` & `DcvttIntegrationTests`. |
| **Fix 1-Inch Miniature Scale, DPI, or Multi-Monitor TV Placement** | `Services/DisplayCalibrationService.cs` (`CalculatePhysicalPpi`, `CalculateOneInchZoom`, `PositionBorderlessWindowOnMonitor`, `PositionFloatingPreviewWindowOnMonitor`), `PlayerWindow.xaml.cs` (`ShouldUseFloatingPreview`, `ApplyDisplayPlacement`), `ViewModels/MainViewModel.cs` (`UpdateTvCameraSync`, `EffectiveTvPhysicalPpi`) | Check `app.manifest` (`PerMonitorV2`) and verify across `96/120/144/192` DPI in `EngineAnd8KStressTests.DisplayCalibration_*`. |
| **Adjust `⚡ Eco` Mode or Low-End Hardware Budgets** | `Services/PerformanceProfileService.cs` (`ShouldRecommendEcoMode`, `BuildBudget`, `ResolveMaxPlateDimension`) → consumers in `MapAssetService.cs`, `SceneViewModel.cs`, `VideoMapService.cs`, `MapViewportControl.cs`, `Views/ShortcutsWindow.xaml` | Preserve native 4K on 4K TVs (`ResolveMaxPlateDimension`). Run `PerformanceOptimizationTests`. |
| **Adjust Touch Hit Targets, Gestures, or UI Density** | `Services/TouchThemeService.cs` + `Themes/DarkControls.xaml` (12 `Ui*` `DynamicResource` tokens), `Services/TouchGestureProcessor.cs` (480ms / 220ms / 12-DIP constants), `Controls/MapViewportControl.cs` (`GetHitMultiplier`, `OnTouch*`, `OnLongPressTimerTick`) | Ensure color swatches keep explicit `MinHeight` overrides so `UiControlMinHeight` (`40`) doesn't stretch them. Run `UxAndTouchInteractionTests`. |
| **Modify Spell AoEs, Under-Mini Rings, Ruler, or Grids** | `Controls/TacticalOverlayRenderer.cs`, `Controls/GridRenderer.cs`, `Services/ViewportMath.cs`, `Models/TacticalElements.cs`, `Models/GridSettings.cs` | Keep `HitTestHoveredAoe` in `MapViewportControl.cs` synchronized with `TacticalOverlayRenderer` geometry. Remember `NewAoeShape/SizeFeet` live-edit `SelectedAoeTemplate`. |
| **Fix Video Battlemap Playback or Audio** | `Services/VideoMapService.cs` (WPF `MediaPlayer` + LibVLC offscreen callbacks), `ViewModels/MainViewModel.cs` (`UpdateVideoSuspensionState`), `MainWindow.xaml` (Tab 2 `Grid & Media`) | Test both `.mp4` (WPF path) and `.webm` (LibVLC path) manually, including blackout/scene switching and app shutdown. |
| **Modify Keyboard Shortcuts or Help Window** | `MainWindow.xaml.cs` (`Window_PreviewKeyDown`), `Controls/MapViewportControl.cs` (`OnKeyDown`), `PlayerWindow.xaml.cs` (`Window_PreviewKeyDown`), `Views/ShortcutsWindow.xaml`, `README.md` | Keep `TextBox` focus guard (`F12`/`Esc` exceptions) intact and update `ShortcutsWindow.xaml` to match. |
| **Modify Self-Updater, Release Packaging, or CI** | `Services/GitHubUpdateService.cs`, `Views/UpdateDialog.xaml/.cs`, `MainWindow.xaml.cs` (`OpenUpdateDialogAndApplyAsync`), `.github/workflows/ci.yml`, `DiceChaosDisplay.csproj` (`<Version>`), `RELEASE_NOTES.md` | Preserve HTTPS host allowlist, SHA-256 verification, ZIP-slip defense, and `/PURGE`-free `robocopy`. Run `GitHubUpdateTests`. |
| **Modify Branding, Exit Prompt, or App Icons** | `MainWindow.xaml` (`BrandWebsiteButton`/`BrandBadgeText`), `MainWindow.xaml.cs` (`UpdateResponsiveBrandBadge`, `BrandLogo_Click`, `Window_Closing`), `Views/CampaignPromptDialog.xaml/.cs`, `Services/AppIconGenerator.cs` | Never introduce `"DM Studio"` strings (tested in `UxAndTouchInteractionTests`); verify `AppIconGenerator` ICO test in `EngineAnd8KStressTests`. |
