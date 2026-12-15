# Changelog

All notable changes to **Tasukuba** are documented in this file.

## [1.0.0] - 2026-12-15

### Added
- Native Windows 11 taskbar widget anchored to `Shell_TrayWnd` with Per-Monitor V2 DPI and auto-theme adaptation.
- Real-time CPU, NVIDIA GPU (`nvml.dll`), and RAM monitoring with subtle thermal tinting.
- Optional server ping monitor with physical-NIC `IcmpSendEcho2Ex` (`directIcmp`) to bypass local VPN/TUN drivers.
- Weather chip and 3-day forecast via Open-Meteo with IP auto-location (`ipwho.is`).
- Integrated Recycle Bin status, open, and Windows-confirmed empty actions.
- Unified Acrylic flyout with drag-and-drop shortcuts, optional cloud/project folders, system & network info card, and Start-Menu-style footer.
- Full native GUI Settings (General, Block order/visibility, Servers, Folders) with zero manual config editing.
