## Dice Chaos Display — `v1.1.0-beta.2` (Beta Pre-Release)

Welcome to **`v1.1.0-beta.2`** of **Dice Chaos Display** by **[Dice Chaos](https://dicechaos.com)**!

This hardening and polish update resolves **100% of our full-codebase architecture audit watchlist** (Critical, High, Medium, and Low items), adds crash-safe atomic campaign saves, upgrades LibVLC animated video playback to a tear-free triple-buffered pipeline, tightens self-updater cryptographic integrity, adds built-in **Older Laptop & Surface Performance Tips** in `F1` Help, and brings the full showcase gallery and `v1.1.0` documentation online.

> **Part of the Dice Chaos Tabletop Suite:** Built side-by-side with **[Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)**, **[Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)**, and **[Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)** — or equip your table with handmade dice at **[dicechaos.com](https://dicechaos.com)**.

---

### Downloads
- **Windows (x64):**
  - **[DiceChaosDisplay-v1.1.0-beta.2-win-x64.zip](https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.2/DiceChaosDisplay-v1.1.0-beta.2-win-x64.zip)** *(Self-contained portable `.zip` — extract anywhere and run `DiceChaosDisplay.exe`; no `.NET` runtime or codec installs required)*
  - **`SHA256SUMS.txt`** is attached to this release for mandatory cryptographic verification by the built-in updater (and manual checksum verification).
  - *Upgrading from `v1.1.0-beta.1`?* Just click **`Help → Check for Updates...`** (or the status-bar beta badge) to update in place while preserving your `.dicechaos` campaigns and maps.

> **Windows SmartScreen Note:** Because builds are not yet signed with a commercial code-signing certificate, Windows may display *"Windows protected your PC"* on first launch. Click **More info** -> **Run anyway**.

---

### What's New in `v1.1.0-beta.2`

#### Spoiler Safety, Stability & Thread-Safety Hardening
- **Zero-Spoiler World Atlas Sub-Map Pins:** Enforced active-floor (`levelId`) and `dmOnly` filtering across both DM and Player TV renders so cross-realm or DM-only sub-map pins never appear on the Player TV.
- **Panic Blackout Over Handouts (`B`):** Pressing **`B` (Blackout)** now covers active projected art handouts as well as the battlemap, acting as an instant full-table curtain.
- **Tear-Free Animated Video Maps (`LibVLC`):** Replaced the single staging buffer with a lock-free, POH-pinned 3-slot `VlcFrameMailbox` and non-blocking background disposal to prevent tearing or shutdown hangs on `.webm` / `.mkv` battlemaps.
- **Leak-Free Player TV & Scene Removal:** Deterministic `PlayerWindow` / `MapViewportControl` event teardown eliminates memory retention across repeated `F12` toggles; removing the currently live scene detaches safely before disposal and auto-engages Player TV Blackout.
- **Ruler & Drag Capture Reliability:** Fixed mouse-capture leaks on the distance ruler and hardened `LostMouseCapture` recovery across all canvas drag tools.

#### Lighting, Fog & Performance Engine Refinements
- **Flicker LoS Isolation & Deterministic GPU/Skia Cleanup:** Torch/candle flicker ticks no longer re-rasterize `DynamicLosFogBitmap` or re-raycast player vision tokens; `SKMaskFilter` instances are deterministically disposed every stroke.
- **Symmetric Lightmap Scaling & Scene-Scoped Wall Cache:** Lightmaps now resize symmetrically on portrait maps and when switching `⚡ Eco ↔ Balanced`, and `.dcvtt` wall vector caches are scoped by scene ID to eliminate cross-scene collisions.
- **Synced Fog Undo & Room Reveal Parity:** Unified Undo history stays 1:1 synchronized with the 25-step fog cap, `ToggleRoomReveal` overrides `Dynamic LoS` with clean Undo restoration, and scene-card **Reset Fog** now routes cleanly through Undo/Redo.

#### Updater Security, Crash-Safe Storage & Tabletop UX Polish
- **Fail-Closed Self-Updater Security:** Mandatory SHA-256 verification rejects releases without a valid hash, validates checksum redirect targets against GitHub's trusted host allowlist, handles UTF-8 BOMs in `SHA256SUMS.txt`, relaunches unelevated after UAC installs so Explorer drag-and-drop continues working, and recursively cleans empty staging folders.
- **Crash-Safe Atomic Saves & Persisted Portal Overrides:** `.dicechaos` campaigns and `settings.json` now write to sibling temp files and commit atomically (`File.Move`) so mid-write crashes never corrupt files; per-portal `BlocksLightWhenClosed` right-click overrides now persist across saves, and derived DM pin helpers are excluded from saved JSON.
- **Everyday DM Polish:** Added **`Ctrl+Shift+Z`** as Redo alongside `Ctrl+Y`, fixed **Calibrate 1-Inch Mini Scale on TV** to jump directly to the **`TV & 1"`** inspector tab, made the entire **5e Cone** outer curved tip accurately clickable/hoverable, unified the `20×` zoom ceiling across calibration and rendering, wired live `[[Wiki-Links]]` updates on newly placed pins, and kept `.dcvtt` `tvCalibration` campaign-scoped without overwriting your saved global TV diagonal.
- **Hardware Performance Tips & Updated Docs:** Added a dedicated **Performance Tips (Older Laptops & Surface Tablets)** card inside **`F1` Help** (`Help → Performance Tips`), added a 9-screenshot showcase gallery to `README.md`, refreshed `FEATURES.md` to `v1.1.0`, and published the full [Architecture Blueprint](https://github.com/dicechaos/DiceChaosDisplay/blob/main/docs/ARCHITECTURE.md).

---

### Automated Verification
- **`57 / 57` xUnit automated tests passing** in both Debug and Release (`48` test methods, `0` skipped, `0` warnings/errors), with full `%LocalAppData%\DiceChaosDisplay\settings.json` test isolation.

---

### Feedback, Companion Tools & Handmade Dice
- **Report bugs / request features:** [GitHub Issues](https://github.com/dicechaos/DiceChaosDisplay/issues)
- **Companion Battlemap & World Atlas Cartography:** [Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)
- **Companion Campaign Mind-Map & Conspiracy Board:** [Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)
- **Companion 3D Polyhedral Dice Master CAD:** [Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)
- **Handmade Dice & Tabletop Gear:** [dicechaos.com](https://dicechaos.com)
