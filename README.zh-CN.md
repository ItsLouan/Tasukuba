<p align="center">
  <img src="./assets/app.svg" alt="Tasukuba" width="96" height="96" />
</p>

<h1 align="center">Tasukuba</h1>

<p align="center">
  <strong>极简原生 Windows 11 任务栏系统监控、天气、回收站与快速启动器</strong><br />
  CPU / GPU / RAM · 可选服务器延迟监控（穿透 TUN）· 自动定位天气 · 回收站 · 拖拽添加快捷方式 · 全图形化原生设置
</p>

<p align="center">
  <a href="./README.md"><strong>English</strong></a> ·
  <a href="./README.ru.md"><strong>Русский</strong></a> ·
  <strong>中文</strong>
</p>

<p align="center">
  <a href="#核心特性"><strong>核心特性</strong></a> ·
  <a href="#快速开始"><strong>快速开始</strong></a> ·
  <a href="#个性化设置"><strong>个性化设置</strong></a> ·
  <a href="./CHANGELOG.md"><strong>更新日志</strong></a> ·
  <a href="./LICENSE"><strong>许可证</strong></a>
</p>

<p align="center">
  <img alt="Language" src="https://img.shields.io/badge/C%23-.NET%2010%20WPF-512BD4?style=flat-square" />
  <img alt="Platform" src="https://img.shields.io/badge/Windows-11%20x64-0078D6?style=flat-square" />
  <img alt="Docs" src="https://img.shields.io/badge/docs-EN%20%7C%20RU%20%7C%20CN-8b7ae8?style=flat-square" />
  <img alt="License" src="https://img.shields.io/badge/license-MIT-5a5d59?style=flat-square" />
</p>

---

**Tasukuba**（*タスクバー*）是一款干净、低调的 Windows 11 任务栏小组件，自动锚定在任务栏左侧 (`Shell_TrayWnd`)，无缝融入系统深浅色与透明主题，并提供一体化的 Acrylic 弹出面板——**所有功能均可在原生设置界面中完成配置**，无需手动编辑任何配置文件。

---

## 核心特性

- **硬件监控**
  - **CPU**：实时占用率 (`GetSystemTimes`) 与可选温度传感器（`LibreHardwareMonitorLib`，需管理员权限）。
  - **GPU**：通过 `nvml.dll` 进程内直读 NVIDIA 显卡负载与温度（无需频繁启动 `nvidia-smi`）。
  - **RAM**：内存占用百分比与已用/总容量 GB (`GlobalMemoryStatusEx`)。
  - **柔和温控配色**：温度偏高时平滑过渡为暖沙色 (`≥ 70°C`) 与柔珊瑚色 (`≥ 82°C`)，不闪烁不刺眼。
- **可选服务器监控**
  - 可在设置中自由增删服务器，支持 `auto`、`directIcmp`、`http`、`tcp`、`icmp`、`sshBanner` 模式。
  - **VPN/TUN 穿透**：`directIcmp` 通过 `IcmpSendEcho2Ex` 直接绑定物理网卡发送 ICMP，避免本地 TUN 拦截返回虚假 `0ms`。
- **天气与自动定位**
  - 基于 Open-Meteo（免 API Key）展示实时气温、体感温度、风速及未来 3 天预报。
  - 支持基于 IP 自动定位城市或手动输入任意地区。
- **内置回收站**
  - 有文件时显示数量角标，左键打开资源管理器，右键调用系统原生确认框清空回收站。
- **快速启动与系统面板**
  - **拖拽添加**：直接将 `.exe`、`.lnk`、`.url` 或文件夹拖入快捷方式区域，或点击 **+ 添加…** 一键创建快捷方式。
  - 可选云盘快捷入口与项目目录列表（自动读取 `desktop.ini` / `.ico` 项目图标）。
  - 集成系统与网络信息卡（本地 IP、公网 IP 点击复制、磁盘余量、运行时间）及类似开始菜单的底部快捷栏（刷新、任务管理器、管理员终端、Windows 设置、Tasukuba 设置、电源菜单）。

---

## 个性化设置

全部选项均可在内置 **设置** 面板中可视化调整：

- **常规**：开机自启、全屏自动隐藏、天气自动定位、菜单宽度（紧凑 / 标准 / 宽屏）、列表排版（2 列 / 3 列 / 单列列表）、左侧边距、刷新间隔。
- **模块**：自由开关并调整任务栏各模块显示顺序（服务器、CPU、GPU、RAM、回收站、天气）。
- **服务器**：增删监控节点，自定义检测模式、端口、URL 与任务栏显示开关。
- **目录**：通过文件夹选择器配置网盘、项目目录与快捷方式目录。

---

## 快速开始

### 1. 从 Release 安装（推荐）

前往 [Releases](../../releases) 下载 **`Tasukuba-v1.0.0-Setup.exe`** 并运行，安装程序会自动安装至 `%LocalAppData%\Programs\Tasukuba`，创建开始菜单快捷方式、系统卸载项及可选开机自启。

也可下载便携压缩包 `Tasukuba-v1.0.0-win64.zip`，解压后运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

### 2. 从源码构建

需要 Windows 10/11 x64 与 **.NET 10 SDK**：

```powershell
dotnet build -c Release
```

或直接从源码安装：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

从系统中完全卸载：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\uninstall.ps1
```

---

## 贡献与安全

- 欢迎提交 Issue 与 PR — 请参阅 [CONTRIBUTING.md](./CONTRIBUTING.md)。
- 安全问题反馈请参阅 [SECURITY.md](./SECURITY.md)。

## 许可证

基于 [MIT 许可证](./LICENSE) 开源。
