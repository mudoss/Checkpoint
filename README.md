# Checkpoint

A modern Windows desktop application for tracking and managing game achievements and libraries.

## What It Is Used For

Checkpoint is a centralized hub for PC gamers: it watches the achievement data your games write on this PC, shows detailed progress and statistics, and pops up Steam-style notifications the moment an achievement unlocks while you play.

## Program Features

- **🏆 Achievement tracking** – reads achievements from your installed games and shows completion progress, unlocked/locked state and per-game statistics.
- **🔔 Unlock notifications** – Steam-style toast with rarity color (bronze, silver, gold, platinum), unlock sound with selectable WAV file and volume.
- **🖥️ In-game panel (overlay)** – open the achievement list over a running game with `Shift+Tab`, `Ctrl+Shift+K`, `Ctrl+Shift+O` or `F8`; navigate with keyboard, mouse or controller. Position, size and monitor can be chosen.
- **🎮 Library sources** – finds games from emulator save folders (Goldberg/GSE, CODEX, RUNE, OnlineFix, SmartSteamEmu, EMPRESS, UplayEmu, Nemirtingas, UniverseLAN); any other game can be added manually by picking its `.exe`.
- **⏱️ Playtime tracking** – counts how long you play each game.
- **🖼️ Cover picker** – vertical and wide covers from the Steam store, GOG and SteamGridDB (optional free API key).
- **📥 System tray** – keeps tracking in the background after you close the window.
- **💾 Backups** – manual and automatic ZIP backups of settings, game list, achievement history and custom covers.
- **🌐 Language** – Turkish or English interface, achievement language separately selectable.
- **🔑 Optional Steam Web API key** – only used to fetch achievement names, descriptions and icons for Steam AppIDs; unlock state is always read from local data.
- **🔔 Toast style** – position (any screen corner or top / bottom centre), size (small / medium / large), display time and sound: built-in sound packs, a custom WAV file or a separate progress-notification sound.
- **📈 Progress & playtime notifications** – a note when a game starts, how long you played, and progress updates; clicking a notification opens the overlay at that achievement.
- **🧩 Collections & sorting** – organise games into collections, search, sort by name or progress, and switch between wide and tall covers.
- **🎨 Appearance** – Windows 10 / 11 window style, theme colour, and overlay view (full, compact, unlocked only), size, opacity, corner and monitor.
- **🕹️ Controller support** – use the app and the overlay with a gamepad; a controller combo can open the overlay.
- **🌍 Start with Windows** – optionally start Checkpoint with your PC, minimised in the tray.

## Screenshots

![Library](screenshots/screenshot_1.png)

![Game page](screenshots/screenshot_2.png)

![Notification](screenshots/screenshot_3.png)

## How to Use

1. Download `Checkpoint-Setup.exe` from the [Releases](https://github.com/mudoss/Checkpoint/releases) page and run the installer.
2. Launch Checkpoint.
3. Open **Library** and click **Find games** to scan this PC for installed games.
4. Select a game to see its achievements, progress and playtime.

## Changelog

See [CHANGELOG.md](CHANGELOG.md) for what changed in each release.

## Building from Source

Requires Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```
build.bat
```

Outputs are written to the `dist` folder (`Checkpoint-Portable.exe` and `Checkpoint-Setup.exe`).

## 🙏 Acknowledgments & Inspiration

Shout out to [PSerban93](https://github.com/PSerban93), [xan105](https://github.com/xan105) and [Shirowwww](https://github.com/Shirowwww) for inspiration and reference in building this project!

## 🌟 Support

If you find Checkpoint useful, consider giving the repository a **star ⭐** — it helps others find the project.

[![GitHub stars](https://img.shields.io/github/stars/mudoss/Checkpoint?style=social)](https://github.com/mudoss/Checkpoint/stargazers)

## Requirements

64-bit Windows 10 or 11. Everything .NET needs is included in the installer, so nothing else has to be installed.

## Data & Backups

- **Installed version**: all data (settings, game list, achievement history, custom covers) is kept in `%APPDATA%\Checkpoint`. A portable build keeps it in a `CheckpointData` folder next to the exe.
- **Manual backup**: Settings > Backup writes a ZIP file, Restore loads one back.
- **Automatic backup**: pick a folder and an interval; Checkpoint writes one ZIP there and overwrites it each time.

---

## License

Checkpoint is licensed under the **PolyForm Noncommercial License 1.0.0** — see [LICENSE](LICENSE) or <https://polyformproject.org/licenses/noncommercial/1.0.0>.

- **Allowed:** personal and other non-commercial use (study, hobby projects, private entertainment, research, non-commercial organizations).
- **Not allowed:** commercial use, commercial distribution, or selling the software.

Copyright (c) 2026 mudoss. For commercial licensing, contact the author.
