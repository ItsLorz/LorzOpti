<div align="center">

<img src="docs/banniere.png" alt="OptiLorz" width="100%">

# OptiLorz

**The Windows optimiser made for gaming: explained, backed up, reversible.**

[**Download**](https://github.com/ItsLorz/LorzOpti/releases/latest) · [Français](README.md) · [Security](SECURITY.md) · [Discord](https://discord.gg/p2cSqDW8uQ)

</div>

---

OptiLorz checks your PC, suggests settings that suit your hardware and explains what each one really changes. One file, `OptiLorz.exe`: no installation, no account, no ads.

**No FPS gain is promised.** The result depends on your PC and your games. The score rates your Windows setup, not in-game performance.

![Home](docs/captures/accueil-en.png)

## Features

| Tab | What it does |
|---|---|
| **Home** | The state of your PC, the **Optimise my PC** button, file cleanup and live temperatures |
| **Game Mode** | One switch sets up Windows for gaming, then looks after each game. Click a game for tips on its own settings, and to set up the NVIDIA driver for it (AMD: trial, for all games) |
| **My Apps** | Search, update with Microsoft's `winget` tool, open the folder, uninstall |
| **Safety & Settings** | **Put everything back**, updates, theme, language, startup, desktop icon |

An **advanced mode** gathers the full diagnostics, every setting one by one, startup programs, scheduled tasks and the history.

## How to use it

1. Download `OptiLorz.exe` from the [latest release](https://github.com/ItsLorz/LorzOpti/releases/latest).
2. Open it. It checks your PC without changing anything.
3. Click **Optimise my PC**, or **See the technical details** first to choose.

Works on Windows 10 (1809 or later) and Windows 11, 64-bit. OptiLorz follows the language of Windows; you can change it in **Safety & Settings**.

## Safety

- **Reversible.** Original values are saved before each setting. A Windows restore point is offered, and required for advanced settings.
- **Limited rights.** Administrator approval is only requested for actions that need it.
- **No telemetry.** OptiLorz only connects when you ask: to GitHub for its own updates, to Microsoft and publishers for those of your apps.
- **It never** turns off Defender, the firewall, Windows Update or memory integrity, never touches the BIOS, voltages or clock speeds, and never injects anything into a game.

The file is not signed yet, so Windows SmartScreen may show a warning. Before opening it, compare its SHA-256 fingerprint with the one published in the release. See the [Code signing policy](docs/SIGNATURE.md).

## Removing it

Choose **Put everything back** in Safety & Settings and turn off Game Mode, **Start OptiLorz with Windows** and **Desktop icon**. Then delete `OptiLorz.exe` and the `%LOCALAPPDATA%\OptiLorz` folder.

## Licence

[MIT](LICENSE). OptiLorz is not affiliated with Microsoft, Intel, AMD or NVIDIA.
