[中文文档](./README.md)

# <img src="./resources/screenshots/logo.png" width="28" style="vertical-align: middle; margin-top: -4px;" /> LiteMonitor

[![Build](https://github.com/GWRgerry/LiteMonitor/actions/workflows/build.yml/badge.svg)](https://github.com/GWRgerry/LiteMonitor/actions/workflows/build.yml)

> 🍴 **Fork Notice**
> This repository is a personal-use fork of [Diorser/LiteMonitor](https://github.com/Diorser/LiteMonitor), adding customization features and stability fixes on top of upstream.
> The latest upstream release **may not include** the extra features in this fork; please confirm the source before downloading or building. Upstream is kept for reference only; no PRs are submitted upstream.

> 🤖 **AI-Generated Content Notice**
> This is a personal-use fork. Except for the original content from the upstream author (Diorser), the README, code, tests, and documentation in this fork are entirely AI-generated, provided for personal use and learning reference only; without warranty of any kind and without representing the upstream author or any official position.

A lightweight and customizable open-source Windows hardware monitoring tool — real-time monitoring of CPU, GPU, memory, disk, network, battery, and other system performance.

Supports horizontal/vertical/taskbar/web display, system-following themes, multiple languages, transparency, three-level color alerts, and a clean, highly configurable interface.

## 📦 Download & Installation

> 🟢 Self-use builds for this fork are published on [GitHub Releases](https://github.com/GWRgerry/LiteMonitor/releases) (personal fork builds, not official upstream releases); you can also build from source. [GitHub Actions](https://github.com/GWRgerry/LiteMonitor/actions) is used for build and regression verification.
> Original upstream downloads: [Diorser/LiteMonitor Releases](https://github.com/Diorser/LiteMonitor/releases)

1. Requirements: Windows 10 / 11 x64, .NET 8 runtime (or build from source)
2. Extract and run `LiteMonitor.exe`
3. **Administrator privileges** are required for normal operation (`requireAdministrator` in the application manifest)
4. CPU temperature and other sensors require the **PawnIO** driver; install/update it when prompted on first run. Without administrator privileges, CPU temperature may show 0.00°C
5. Settings are stored in `settings.json` next to the exe; missing defaults are filled automatically on first launch

![LiteMonitor Main UI](./resources/screenshots/overview.png)

### 🟢 Horizontal Mode / Taskbar Display
![LiteMonitor Horizontal/Taskbar Mode](./resources/screenshots/overview3.png)

## 🖥️ Monitoring Features

| Category | Metrics |
|----------|---------|
| 💻 **CPU** | Real-time CPU usage, per-core usage bars, temperature, frequency, power, fan, liquid cooling, etc. |
| 🎮 **GPU** | GPU usage, core temperature, VRAM, frequency, power, fan; NVIDIA / AMD / Intel supported; multiple GPUs displayed simultaneously. |
| 💾 **HOST** | System memory usage, committed/virtual memory, FPS, disk temperature, motherboard temperature, case fans, etc. |
| 🔋 **Battery** | Battery status (charging state, percentage, power, current, voltage, remaining time, Wh, etc.). |
| 📀 **Disk** | Disk read/write throughput (KB/s, MB/s); multiple disks displayed simultaneously with auto/manual selection. |
| 🌐 **Network** | Real-time upload/download speed (KB/s, MB/s); multiple NICs displayed simultaneously with auto/manual selection. |
| 📈 **Traffic** | Daily upload/download traffic statistics. |
| 🔌 **Plugins** | Weather, stocks, cryptocurrency, proxy latency, exchange rates, and custom plugins. |
| 🔧 **Hardware Sensors** | Hardware details panel for viewing and monitoring all system hardware sensors. |

> 💡 Extra GPU / NIC / disk devices are hidden by default. Check the desired item in settings to display and collect it; unchecked devices are not polled.

---

### 🟢 Network Speed Test
![LiteMonitor Network Speed Test](./resources/screenshots/overview4.png) 👉 ![LiteMonitor Menu](./resources/screenshots/overview5.jpg)

### 🟢 Monitoring History
![LiteMonitor Monitoring History](./resources/screenshots/overview9.png)

### 🟢 Traffic History
![LiteMonitor Theme Editor](./resources/screenshots/overview7.png)

### 🟢 Web Dashboard
![LiteMonitor Web Dashboard](./resources/screenshots/web.png)

The built-in web dashboard supports:
- **Appearance customization**: theme (dark/light/auto), card style, accent/background colors, corner radius, density, columns, font scale
- **Layout customization**: auto-fit grid, manual rows/columns, per-card row/column spans
- **Chart cards**: multiple lines per chart, time-windowed history curves, follows desktop theme
- **Visibility control**: hide items, reorder items, group titles
- **Advanced templates**: custom CSS / HTML (persisted in the `WebUi` config section)
- **Separate cards for multiple devices**: `GPU2` / `NET2` / `DISK2`, etc.

To enable: set `"WebServerEnabled": true` in `settings.json` and choose `WebServerPort` (default `5000`), then open `http://127.0.0.1:<port>/`. With a web password set, remote configuration editing is disabled by default and requires `WebUiAllowRemoteEdit` to be enabled.

---

## ✨ Fork Additions

| Feature | Description |
|---------|-------------|
| 🎨 **Deep Web Customization** | Themes, card styles, colors, density, grid layout, per-card spans, and custom CSS/HTML for the web dashboard. |
| 📈 **Web Chart Cards** | Chart cards, multiple lines with legends, and time-windowed history curves. |
| 🧩 **Multiple Devices** | Second and further GPUs / NICs / disks can be displayed; extra devices are enabled per item. |
| 🖥️ **Per-Core CPU Bars** | Independent switches for taskbar, main panel, and web dashboard; supports gradient colors. |
| 🌗 **Follow System Theme** | Fixed theme or automatic switching between chosen dark/light themes based on Windows theme. |
| 🌙 **Dark Settings & Menus** | Settings page, context menus, and sub-windows follow the active theme; can be disabled to restore the old light UI. |
| 🎛️ **Taskbar Light/Dark Color Schemes** | Custom taskbar colors split into light and dark schemes, switched automatically with the system theme. |
| 🔋 **Native Battery Reader** | Self-healing native reader with reconnect on handle loss; supports remaining time, Wh, and text metrics. |
| 📊 **Enhanced Max Learning** | Max learning can be disabled, locked, or manually specified; added voltage/current/battery power learning. |
| 🛡️ **Sleep/Resume Protection** | Resume cooldown and UI thread watchdog to prevent taskbar hangs after wake. |
| 🧪 **Regression Projects** | 21 regression projects covering themes, multi-device, taskbar, layout, web theme, resume, etc. |

## Product Features

| Feature | Description |
|---------|-------------|
| 🎨 Theme Customization | JSON-defined colors, fonts, spacing, corner radius, etc.; extensible and reusable themes. |
| 🟥🟨🟩 Three-Level Color Alerts | Bars and values change color by thresholds; custom colors and thresholds supported. |
| 🌍 Multilingual UI | 9 built-in languages (zh, zh-TW, en, ja, ko, fr, de, es, ru) with instant switching. |
| 📊 Show/Hide Metrics | Toggle CPU, GPU, memory, disk, network, and other modules as needed. |
| 🧮 Horizontal Mode | Horizontal bar layout with per-column widths, smart unit formatting, and two-row display. |
| 📏 Adjustable Panel Width | Change panel width from the menu; layout reflows instantly. |
| 🔠 UI Scaling | Adaptive DPI plus user-defined scaling. |
| 🎞️ Smooth Animations | Smooth numeric transitions with adjustable speed. |
| 🪟 Window & UI | Rounded corners, transparency, shadows, high-quality font rendering. |
| 🧭 Auto-Hide on Screen Edge | Collapses at screen edges and reappears on hover; multi-monitor aware. |
| 🧲 Clamp to Screen | Prevents dragging the window outside the visible screen area. |
| 👆 Click-Through Mode | Window does not intercept mouse input. |
| 🔄 Auto Update Check | Silent check on startup; shows a dialog when checked manually. |
| 🚀 Auto Start | Administrator-level auto-start via Windows Task Scheduler. |
| 📂 Persistent Settings | All settings saved in real time to `settings.json`, with migration and backup support. |

---

## 🎨 Theme System

Theme files are stored in `resources/themes/`.

Example (see the theme files under `resources/themes/` for all fields):

```json
{
  "version": 3,
  "name": "DarkFlat_Classic",
  "layout": { "rowHeight": 40, "padding": 12, "cornerRadius": 10 },
  "font": { "family": "Microsoft YaHei UI", "title": 11.0, "value": 14.0 },
  "color": {
    "background": "#3C3C3C",
    "textPrimary": "#FFFFFF",
    "valueSafe": "#66FF99",
    "barLow": "#66FF99"
  }
}
```

Theme System v2 highlights (theme files currently use `version` 3):
- Simplified, unified layout fields
- Independent scaling for fonts and layout
- All layout handled automatically by `Theme.Scale`

---

## ⚙️ Settings (settings.json)

Only common fields are listed below; the file generated on first launch contains the complete set.

| Field | Description |
|-------|-------------|
| `Skin` / `SkinMode` / `SkinDark` / `SkinLight` | Active theme, fixed/follow-system mode, and dark/light themes |
| `UiFollowTheme` | Whether settings page, menus, and sub-windows follow the main app theme |
| `MonitorItems` | Monitor item list (key, visibility, sort order, etc.) |
| `PanelWidth` / `UIScale` / `Opacity` | Panel width, UI scale, opacity |
| `Language` | Active language |
| `TopMost` / `AutoStart` / `AutoHide` / `ClampToScreen` / `ClickThrough` | Window and startup behavior |
| `RefreshMs` / `AnimationSpeed` | Refresh interval and animation speed |
| `PreferredGpu` / `PreferredNetwork` / `PreferredDisk` | Preferred devices (empty = automatic) |
| `MultiDeviceEnabled` / `MultiDeviceMaxExtra` | Multi-device master switch and extra device limit |
| `TaskbarShowCpuCores` / `PanelShowCpuCores` / `WebShowCpuCores` | Per-core bar switches for the three surfaces |
| `TaskbarCustomStyle` / `TaskbarColor*` | Custom taskbar colors (light/dark schemes) |
| `WebServerEnabled` / `WebServerPort` / `WebServerPassword` | Web server switch, port, and password |
| `WebUiAllowRemoteEdit` | Whether remote web configuration editing is allowed (disabled by default) |
| `WebUi` | Web appearance, layout, card spans, chart metrics, custom CSS/HTML |

---

## 🧩 Repository Layout

| Path | Description |
|------|-------------|
| `src/Core` | Settings, themes, languages, metric rules, refresh rate, multi-device keys, pure policy logic |
| `src/UI` | Main form, taskbar panel, layouts, renderers, settings pages, controls, theme editor |
| `src/UI/Helpers` | Taskbar/theme/window/resume helper logic |
| `src/System` | Entry point, hardware monitoring, data services, update check, auto start |
| `src/System/HardwareServices` | CPU/GPU/memory/battery/disk/network/motherboard services and device management |
| `src/System/WebServer` | Built-in web server, sessions, and web page templates |
| `src/Plugins` | Plugin system and plugin executor |
| `resources/themes` | Theme JSON files |
| `resources/lang` | 9 language packs |
| `test` | 22 manual regression projects (including the progressive-refresh regression; not in the solution, built by CI) |
| `.github/workflows/build.yml` | CI: restore, Release build, regression project build checks |

---

## 🛠️ Build Instructions

### Requirements
- Windows 10 / 11 x64
- .NET 8 SDK (also verified building `net8.0-windows` with the .NET 10 SDK)
- Visual Studio 2022 / JetBrains Rider (optional)

### Build

```bash
git clone https://github.com/GWRgerry/LiteMonitor.git
cd LiteMonitor
dotnet restore LiteMonitor.sln
dotnet build LiteMonitor.sln -c Release
```

Output: `bin/Release/net8.0-windows/LiteMonitor.exe`

Current build baseline: **0 errors, 214 warnings**. Use `--no-incremental` when checking warning counts.

### Regression Tests

```powershell
dotnet run --project test/电池回归/电池回归.csproj -c Release
dotnet run --project test/每核占用回归/每核占用回归.csproj -c Release
dotnet run --project test/网页主题回归/网页主题回归.csproj -c Release
# see the test/ directory for the remaining projects
```

Build every regression project separately:

```powershell
Get-ChildItem test -Recurse -Filter *.csproj | ForEach-Object {
  dotnet restore $_.FullName
  dotnet build $_.FullName -c Release --no-restore
}
```

See [AGENTS.md](./AGENTS.md) for development conventions and upstream sync instructions.

---

## 📄 License

This project is released under the **MIT License**. A `LICENSE` file retaining the upstream copyright notice is to be added; until then, the license statement in upstream [Diorser/LiteMonitor](https://github.com/Diorser/LiteMonitor) applies.

---

## 📬 Contact & Credits

- **Fork maintainer**: GWRgerry
- **Upstream project**: [Diorser/LiteMonitor](https://github.com/Diorser/LiteMonitor)
- Issues: [GWRgerry/LiteMonitor Issues](https://github.com/GWRgerry/LiteMonitor/issues)