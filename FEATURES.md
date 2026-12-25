# Dice Chaos Display — Website & Product Feature Reference (`v1.1.0`)

## 1. Product Positioning & Copy-Ready Blurbs

- **One-Line Tagline Options:**
  - *"Zero-lag 4K/8K multi-floor battlemaps, dynamic lighting & wall-aware Fog of War, and true 1-inch physical miniature scale for tabletop TVs."*
  - *"The native Windows tabletop battlemap display built specifically for playing D&D and TTRPGs with real miniatures on a TV."*
  - *"Bring your tabletop TV to life—multi-story `.dcvtt` bundles, instant door-click room reveals, exact 1-inch mini calibration, and zero browser lag."*
- **Short Website Summary:**
  - **Dice Chaos Display** is a native, offline-first Windows desktop application designed for Dungeon Masters and Game Masters who run in-person tabletop RPGs on a flat-screen TV, digital gaming table, or projector. It pairs a private **DM Control Screen** with a spoiler-free borderless **Player TV Display**, delivering smooth 4K/8K multi-floor `.dcvtt` bundles, static and animated battlemaps, wall-aware Fog of War, dynamic door-occluded lighting, true 1-inch physical miniature scaling, touchscreen ergonomics, and glowing under-miniature condition and spell overlays—with no subscriptions, no accounts, and no web-browser stutter.
