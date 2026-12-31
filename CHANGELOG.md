# Changelog

All notable changes to Checkpoint are listed here. Releases: https://github.com/mudoss/Checkpoint/releases

## [1.3.4] - 2026-12-31

### Added
- In-game overlay: **achievement order** setting (Settings > In-game overlay) — newest first, oldest first, rarest first or by name; unlocked achievements are always listed first.
- The overlay now follows the app's interface scale setting, so its content is the same size as the rest of the app.

### Changed
- Overlay header: the game name is on the left, the unlocked/total counter is aligned to the right of the same row.
- Rarity colours: gold now starts below 25% (was 20%); silver below 50%, bronze above.
- Settings > Interface scale description now mentions that the overlay is scaled too.

## [1.3.3] - 2026-12-31

### Added
- Per-monitor DPI awareness (PerMonitorV2 manifest): the window and its controls are sharp on every monitor, also when displays use different scaling levels.

### Fixed
- Cover tiles no longer look blurry after the window is moved to a monitor with a different DPI scale — the tile cache is rebuilt at the new scale (`OnDpiChanged`).

### Changed
- The application manifest is part of the project (`app.manifest`) instead of being generated; harmless WinForms DPI warnings are silenced.

## [1.3.2] - 2026-12-29

- Settings page: grouped sections with headings (Language, App behavior, Adding and scanning games, Shortcut and controller, Sound, Notifications, Notification appearance, Preview, Theme and window, In-game overlay, Backup and data, API keys, Maintenance)
- New option: progress notification sound
- Settings scrolling without animation
- Unlock sound volume 0–100; built-in sounds pre-leveled, custom WAV normalized
- Overlay wording cleanup

## [1.3.1] - 2026-12-29

- Smoothing for large libraries (VirtualizingWrapPanel)
- Library layout and scroll fixes
- Installer closes a running Checkpoint before install/uninstall
- Library sources: emulator save folders only (official Ubisoft/GOG/EA support removed)

## [1.3.0] - 2026-12-27

- Library and game page improvements, cover picker updates

## [1.2.0] - 2026-12-27

- Bug fixes and improvements

## [1.1.0] - 2026-12-27

- Game page fixes and general improvements

## [1.0.0] - 2026-12-26

- Initial release: achievement tracking, Steam-style unlock notifications, in-game overlay, playtime, library scanning
