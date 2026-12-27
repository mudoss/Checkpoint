# Checkpoint

![Library View](screenshots/screenshot_2.png)

Checkpoint is a modern Windows desktop application designed to track, manage, and monitor game achievements and libraries with style.

## What It Is Used For
Checkpoint serves as a centralized hub for PC gamers to track their game completion progress, view detailed achievement statistics, and receive immersive, Steam-style notification popups when milestones are unlocked. Whether you want to 100% your favorite single-player games or keep an organized overview of your gaming library, Checkpoint provides a seamless experience.

---

## Program Features

- **🏆 Achievement Tracking & Overlays**: Real-time tracking with customizable Steam-style toast notifications and audio alerts (Bronze, Silver, Gold).
- **🎮 Library Management**: Automatic game scanner to effortlessly populate and organize your game library.
- **🖼️ Custom Cover Art**: Personalize your game tiles and covers using the built-in cover picker.
- **📊 Detailed Statistics**: Track overall completion percentages, perfect games count, playtime counters, and recent achievement unlocks.
- **⚙️ Fully Customizable**: Adjust notification position, style, size, duration, and sound settings to your preference.

---

## Screenshots

### Game Library Overview
![Library Grid](screenshots/screenshot_2.png)

### Achievement Progress & Details
![Achievement View](screenshots/screenshot_1.png)

### Achievement Notification Popups
![Toasts](screenshots/screenshot_3.png)

---

## How to Use

1. Go to the [Releases](https://github.com/mudoss/Checkpoint/releases) page and download `Checkpoint-Setup.exe`.
2. Run the installer to set up Checkpoint on your Windows PC.
3. Launch Checkpoint from your desktop or start menu.
4. Navigate to **Library** > Click **Automatic Scan** (`Otomatik bul`) to detect and import your games.
5. Select any game to view its achievements, track progress, and configure settings.

---

## Building from Source

If you want to build from source:
1. Ensure .NET SDK / WPF environment is available.
2. Run `build.bat` in the root directory.
3. Compiled outputs will be placed in the `dist` folder (`Checkpoint-Portable.exe` / `Checkpoint-Setup.exe`).

## License
MIT License
