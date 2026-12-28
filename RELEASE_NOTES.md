## Dice Chaos Display — `v1.1.0-beta.3` (Beta Pre-Release)

Welcome to **`v1.1.0-beta.3`** of **Dice Chaos Display** by **[Dice Chaos](https://dicechaos.com)**!

This release adds a full **Windows Setup Installer (`DiceChaosDisplay-v1.1.0-beta.3-setup.exe`)** alongside the self-contained portable `.zip` — complete with Start Menu & Desktop shortcuts, clean *Add/Remove Programs* uninstallation, `.dicechaos` & `.dcvtt` file associations, and direct double-click launch support from Windows Explorer.

> **Part of the Dice Chaos Tabletop Suite:** Built side-by-side with **[Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)**, **[Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)**, and **[Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)** — or equip your table with handmade dice at **[dicechaos.com](https://dicechaos.com)**.

---

### Downloads
- **Windows (x64) — Full Installer (Recommended):**
  - **[DiceChaosDisplay-v1.1.0-beta.3-setup.exe](https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.3/DiceChaosDisplay-v1.1.0-beta.3-setup.exe)** *(Standard Windows installer with Start Menu & optional Desktop shortcuts, clean Add/Remove Programs uninstaller, and `.dicechaos` / `.dcvtt` file associations. Installs per-user by default so future in-app updates need zero UAC prompts, with an optional "Install for all users" mode.)*
- **Windows (x64) — Portable Archive:**
  - **[DiceChaosDisplay-v1.1.0-beta.3-win-x64.zip](https://github.com/dicechaos/DiceChaosDisplay/releases/download/v1.1.0-beta.3/DiceChaosDisplay-v1.1.0-beta.3-win-x64.zip)** *(Self-contained portable `.zip` — extract anywhere and run `DiceChaosDisplay.exe`; no `.NET` runtime or codec installs required. Also used automatically by the built-in self-updater.)*
- **Integrity Checksums:**
  - **`SHA256SUMS.txt`** lists SHA-256 checksums for both `DiceChaosDisplay-v1.1.0-beta.3-setup.exe` and `DiceChaosDisplay-v1.1.0-beta.3-win-x64.zip`.
- *Upgrading from `v1.1.0-beta.1` or `v1.1.0-beta.2`?* Click **`Help → Check for Updates...`** (or the status-bar beta badge) to update in place while preserving your `.dicechaos` campaigns and maps.

> **Windows SmartScreen Note:** Because builds are not yet signed with a commercial code-signing certificate, Windows may display *"Windows protected your PC"* on first launch. Click **More info** -> **Run anyway**.

---

### What's New in `v1.1.0-beta.3`

- **Full Windows x64 Installer (`setup.exe`):** Built via Inno Setup 6 with modern wizard UI, Start Menu & Desktop shortcuts, clean uninstaller, per-user default installation (`%LocalAppData%\Programs\Dice Chaos Display`) for UAC-free self-updates, and optional all-users (`Program Files`) installation.
- **`.dicechaos` & `.dcvtt` File Associations + Double-Click Launch:** Optionally associate `.dicechaos` campaign files and `.dcvtt` multi-floor battlemap bundles during installation so double-clicking either file in Windows Explorer opens it directly inside Dice Chaos Display (`OpenStartupFilesAsync`).
- **Dual-Asset Self-Updater Verification:** Confirmed the built-in GitHub updater automatically selects the portable `.zip` payload over `setup.exe` and verifies its SHA-256 against the multi-entry `SHA256SUMS.txt`.
- **Includes Everything from `v1.1.0-beta.2`:** 100% architecture audit hardening (Critical/High/Medium/Low), zero-spoiler World Atlas sub-map pins, panic Blackout over handouts (`B`), triple-buffered tear-free LibVLC video playback, atomic crash-safe campaign & settings saves, fail-closed SHA-256 updater hardening, `Ctrl+Shift+Z` Redo, exact 5e Cone tip hit-testing, and `F1` Older Laptop & Surface Performance Tips.

---

### Automated Verification
- **`59 / 59` xUnit automated tests passing** in both Debug and Release (`50` test methods, `0` skipped, `0` warnings/errors), with full `%LocalAppData%\DiceChaosDisplay\settings.json` test isolation.

---

### Feedback, Companion Tools & Handmade Dice
- **Report bugs / request features:** [GitHub Issues](https://github.com/dicechaos/DiceChaosDisplay/issues)
- **Companion Battlemap & World Atlas Cartography:** [Dice Chaos Maps](https://github.com/dicechaos/DiceChaosMaps)
- **Companion Campaign Mind-Map & Conspiracy Board:** [Dice Chaos Connections](https://github.com/dicechaos/DiceChaosConnections)
- **Companion 3D Polyhedral Dice Master CAD:** [Dice Chaos Masters](https://github.com/dicechaos/DiceChaosMasters)
- **Handmade Dice & Tabletop Gear:** [dicechaos.com](https://dicechaos.com)
