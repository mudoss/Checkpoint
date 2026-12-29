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

## Screenshots

![Library](screenshots/screenshot_1.png)

![Game page](screenshots/screenshot_2.png)

![Notification](screenshots/screenshot_3.png)

## How to Use

1. Download `Checkpoint-Setup.exe` from the [Releases](https://github.com/mudoss/Checkpoint/releases) page and run the installer.
2. Launch Checkpoint.
3. Open **Library** and click **Find games** to scan this PC for installed games.
4. Select a game to see its achievements, progress and playtime.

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

## License

Checkpoint is licensed under the **PolyForm Noncommercial License 1.0.0** — see [LICENSE](LICENSE) or <https://polyformproject.org/licenses/noncommercial/1.0.0>.

- **Allowed:** personal and other non-commercial use (study, hobby projects, private entertainment, research, non-commercial organizations).
- **Not allowed:** commercial use, commercial distribution, or selling the software.

Copyright (c) 2026 mudoss. For commercial licensing, contact the author.
