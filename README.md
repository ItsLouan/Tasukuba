<p align="center">
  <img src="./assets/app.svg" alt="Tasukuba" width="96" height="96" />
</p>

<h1 align="center">Tasukuba</h1>

<p align="center">
  <strong>Minimal native Windows 11 taskbar monitor, weather, Recycle Bin &amp; launcher</strong><br />
  CPU / GPU / RAM · Optional Server Ping (TUN-aware) · Live Weather (Auto-Locate) · Recycle Bin · Drag-and-Drop Launcher · Full Native Settings UI
</p>

<p align="center">
  <strong>English</strong> ·
  <a href="./README.ru.md"><strong>Русский</strong></a> ·
  <a href="./README.zh-CN.md"><strong>中文</strong></a>
</p>

<p align="center">
  <a href="#key-capabilities"><strong>Capabilities</strong></a> ·
  <a href="#quick-start"><strong>Quick Start</strong></a> ·
  <a href="#customization"><strong>Customization</strong></a> ·
  <a href="./CHANGELOG.md"><strong>Changelog</strong></a> ·
  <a href="./LICENSE"><strong>License</strong></a>
</p>

<p align="center">
  <img alt="Language" src="https://img.shields.io/badge/C%23-.NET%2010%20WPF-512BD4?style=flat-square" />
  <img alt="Platform" src="https://img.shields.io/badge/Windows-11%20x64-0078D6?style=flat-square" />
  <img alt="Docs" src="https://img.shields.io/badge/docs-EN%20%7C%20RU%20%7C%20CN-8b7ae8?style=flat-square" />
  <img alt="License" src="https://img.shields.io/badge/license-MIT-5a5d59?style=flat-square" />
</p>

---

**Tasukuba** (*タスクバー*) is a clean, unobtrusive Windows 11 taskbar widget that anchors directly to the left side of the taskbar (`Shell_TrayWnd`), blends seamlessly with your system theme and transparency, and replaces desktop clutter with a unified Acrylic flyout — with **100% native GUI settings** and zero manual config editing required.

---

## Key Capabilities

- **Hardware Telemetry**
  - **CPU**: Real-time utilization (`GetSystemTimes`) and optional package temperature (`LibreHardwareMonitorLib`, elevated).
  - **GPU**: Direct in-process NVIDIA utilization & temperature via `nvml.dll` (zero `nvidia-smi` spawns).
  - **RAM**: Live usage percentage and used/total GB (`GlobalMemoryStatusEx`).
  - **Calm Thermal Tints**: Subtle warm amber (`≥ 70°C`) and soft coral (`≥ 82°C`) indicators without flashy animations.
- **Optional Server Ping Monitor**
  - Add any number of servers natively in Settings (`auto`, `directIcmp`, `http`, `tcp`, `icmp`, `sshBanner`).
  - **VPN/TUN-aware**: `directIcmp` binds `IcmpSendEcho2Ex` directly to your physical NIC so local VPN/TUN drivers don't fake `<1ms` replies.
- **Weather & Auto-Location**
  - Current temperature, condition, feels-like, wind speed, and 3-day forecast via Open-Meteo (zero API keys).
  - Automatic city detection via IP geolocation (`AutoLocate` + one-click **Detect** button) or manual city entry.
- **Built-in Recycle Bin**
  - Item count badge when non-empty, left-click to open Explorer, right-click to empty with Windows' native confirmation dialog.
- **Unified Quick Launcher**
  - **Drag-and-drop** any `.exe`, `.lnk`, `.url`, or folder directly onto the Shortcuts panel, or click **+ Add…** to pin apps in one click.
  - Optional quick-access cards for cloud drives and a projects folder (with automatic `desktop.ini` / `.ico` project logo extraction).
  - System & network card: local IP, public IP (click-to-copy), fixed drives, uptime, OS build, plus Start-Menu-style footer (Refresh, Task Manager, Admin Terminal, Windows Settings, Tasukuba Settings, Power menu).

---

## Customization

Everything is configurable directly inside the native **Settings** tabs — no JSON editing required:

- **General**: Autostart with Windows, fullscreen auto-hide, weather auto-locate / city, menu width (`Compact` / `Normal` / `Large`), list style (`2 columns` / `3 columns` / `List`), left offset (`px`), refresh intervals.
- **Blocks**: Toggle visibility and reorder (`↑` / `↓`) every taskbar block (`Servers`, `CPU`, `GPU`, `RAM`, `Recycle Bin`, `Weather`).
- **Servers**: Add, remove, or toggle taskbar visibility per server with mode/port/URL selection.
- **Folders**: Browse and configure optional drive/project/shortcut folders.

---

## Quick Start

### 1. Install from Release (Recommended)

Download **`Tasukuba-v1.0.0-Setup.exe`** from [Releases](../../releases) and run it (installs cleanly into `%LocalAppData%\Programs\Tasukuba` with Start Menu shortcut, Installed Apps uninstaller, and optional autostart).

Or download the portable `Tasukuba-v1.0.0-win64.zip`, unzip, and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

### 2. Build from Source

Requires **.NET 10 SDK** on Windows 10/11 x64:

```powershell
dotnet build -c Release
```

Or install directly from source:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

To uninstall cleanly:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\uninstall.ps1
```

---

## Contributing & Security

- Contributions are welcome — see [CONTRIBUTING.md](./CONTRIBUTING.md).
- For security issues, see [SECURITY.md](./SECURITY.md).

## License

Licensed under the [MIT License](./LICENSE).