- **Core Design Philosophy:**
  - **Built by Dice Chaos ([dicechaos.com](https://dicechaos.com)) for Real Dice & Physical Minis:** Crafted around real handcrafted polyhedral dice and physical miniatures sitting on TV glass—enhancing in-person tabletop play instead of forcing players into browser tabs or monthly VTT subscriptions.
  - **Part of the Dice Chaos Tabletop Suite:** Built side-by-side with **[Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)** / **Dice Chaos Compass** (offline multi-floor battlemap & world atlas cartography with native `.dcvtt` and `.dd2vtt` export), **[Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)** (offline campaign mind-map, faction/conspiracy board, and 2nd-screen lore display), and **[Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)** (free offline parametric 3D polyhedral dice master, matched insert blank & MSLA resin support studio)—forge custom dice masters in *Masters*, organize your world in *Connections*, paint multi-story battlemaps & world atlases in *Maps*/*Compass*, and run them under real handmade resin dice and miniatures on TV glass in *Display*!
  - **100% Local, Offline & Private:** Runs natively on your machine with local files (`.dicechaos` campaigns, `.dcvtt` multi-floor bundles, `.dd2vtt`/`.uvtt` maps, images, and videos). Zero cloud lock-in, zero internet requirement on game night, and zero recurring fees.

---

## 2. Dual-Screen Control & Spoiler-Free Player TV Broadcast System

- **Private Stage-and-Push Workflow:**
  - Load, inspect, edit Fog of War, open secret DM dossiers, or align grids privately on the **DM Screen** (`Staged on DM Only`) while players continue viewing the current active map on the TV.
  - Broadcast the staged map to the table whenever you are ready via **Push to TV** (`Ctrl+Enter` or double-clicking a scene card), or enable the **Auto-Push** checkbox for instant 1-click scene switching.
  - Truthful broadcast status indicators across the top HUD and scene cards clearly distinguish **`● LIVE ON TV`**, **`◌ QUEUED (TV OFF)`**, and **`● STAGED ON DM ONLY`**, plus automatic **100% Fogged** and **Blacked Out** warning banners so the DM always knows why a Player TV screen is dark.
- **True 1-Click Player TV Power Toggle (`F12`):**
  - Turn the Player TV window **ON** or **OFF** anytime via the stateful top-bar toggle button (`TV Off` ⇄ `● TV Live` / `● TV Preview`), the `TV` menu, **`F12`**, or pressing **`Esc`** while the TV window is focused.
  - Turning the TV **OFF** cleanly closes the player display back to the Windows desktop and halts secondary viewport rendering while preserving your exact queued scene, camera framing, handouts, and blackout state.
  - Launches on secondary TVs with `ShowActivated = false` so the DM never loses keyboard focus mid-encounter.
- **Smart Single-Monitor Prep Mode & HDMI Hotplug Detection:**
  - Automatically detects if the selected display is the same monitor hosting Dice Chaos Display (e.g., prepping on a laptop away from the game table) and opens a **resizable 16:9 Floating Preview Window** (`● TV Preview`) instead of trapping your screen behind a borderless overlay (with a manual *Force Fullscreen* menu override if ever needed).
  - Listens to live Windows display changes (`DisplaySettingsChanged`) so plugging in or unplugging an HDMI TV mid-session automatically refreshes connected monitors and adapts window placement.
- **Instant Panic Blackout & Custom Campaign Standby Screen (`B`):**
  - Instant **`B`** hotkey toggles a **100% pure pitch-black** curtain (or an optional custom **Campaign Splash Image + Banner Title**) that covers both the live battlemap and any active projected handout.
  - **Automatic Spoiler Guard:** Toggling the Player TV **ON** before any scene has been pushed—or removing the currently live scene while the TV is open—automatically engages Blackout so players never see an unprepped flash.
- **Tabletop TV & Projector Rotation (`0° / 90° / 180° / 270°`):**
  - Rotate the Player TV output in 90-degree increments independently of Windows display settings—ideal for TVs laid flat inside custom gaming tables or players seated across the opposite side of the table.

---

## 3. Native `.dcvtt` (`v1.0.0`) Multi-Floor & World Atlas Engine

- **Compact 1-Drop Multi-Story Bundles:**
  - Drop a single `.dcvtt` archive to load multi-floor dungeons, airships, towers, or overland World Atlases with instant lazy thumbnail registration (`thumb.webp`) and on-demand floor plate decoding.
- **Floating `FLR` Floor Switcher & Bottom-Up Alpha Compositing:**
  - Switch party elevation in 1 click via the floating **`FLR`** rail (`B1`, `1F`, `2F`, `ROOF`, `SKY`) or `PageUp` / `PageDown`, with optional **Sync TV Floor** decoupling so the DM can peek upstairs privately.
  - Automatically composites transparent upper/roof/sky plates cleanly over lower ground floors while isolating underground basement levels, with live **Day / Night** plate switching and DM-only **DM Reference Plate** preview.
- **Interactive Encounter Dossiers & Strict Spoiler Isolation:**
  - Numbered DM encounter pins (`#1`, `#2`, …) display boxed **Read-Aloud** text, full DM notes, `#tags`, and clickable **`[[Wiki-Links]]`** that jump straight to linked pins, world labels, or scenes.
  - Unrevealed DM pins (`revealedToPlayers: false`), `dmOnly` world labels, `dmOnly` sub-map pins, VTT wall/door guides, and DM reference plates **never** render onto the Player TV; individual pins can be revealed onto the Player TV live with 1 click.
- **World Atlas Mode:**
  - Supports overland maps with calibrated **`scaleBar`** rulers, automatic travel-pace duration readouts (`walk` / `horse` / `ship`), searchable world labels, and cross-scene **`subMapPins`** navigation.

---

## 4. Wall-Aware Fog of War, Dynamic Lighting & 1-Click Rooms

- **Sub-Millisecond Zero-Copy Fog Engine:**
  - Powered by SkiaSharp `SKBlendMode.DstOut` alpha masking mapped directly into a WPF `WriteableBitmap` back-buffer (~1 ms per brush step even on 8K maps) with adjustable **Soft Feathered Edges (`0%–100%`)**.
- **Wall-Aware Exterior Fog & Door-Click Auto-Reveal:**
  - **`🌤 Reveal Outside`:** 1-click BFS flood-fill reveals outdoor streets, courtyards, and canals while leaving every closed building interior 100% shrouded in fog.
  - **Door-Click Auto-Reveal:** Click any closed `.dcvtt` door, gate, or hatch in Select mode to swing it open and atomically reveal the connected room interior behind it—with a single `Ctrl+Z` undoing both the door state and the room reveal together.
  - **Double-Click Enclosed Room Toggle:** Double-click inside any wall-bounded room on a `.dcvtt` floor to toggle fog for that room cleanly.
  - **Right-Click Portal Controls:** Lock/unlock portals and toggle whether a closed door or window blocks light (`BlocksLightWhenClosed`), with overrides persisted in `.dicechaos` saves.
- **Per-Floor Dynamic Lighting & Zero-Leak Line-of-Sight (`👁 Dynamic LoS`):**
  - Real-time 2D raycast shadows from per-floor point lights and directional spotlights (`coneAngleDeg`, `directionRad`, `flicker`) plus ambient lighting presets (`Day`, `Dusk`, `Midnight Noir`, etc.), strictly isolated per floor with zero cross-floor light bleed.
  - Toggle **`👁 Dynamic LoS`** (with per-floor **`🌤 Exterior Lit`**) so walls and closed doors naturally carve live player visibility without light leaking across building walls.
- **Interactive Fog Painting & Pre-Prepped 1-Click Rooms:**
  - **Fog Brush (`2`)**, **Fog Box (`3`)**, **Fog Polygon (`4`)**, and **1-Click Fog Rooms (`5`)** with instant **`Right-Drag`** inverse painting and independent DM translucent preview vs. 100% solid opaque black Player TV fog.

---

## 5. True 1-Inch Physical Miniature Scale & Display Calibration

- **Per-Monitor V2 High-DPI Precision:**
  - Queries native Win32 physical pixel bounds and per-monitor DPI scaling (`100%`, `125%`, `150%`, `200%+`) so 1 tactical grid square renders at **1.00 real physical inch** (`25.4 mm`) on the TV glass regardless of Windows UI scaling.
  - Automatically applies `.dcvtt` `tvCalibration` metadata (`diagonalInches`, `exactPpi`) for the active session without overwriting your saved global TV profile.
- **Two Calibration Workflows:**
  - **Instant TV Diagonal Size Presets (`32"`, `43"`, `50"`, `55"`, `65"`):** Auto-calculates hardware Pixels-Per-Inch (PPI).
  - **Live On-TV 1-Inch Physical Ruler:** Projects a 1-inch calibration square/circle directly onto the TV glass and jumps straight to the **`TV & 1"`** slider tab so you can match a real miniature base 1:1.
- **Three TV Camera Sync Modes & Effortless Framing:**
  - **Lock TV to 1-Inch Physical Mini Scale**, **Mirror DM Pan & Zoom**, or **Independent TV Camera**.
  - Drag the **`✥ TV VIEW`** pill badge from any tool, use **`Ctrl + Middle-Drag`**, or press **`C`** to center the TV at the cursor—even while the TV is OFF (`PRE-AIM` guide).

---

## 6. Zero-Lag 4K / 8K Battlemaps, Animated Videos & Low-End Hardware Optimization

- **Tiled 4K / 8K GPU Pyramid & Sparse Transparent Tile Culling:**
  - Decodes high-resolution maps asynchronously into an overview layer plus frozen **`2048×2048` high-res GPU tiles**, skipping empty transparent tiles on upper `.dcvtt` floors for massive RAM savings.
- **Looping Animated Video Battlemaps:**
  - Native **`MP4`**, **`WEBM`**, **`MKV`**, **`AVI`**, and **`MOV`** playback via airspace-free WPF `MediaPlayer` + lock-free triple-buffered `LibVLCSharp` rendering underneath grids, tokens, AoEs, and Fog of War.
- **Universal VTT (`.dd2vtt` / `.uvtt` / `.df2vtt`) & Static Images (`PNG`, `JPG`, `WEBP`, `BMP`):**
  - Drag-and-drop single or multiple maps straight from Explorer, with automatic `.dd2vtt` grid sizing and DM wall/portal guides.
- **`⚡ Eco` Mode & `Static Lights` for Older Laptops & Surface Tablets:**
  - Automatically detects lower-RAM / integrated-GPU laptops (`<= 8 GB` RAM or `<= 4` cores) and scales internal lightmaps, LRU floor caching, and idle video suspension while **preserving full native 4K sharpness on 4K TVs**.
  - **`Static Lights`** freezes animated torch flicker for **0% idle CPU/GPU usage** between moves, paired with an in-app **`F1` / `Help → Performance Tips`** guide.

---

## 7. Physical-Miniature Tactical Overlay Suite & Touchscreen Ergonomics

- **Under-Mini Glowing Condition & Aura Rings (`T`):**
  - Glow-only default + 1-click 5e presets (`Concentrating`, `Bloodied`, `Blessed`, `Hexed`, `Poisoned`, `Prone`, `Aura 10ft`, `Spirit 15ft`), `1×1` to `10×10` footprints, outer aura rings up to `120ft`, grid snapping, and auto-numbered digital **Monster Tokens**.
- **5e Spell Area-of-Effect (AoE) Templates (`A`):**
  - Accurate **`Sphere`**, **`5e Cone`** (with exact arc-tip hit-testing), **`Cube`**, and **`Line`** overlays (`5ft`–`500ft`), elemental swatches, live rotation (`Shift + Mouse Wheel` or on-screen rotate controls), hover-only labels, and 1-click **Clear All AoEs**.
- **3×3 Visual Grid Matcher (`6`), Square/Hex Grids, Multi-Rule Ruler (`9`), Sonar Ping (`8` / `Alt+Click`), & Pencil (`7`):**
  - Align baked grids in seconds, switch Square / Hex Flat / Hex Pointy grids, measure `5-5-5` / `5-10-5` / `Euclidean` distances, fire animated neon sonar beacons, and sketch freehand tactical notes.
- **First-Class Touchscreen & Tablet Support (`👆 Touch` Mode):**
  - **2-Finger Pinch-Zoom & Pan** from any active tool (automatically rolling back accidental staggered single-finger strokes), **`480–500 ms` Press-and-Hold** context menus, swipeable rails/inspector, and 1-tap **`👆 Touch`** enlarged hit targets and spacing.

---

## 8. Handouts, Crash-Safe Campaigns & Built-In GitHub Self-Updater

- **Pre-Staged Handout Gallery & Ad-Hoc Flash Presenter:**
  - Stage NPC portraits, monster art, letters, and puzzles with visual thumbnails and project them fullscreen on the Player TV (auto-rotated to match table orientation).
- **Atomic Crash-Safe `.dicechaos` Campaigns & Save-on-Exit Protection:**
  - Single-file `.dicechaos` JSON campaigns persist scenes, per-floor fog masks, portal closed/locked/light-blocking overrides, 1-click rooms, grids, rings, AoEs, pencil strokes, DM pins, handouts, and TV calibration using atomic temp-file replacement so mid-write crashes never corrupt saves.
  - Dark 3-button **Save & Exit / Exit Without Saving / Cancel** confirmation dialog prevents accidental data loss.
- **Unified Multi-Domain Undo / Redo (`Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z`):**
  - Chronologically reverses Fog strokes, Reveal/Hide/Exterior fog, Scene Card Fog Reset, Door toggles & auto-reveals, 1-Click Rooms, AoEs, Mini Rings, Pencil sketches, and DM Pins.
- **Built-In GitHub Self-Updater (`Help → Check for Updates`):**
  - Silently checks GitHub Releases on startup (including optional beta release notifications), validates downloads with fail-closed **`SHA-256`** checksum verification + HTTPS host allowlist + ZIP-slip protection, and applies upgrades via non-destructive `robocopy` (never deleting user `.dicechaos` campaigns or battlemaps).

---

## 9. Technical Summary (For Download / Specs Section)

- **Platform:** Native Windows (`x64`, Windows 10 / Windows 11) with Per-Monitor V2 High-DPI awareness.
- **Runtime & Rendering Stack:** `.NET 10` WPF hardware-accelerated `MatrixTransform` viewport + `SkiaSharp` zero-copy alpha & lighting compositing + `LibVLCSharp` triple-buffered offscreen video decoding.
- **Supported Map & Media Formats:**
  - **Multi-Floor & World Atlas Bundles:** `.dcvtt` (`v1.0.0`, ZIP + WebP/PNG plates + walls/portals/lights/DM dossiers)
  - **Static Maps:** `.png`, `.jpg`, `.jpeg`, `.webp`, `.bmp` (tested up to `8192×8192` 8K+ resolutions)
  - **Universal VTT Bundles:** `.dd2vtt`, `.uvtt`, `.df2vtt` (auto-grid + wall/portal extraction)
  - **Animated Video Maps:** `.mp4`, `.webm`, `.mkv`, `.avi`, `.mov`
  - **Campaign Project:** `.dicechaos`
