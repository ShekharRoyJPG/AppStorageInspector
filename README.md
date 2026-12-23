<div align="center">

<img src="docs/logo.png" width="88" alt="App Storage Inspector logo">

# App Storage Inspector & Cleaner

**See exactly where Windows apps keep their files, clean caches safely, hunt down large files, and back up registry leftovers. One tiny native WPF app, written in C#.**

![Version](https://img.shields.io/badge/version-1.0.0-blue)
![Windows 11 and 10](https://img.shields.io/badge/Windows-11%20%7C%2010-0078D4)
![x64](https://img.shields.io/badge/PC-x64-0078D4)
![.NET Framework 4.5](https://img.shields.io/badge/.NET%20Framework-4.5-512BD4)

### [⬇ Download AppStorageInspector_Setup.exe](https://github.com/ShekharRoyJPG/AppStorageInspector/releases/latest/download/AppStorageInspector_Setup.exe)

> ### Version 1.0 — Fast, transparent, and safe by default
> Built to answer a simple question: *"Where did all my drive space go?"*
> Maps installed programs, `AppData` (`Local`, `Roaming`, `LocalLow`), `ProgramData`, UWP/Store packages, and dot-folders into a single view — in an executable of about **160 KB** (installer **~220 KB**).
>
> **100% offline & zero tracking.** No background services, no ads, no telemetry, and no network calls. Every file deletion defaults to the Recycle Bin, and every registry cleanup automatically exports a `.reg` backup first.

![Apps & File Locations view](docs/screenshots/apps-locations.png)

</div>

App Storage Inspector & Cleaner scans your drives and Windows Registry to group every application's scattered folders under one entry, highlight safe-to-clean caches, locate oversized files, and clean broken registry leftovers with automatic `.reg` backups.

- **Tiny & Native.** Built with WPF on `.NET Framework 4.5` (`x64`) with zero external NuGet dependencies — the standalone app is ~160 KB.
- **Safe by Default.** Critical Windows, driver, and user folders are hard-blocked from deletion; `AppData\Roaming`, UWP `Packages`, and active browser profiles trigger extra warnings; deletions go to the Recycle Bin unless you opt in to permanent delete.
- **100% Offline.** Runs entirely locally on your PC. Nothing is ever sent online.

## Contents

[Install](#install) · [Features](#features) · [Safety & Backups](#safety--backups) · [Uninstall](#uninstall) · [Build it yourself](#build-it-yourself) · [Project Structure](#project-structure)

## Install

Choose either the guided installer or the standalone portable executable:

| Option | What it does |
|---|---|
| [AppStorageInspector_Setup.exe](https://github.com/ShekharRoyJPG/AppStorageInspector/releases/latest/download/AppStorageInspector_Setup.exe) | Self-extracting WPF installer. Supports **Install for All Users** (`Program Files`) or **Install for Me Only** (`%LOCALAPPDATA%\Programs`), optional Desktop/Start Menu shortcuts, and Windows Apps registration. |
| [AppStorageInspector.exe](https://github.com/ShekharRoyJPG/AppStorageInspector/releases/latest/download/AppStorageInspector.exe) | Standalone portable executable. Run it directly from any folder with no installation needed. |

<details>
<summary><b>Why does Windows ask for Administrator permission?</b></summary>

The app requests Administrator privileges (`requireAdministrator`) so it can accurately measure protected folders (such as `Program Files`, `ProgramData`, `C:\Windows\Temp`, and `Windows\SoftwareDistribution\Download`) and clean `HKLM` / `HKCU` registry entries when requested.

</details>

## Features

### Apps & File Locations

Maps installed desktop apps, Microsoft Store / UWP packages, shared runtimes, and leftover data folders across `Program Files`, `Program Files (x86)`, `AppData\Local`, `AppData\Roaming`, `AppData\LocalLow`, `ProgramData`, and user profile dot-folders (`.vscode`, `.nuget`, `.gradle`, `.ollama`, etc.).

- Search by app name, publisher, or folder path, or filter by **Installed**, **Shared Runtime**, **Leftover / Data Only**, **Store / UWP**, or **Has Cache / Updater**.
- Click any location card to inspect its **top 40 subfolders and files** sorted by size.
- Launch the app's official uninstaller directly, open any path in File Explorer, or send individual folders/files to the Recycle Bin.

![Apps & File Locations](docs/screenshots/apps-locations.png)

### Junk & Safe Cleanup

Finds temporary files, crash dumps, Windows Update downloads, `*-updater` caches, browser caches (Chrome, Chrome Dev, Chrome Beta, Edge, Brave — caches only, never bookmarks/history/passwords), GPU shader caches (NVIDIA DXCache/GLCache/OTA artifacts, AMD DxCache), developer package caches (`npm`, `pip`, `uv`, NuGet, Gradle), and the Windows Recycle Bin.

- Items are tagged **Safe** (pre-selected) or **Review** (unchecked by default, such as NuGet/Gradle caches and browser CRX caches).
- Defaults to **Send to Recycle Bin**, with an optional **Permanent delete (skip Recycle Bin)** toggle.
- Locked files currently in use by running apps are skipped safely.

![Junk & Safe Cleanup](docs/screenshots/junk-cleanup.png)

### Drives & Large Files

Displays real-time usage bars for all fixed drives and scans any selected drive for the **top 300 largest files** above your chosen threshold (`50 MB`, `100 MB`, `250 MB`, `500 MB`, `1 GB`, or `2 GB`).

- Skips `WinSxS` and reparse points automatically.
- Open the containing folder in Explorer or send unwanted large files directly to the Recycle Bin.

![Drives & Large Files](docs/screenshots/drives-large-files.png)

### Registry Leftovers & Backup

Scans the Windows Registry for three categories of leftovers:

- **Broken Uninstall** (`Safe`): Uninstall entries whose `InstallLocation`, uninstaller executable, and icon target no longer exist on disk.
- **Broken Startup** (`Safe`): `Run` / `RunOnce` startup entries pointing to missing executables.
- **Orphaned HKCU Key** (`Review`, unchecked by default): `HKCU\Software` subkeys with no matching app folder or Uninstall entry.

Every cleanup exports a timestamped `.reg` backup file via `reg.exe` **before** removing anything. If the backup fails, deletion is aborted automatically.

![Registry Leftovers & Backup](docs/screenshots/registry-leftovers.png)

## Safety & Backups

| Protection | How it works |
|---|---|
| **Protected System & User Roots** | `Windows`, `System32`, `WinSxS`, `Program Files`, `WindowsApps`, `Desktop`, `Documents`, `Downloads`, `OneDrive`, and drive roots are hard-blocked from deletion. |
| **Shared Runtime Tagging** | Runtimes and drivers (`.NET`, `Visual C++`, `Python`, `Node.js`, `NVIDIA`, `Intel`, `AMD`, `WebView2`, etc.) are labeled **Shared Runtime** and show extra caution prompts. |
| **Important Data Warnings** | Deleting from `AppData\Roaming`, `AppData\LocalLow`, `AppData\Local\Packages`, hardware driver folders, or active browser profile/extension folders triggers a warning with **No** as the default button. |
| **Automatic `.reg` Backups** | Saved to the `backups\` folder next to the executable (or `%LOCALAPPDATA%\AppStorageInspector\backups`). Double-click any `.reg` file to restore. |

## Uninstall

If you installed via `AppStorageInspector_Setup.exe`, you can uninstall anytime from **Windows Settings → Apps → Installed apps → App Storage Inspector & Cleaner** (or by running `Uninstall.exe` in the install folder). This removes the executable, Desktop/Start Menu shortcuts, and Uninstall registry entry.

## Build it yourself

Requires Windows with the built-in **.NET Framework 4.0/4.5 MSBuild** (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe`) — no Visual Studio installation required.

```powershell
git clone https://github.com/ShekharRoyJPG/AppStorageInspector
cd AppStorageInspector
.\build.bat
```

This builds both outputs in the repository root:

- `AppStorageInspector.exe` — main application (`Release | x64`)
- `AppStorageInspector_Setup.exe` — self-extracting installer with `AppStorageInspector.exe` embedded

## Project Structure

```text
AppStorageInspector/
├── AppStorageInspector.csproj      # Main WPF app project (.NET 4.5, x64)
├── build.bat                       # One-click MSBuild script for app + installer
├── src/
│   ├── App.xaml / App.xaml.cs      # Application entry & global exception handler
│   ├── MainWindow.xaml(.cs)        # Dark-mode WPF UI, KPI cards, and tab workflows
│   ├── Models.cs                   # Data models & byte formatting helpers
│   ├── ScannerService.cs           # App, junk cache, drive, and large-file scanner
│   ├── CleanerService.cs           # Safe Recycle Bin/permanent deletion & path guards
│   ├── RegistryService.cs          # Registry leftover scanner & .reg backup/cleanup
│   └── app.manifest                # UAC requireAdministrator manifest
├── installer/
│   ├── Installer.csproj            # Self-extracting setup project
│   └── InstallerWindow.xaml(.cs)   # Install / uninstall wizard & shortcut creator
└── docs/
    ├── logo.png                    # Application icon
    └── screenshots/                # README screenshots
```

## Author

Created by **Shekhar**.
