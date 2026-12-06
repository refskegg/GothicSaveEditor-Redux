<div align="center">

# GothicSaveEditor Redux v1.1.0

**A modern, high-performance savegame editor, diff analyzer, and Daedalus script visualizer for Gothic 1, Gothic 2 (Night of the Raven), and large-scale mods such as Odyssee.**

[![English](https://img.shields.io/badge/Language-English-2563EB?style=for-the-badge)](README.md)
[![Deutsch](https://img.shields.io/badge/Sprache-Deutsch-4B5563?style=for-the-badge)](README_DE.md)
[![Polski](https://img.shields.io/badge/Język-Polski-4B5563?style=for-the-badge)](README_PL.md)
[![Русский](https://img.shields.io/badge/Язык-Русский-4B5563?style=for-the-badge)](README_RU.md)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-16A34A?style=for-the-badge)](LICENSE.md)

</div>

---

## Why GothicSaveEditor Redux?

For many years, the classic GothicSaveEditor has been an indispensable tool for inspecting savegames in **Gothic I & II**, fixing stuck quest variables, or adjusting values — yet it frequently hit its limits on modern, massive total-conversion mods like **Odyssee**, crashing or freezing while loading.

**GothicSaveEditor Redux** rebuilds the tool from the ground up: it opens even gigantic mod savegames in milliseconds, renders razor-sharp on modern Windows PCs, and automatically creates a safety backup of your savegame before every change.

---

## Quick Guide: Understanding Quest Variables

`SAVEDAT.SAV` stores all script variables of the game — both for **Vanilla Gothic I & II** and for mods such as **Odyssee**:

| Prefix | Meaning | Typical Values |
|---|---|---|
| `MIS_` | Mission / quest status in the journal | `0` = Not started, `1` = Running, `2` = Completed, `3` = Failed |
| `DIA_` | NPC dialog option | `0` = Still available, `1` = Already spoken / hidden |
| *No prefix* | Counters & flags (e.g., defeated enemies, collected items) | Integers |

> **Tip:** If a quest is stuck, setting `DIA_...` to `1` alone is usually not enough — that only hides the dialog option. Check the corresponding `MIS_...` variable or the matching counter as well. **GothicSaveEditor Redux** automatically creates a backup before every save, so you can experiment safely.

---

## Highlights & Features

- **Save Diff & 1-Click Revert (`v1.1.0`)**
  - Compare two `SAVEDAT.SAV` files in milliseconds, filter engine/mod noise via configurable regexes, group `aivar` arrays, and revert individual or batch changes either in-memory or directly to disk with automatic backup.
- **Daedalus Script & Quest Visualizer (`v1.1.0`)**
  - Integrated `GOTHIC.DAT` / `.MOD` / `.VDF` binary decompiler (no external GothicSourcer required) alongside the fault-tolerant `.d` script parser, interactive pan/zoom graph (`C_INFO`, `MIS_`, `C_NPC`, `C_Item`, `Log_CreateTopic`, `B_LogEntry`), and live savegame status colors (completed, active/available, failed, locked with prerequisite evaluation).
  - **Visualizer Comfort Features (`FP1.2`):** Global instant search (`Ctrl+F`) with ZenGin diacritic tolerance & auto-center/zoom, collapsible Daedalus code preview with inline live savegame values, variable backtracking (*"Who sets / reads this?"* across dialogs, choices & helper functions with 1-click jump from Save Editor, Save Diff & Graph), and compilable `.d` + `Gothic.src` export with selectable encoding.
- **Non-Blocking GitHub Update Checker (`v1.1.0`)**
  - Background release check against GitHub Releases with a subtle status badge on the About button (no startup popups) and manual check / direct release link inside the About window.
- **4 Languages & ZenGin Codepages (`DE / EN / PL / RU`)**
  - Full Polish (`pl-PL`, Windows-1250) localization alongside German, English, and Russian.
- **Structured `BinSafeReader` (.NET 10 / AnyCPU 64-bit)**
  - Thread-safe, type-driven parser for the ZenGin `BIN_SAFE` format (`SAVEDAT.SAV`) built on `ReadOnlySpan<byte>`.
  - Fixes legacy array-index shifting, header misinterpretation, and `OverflowException` crashes on large mod saves (e.g. Odyssee with 40,000–100,000+ variables).
  - Allocation-free natural sorting (`VariablesComparer`) with support for arbitrary-length numeric sequences.
- **Atomic & Integrity-Checked Saving (`SaveDatWriter`)**
  - Patches only modified integer values into a temporary `.tmp` file, flushes to disk (`Flush(true)`), and atomically replaces the target via `File.Replace`.
  - Verifies file size and SHA-256 hash before writing to detect external modifications on disk.
- **Automatic Folder Backups (`BackupService`)**
  - Copies the entire `savegameN` slot folder to `%LOCALAPPDATA%\GothicSaveEditor\Backups\<Mod>\<Slot>_<Timestamp>\` before every save, with automatic rotation.
  - Aborts saving if backup creation fails so your savegame is never left unprotected.
- **Modern & Responsive WPF UI**
  - MaterialDesign 3 styling with **Dark Mode** (default) and **Light Mode** toggle.
  - `PerMonitorV2` HiDPI awareness and `Segoe UI Variable` typography for crisp rendering on high-resolution displays.
  - Asynchronous loading/saving with progress bar & cancellation, 250 ms debounced background search, and `DataGrid` row recycling.
- **Multilingual UI & Encodings**
  - Full interface localization in **English**, **German**, **Polish**, and **Russian**.
  - Selectable savegame & script codepages: **Windows-1252** (Western / DE / EN), **Windows-1250** (Central European / PL), and **Windows-1251** (Cyrillic / RU).

---

## Requirements & Build

- [.NET 10 SDK](https://dotnet.microsoft.com/) or newer (Windows; Desktop Runtime 10+ to run)

```bash
# Build the solution
dotnet build GothicSaveEditor.sln

# Run unit & roundtrip tests
dotnet test GothicSaveEditor.sln

# Launch the application
dotnet run --project src/GSE.Desktop/GSE.Desktop.csproj
```

---

## Project Structure

- `src/GSE.Desktop` — WPF desktop application (`net10.0-windows`, `AssemblyName=GothicSaveEditor`, `CommunityToolkit.Mvvm`, `MaterialDesignThemes` 5.2.1, `NLog` 5.4.0)
- `src/GSE.Core` — Platform-independent core library (`EncodingHelper`, `NaturalStringComparer`, `VdfReader`, `GitHubUpdateService`, `IGseEventBus`, `ISaveVariableStateProvider`)
- `src/GSE.SaveGame` — ZenGin `BIN_SAFE` parser, atomic writer & diff/revert engine (`BinSafeReader`, `SaveDatWriter`, `BackupService`, `SaveDiffEngine`, `SaveRevertService`)
- `src/GSE.Daedalus` — Daedalus `.d` parser, `GOTHIC.DAT`/`.MOD`/`.VDF` decompiler, graph builder, instant search (`DaedalusSearchIndex`), variable backtracking (`DaedalusVariableReferenceIndex`), live code preview (`DaedalusCodePreviewService`), and `.d` + `Gothic.src` exporter (`DaedalusScriptExporter`)
- `tests/GSE.Tests` — xUnit test suite (94 tests: snapshot comparison, SHA-256 roundtrip, fuzzing, backup rotation, encoding, Save Diff/Revert, Daedalus decompiler/search/backtracking/preview/exporter, localization parity, architecture isolation)

---

## License & Credits

- **License:** **GothicSaveEditor Redux** (v1.0.0+) is licensed under the **GNU General Public License v3.0 (GNU GPLv3)** — see [`LICENSE.md`](LICENSE.md).
- **Credits:** Based on the original **GothicSaveEditor** fork by **Flycrafting** (2019, MIT License; originally created by **RightMAN**).

## Development & Transparency

The migration to .NET 10, the UI redesign, as well as large parts of the code modernization and unit tests were implemented with the assistance of AI tools (Claude & Gemini) and subsequently reviewed manually and tested with real savegames (including *Odyssee*).
