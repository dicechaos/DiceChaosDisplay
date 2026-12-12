## Dice Chaos Display — `v1.1.0-beta.1` (Beta Pre-Release)

Welcome to **`v1.1.0-beta.1`** of **Dice Chaos Display** by **[Dice Chaos](https://dicechaos.com)**!

This major beta release adds full native multi-floor **`.dcvtt` v1.0.0** support, **Wall-Aware Exterior Fog & Door-Click Auto-Reveal**, a complete **Touchscreen & UX Overhaul**, a **Low-End Laptop Optimization Pass (`⚡ Eco` Mode)**, **built-in GitHub Self-Updating**, and a **dark Save-on-Exit prompt**.

> **Part of the Dice Chaos Tabletop Suite:** Built side-by-side with **[Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)**, **[Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)**, and **[Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)** — or equip your table with handmade dice at **[dicechaos.com](https://dicechaos.com)**.

---

### Downloads
- **Windows (x64):**
  - **[DiceChaosDisplay-v1.1.0-beta.1-win-x64.zip](https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.1/DiceChaosDisplay-v1.1.0-beta.1-win-x64.zip)** *(Self-contained portable `.zip` — extract anywhere and run `DiceChaosDisplay.exe`; no `.NET` runtime or codec installs required)*
  - **`SHA256SUMS.txt`** is attached to this release for automatic cryptographic verification by the built-in updater (and manual checksum verification).

> **Windows SmartScreen Note:** Because builds are not yet signed with a commercial code-signing certificate, Windows may display *"Windows protected your PC"* on first launch. Click **More info** -> **Run anyway**.

---

### What's New in `v1.1.0-beta.1`

#### Native Multi-Floor `.dcvtt` (`v1.0.0`) Engine
- **1-Click / Drag-and-Drop Multi-Story Bundles:** Lazily decodes `thumb.webp` on library import and composites `underground`, `ground`, `upper`, `roof`, and `sky` plates bottom-up with clean alpha layering (plus optional Daylight and DM-only Reference plates).
- **Per-Floor Dynamic VTT Walls, Doors, Lights & Fog:** Strictly isolated per floor with sub-pixel grid alignment, live click-to-toggle `door` / `gate` / `hatch` / `window` portals (`Open All` / `Close All` + Undo/Redo), directional spotlight cones, ambient presets, and automatic **1-inch TV calibration** from `manifest.canvas.tvCalibration`.
- **Spoiler-Free DM Encounter Dossiers & World Atlas Mode:** Numbered DM pins with boxed Read-Aloud copy buttons, tags, `[[Wiki-Link]]` jump chips, live per-pin Player TV reveal toggles, and World Atlas scale bar / travel pace / label jump search.

#### Wall-Aware Exterior Fog, Door Auto-Reveal & Zero-Leak Dynamic LoS
- **1-Click `🌤 Reveal Outside` (Manual Fog):** Flood-reveals the entire outdoors while stopping cleanly at every `.dcvtt` wall and closed portal (including closed windows), keeping closed buildings 100% fogged (`Ctrl+Z` undoable).
- **Door-Click Auto-Reveal:** Clicking a closed door open in Manual Fog mode automatically flood-reveals the enclosed hidden room behind that doorway in the same Undo step.
- **Zero-Leak `👁 Dynamic LoS` (`🌤 Exterior Lit`):** Keeps outdoors visible while sealing closed interior rooms under solid black Player TV fog even when they have indoor lamps — opening a door immediately reveals that room live, and closing it re-hides it (automatically defaults OFF on `underground` basement floors).
- **Right-Click / Long-Press Enclosed Room Toggle:** Right-click or long-press inside any wall-bounded room to **`🪣 Reveal Enclosed Room Here`** or **`🌑 Hide Enclosed Room Here`**.

#### Touchscreen & UX Overhaul
- **Multi-Touch Gestures:** Smooth 2-finger pinch-zoom & pan across all tools (with staggered stroke rollback), 500 ms stationary press-and-hold context menus, and `1.55×` expanded fingertip hit targets.
- **Live `👆 Touch` Density Mode:** Enlarges buttons, menus, sliders, checkboxes, scrollbars, and tool rail live across all windows (persisted across restarts).
- **Cleaner Layout & TV Visibility Clarity:** Pinned top Fog/Light quick strip (`☀ Reveal`, `🌤 Outside`, `🌑 Hide`, `☀ Light`, `👁 LoS`), DM-only diagonal fog hatch, conditional 100%-Fogged & Blackout DM banners, floating Polygon Draft action pill, `⋮` Scene Card menus, and updated **`F1` Keyboard, Mouse & Touch Controls** guide.

#### Low-End Laptop Optimization Pass (`⚡ Eco` Mode)
- **Hardware-Aware Performance Modes (`Auto` / `Balanced` / `⚡ Eco`):** Automatically engages Eco defaults on older 8 GB i3/i5 integrated-GPU laptops while preserving native **4K** whenever plugged into a 4K TV.
- **Silent Idle & Low-RAM Architecture:** Split DM-only vs. Player TV repaint channels (zero unnecessary 4K TV redraws), transparent-tile culling & tight bounding-box trimming, strict LRU floor eviction, localized door-toggle raycasts, cached WPF vector/grid/text geometry, hardware-accelerated LibVLC video decode, gentle slow flicker in Eco, and a **`Static Lights (No Flicker · 0% Idle CPU)`** toggle.

#### Built-In GitHub Self-Updater & Polish
- **Automatic Update Checks & 1-Click Install (`Help → Check for Updates...`):** Silent offline-safe startup check (with Beta/Pre-release channel enabled while in beta), live download progress, mandatory **SHA-256 verification**, Zip-Slip protection, save-before-restart prompt, and safe in-place updates that preserve local `.dicechaos` campaigns and maps.
- **Dark Save-on-Exit Dialog & Clean Branding:** Standardized window titles, menus, and dialogs to **Dice Chaos Display** with a dark **`💾 Save & Exit` / `Exit Without Saving` / `Cancel`** prompt and a responsive top-left brand badge that prompts to open **[dicechaos.com](https://dicechaos.com)**.

---

### Feedback, Companion Tools & Handmade Dice
- **Report bugs / request features:** [GitHub Issues](https://github.com/dicechaos/DiceChaosDisplay/issues)
- **Companion Battlemap & World Atlas Cartography:** [Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)
- **Companion Campaign Mind-Map & Conspiracy Board:** [Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)
- **Companion 3D Polyhedral Dice Master CAD:** [Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)
- **Handmade Dice & Tabletop Gear:** [dicechaos.com](https://dicechaos.com)
