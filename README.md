[English](./README.en.md)

# <img src="./resources/screenshots/logo.png" width="28" style="vertical-align: middle; margin-top: -4px;" /> LiteMonitor

[![Build](https://github.com/GWRgerry/LiteMonitor/actions/workflows/build.yml/badge.svg)](https://github.com/GWRgerry/LiteMonitor/actions/workflows/build.yml)

> 🍴 **Fork 说明**
> 本仓库是 [Diorser/LiteMonitor](https://github.com/Diorser/LiteMonitor) 的个人自用 fork 开发线，在保留上游功能的基础上持续增加个性化功能与稳定性修复。
> 上游最新版**不一定包含**本仓库的附加功能；下载或构建前请确认来源。上游仓库仅作参考，不向上游提交 PR。

> 🤖 **AI 生成声明**
> 本仓库为个人自用 fork。除上游原作者（Diorser）的原始内容外，本 fork 的 README、代码、测试与文档均由 AI 完全生成，仅供个人自用与学习参考；不保证正确性、稳定性或适用性，不构成任何担保，不代表上游原作者或官方立场。

一款轻量、可定制的开源 Windows 桌面硬件监控软件 — 实时监测 CPU、GPU、内存、磁盘、网络、电池等系统性能，支持任务栏显示与网页端显示。

支持横/竖屏/任务栏/网页显示、主题跟随系统、多语言、透明度、三色报警等，界面简洁且高度可配置。

## 📦 下载与安装

> 🟢 当前 fork 的自用构建包通过 [GitHub Releases](https://github.com/GWRgerry/LiteMonitor/releases) 提供（个人自用 fork 构建，非上游官方发布）；也可以从源码构建。[GitHub Actions](https://github.com/GWRgerry/LiteMonitor/actions) 用于构建与回归验证。
> 上游原版下载：[Diorser/LiteMonitor Releases](https://github.com/Diorser/LiteMonitor/releases)

1. 系统要求：Windows 10 / 11 x64，需安装 .NET 8 运行时（或自行构建）
2. 解压后运行 `LiteMonitor.exe`
3. 正常运行时需要**管理员权限**（程序清单为 `requireAdministrator`）
4. CPU 温度等传感器需要 **PawnIO** 驱动，首次运行按提示安装/更新；非管理员运行时 CPU 温度可能显示 0.00°C
5. 配置文件为 exe 同目录的 `settings.json`，首次启动会自动补全默认配置

![LiteMonitor 主界面](./resources/screenshots/overview.png)

### 🟢 横条模式 / 任务栏显示模式
![LiteMonitor 横屏/任务栏显示](./resources/screenshots/overview3.png)

## 🖥️ 系统监控功能

| 分类 | 监控指标 |
|------|-----------|
| 💻 **处理器（CPU）** | 实时监测 CPU 使用率、每核心占用条带、温度、频率、功耗、风扇、水冷等数据。 |
| 🎮 **显卡（GPU）** | 展示 GPU 使用率、核心温度、显存、频率、功耗、风扇，兼容 NVIDIA / AMD / Intel 显卡；支持多显卡同时显示。 |
| 💾 **主机（HOST）** | 显示系统内存占用、已提交/虚拟内存、FPS 刷新率、磁盘温度、主板温度、机箱风扇等。 |
| 🔋 **电池（Battery）** | 监测电池状态（充电状态、电量、功耗、电流、电压、剩余时间、Wh 等）。 |
| 📀 **磁盘（Disk）** | 监控磁盘读写速度（KB/s、MB/s），支持多磁盘同时显示与自动/手动选择。 |
| 🌐 **网络（Network）** | 实时显示上传与下载速度（KB/s、MB/s），支持多网卡同时显示与自动/手动选择。 |
| 📈 **流量统计（Traffic）** | 统计每日上传与下载流量，帮助分析网络使用习惯。 |
| 🔌 **插件系统（Plugin）** | 支持监控天气、股票、加密货币、代理延迟、汇率等，支持自定义插件。 |
| 🔧 **硬件传感器（Sensors）** | 硬件详情面板可查看和监控系统硬件传感器数据。 |

> 💡 多显卡 / 多网卡 / 多硬盘的额外设备项默认隐藏，需在设置页手动勾选后才会显示与采集，不会主动轮询未勾选的设备。

---

### 🟢 网络测速功能
![LiteMonitor 网速测试](./resources/screenshots/overview4.png) 👉 ![LiteMonitor 菜单](./resources/screenshots/overview5.jpg)

### 🟢 监控历史
![LiteMonitor 监控历史](./resources/screenshots/overview9.png)

### 🟢 历史流量统计
![LiteMonitor 主题编辑器](./resources/screenshots/overview7.png)

### 🟢 网页版监控
![LiteMonitor 网页版监控](./resources/screenshots/web.png)

网页端支持：
- **界面自定义**：主题（深色/浅色/自动）、卡片风格、主色、背景色、圆角、密度、列数、字号
- **布局自定义**：自动铺满网格、手动行列、单卡跨行跨列
- **曲线图卡片**：一图多线、按时间窗口裁剪历史曲线、跟随桌面主题
- **显示项控制**：隐藏指定指标、调整顺序、分组标题显示
- **高级模板**：自定义 CSS / HTML（由 `WebUi` 配置节持久化）
- **多设备独立卡片**：`GPU2` / `NET2` / `DISK2` 等额外设备分别展示

开启方式：在 `settings.json` 中设置 `"WebServerEnabled": true` 并指定 `WebServerPort`（默认 `5000`），启动后访问 `http://127.0.0.1:<端口>/`。设置网页访问密码后，远程修改配置默认关闭，需要显式开启 `WebUiAllowRemoteEdit`。

---

## ✨ Fork 新增功能

| 功能 | 说明 |
|---|---|
| 🎨 **网页端深度自定义** | 网页端支持主题、卡片样式、颜色、密度、网格布局、卡片跨行跨列、自定义 CSS/HTML。 |
| 📈 **网页端曲线图** | 支持图表卡片、一图多线与图例、按时间窗口显示历史曲线。 |
| 🧩 **多硬件同时显示** | GPU / 网卡 / 硬盘支持第 2 台及以上设备，额外设备按需勾选。 |
| 🖥️ **每核心 CPU 占用条带** | 任务栏、主面板、网页三端独立开关；条带支持渐变色。 |
| 🌗 **主题跟随系统** | 可选择固定主题或跟随 Windows 深/浅色，并分别指定深色、浅色主题。 |
| 🌙 **设置页/菜单深色主题** | 设置页、右键菜单、各子窗口配色跟随主程序主题；可关闭回退旧浅色。 |
| 🎛️ **任务栏浅/深两套色** | 任务栏自定义颜色拆分为浅色/深色两套，可按系统深浅自动切换。 |
| 🔋 **电池原生读取** | 原生读取器自愈重连，支持剩余时间、Wh、文本指标等。 |
| 📊 **上限学习增强** | 上限自动学习支持关闭、锁定与手动指定，新增电压/电流/电池功率学习。 |
| 🛡️ **睡眠唤醒保护** | 唤醒冷静期 + UI 线程看门狗，避免唤醒后任务栏卡死。 |
| 🧪 **回归工程** | 21 个回归工程覆盖主题、多设备、任务栏、布局、网页主题、唤醒等。 |

## 产品功能

| 功能 | 说明 |
|---|---|
| 🎨 自定义主题 | 通过 JSON 定义颜色、字体、间距、圆角等，主题可扩展与复用。 |
| 🟥🟨🟩 三色报警 | 监控项根据阈值自动切换进度条/数值颜色，支持自定义颜色与阈值。 |
| 🌍 多语言界面 | 内置 9 种语言（简中、繁中、英、日、韩、法、德、西、俄），切换即时生效。 |
| 📊 监控项显示管理 | 按需显示或隐藏 CPU、GPU、内存、磁盘、网络等模块。 |
| 🧮 横屏模式 | 横条布局，支持每列独立宽度、单位智能格式化、两行显示。 |
| 📏 面板宽度调整 | 即时调整面板宽度，布局自动重排。 |
| 🔠 UI 缩放 | 自适应 DPI + 用户自定义缩放。 |
| 🎞️ 动画平滑 | 数值更新支持平滑动画，速度可调。 |
| 🪟 窗口与界面 | 圆角、透明度、阴影、高质量字体渲染。 |
| 🧭 靠边自动隐藏 | 靠屏幕边缘自动收起，靠近边缘自动弹出，支持多屏幕。 |
| 🧲 限制拖出屏幕 | 窗口不可拖出屏幕可视区域。 |
| 👆 鼠标穿透模式 | 窗口不拦截鼠标事件。 |
| 🔄 自动更新检测 | 启动时静默检查新版本，手动检查时展示弹窗。 |
| 🚀 开机自启 | 通过计划任务方式实现管理员级别自启动。 |
| 📂 配置文件存储 | 所有设置实时写入 `settings.json`，支持迁移与备份。 |

---

## 🎨 主题系统

主题文件位于 `resources/themes/` 目录。

示例（完整字段见 `resources/themes/` 下的主题文件）：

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

主题系统 v2 特点（主题文件当前字段 `version` 为 3）：
- 布局字段精简、统一
- 字体与布局分别独立缩放
- 所有布局由 `Theme.Scale` 自动处理

---

## ⚙️ 设置文件（settings.json）

字段较多，以下只列常用项；完整字段以首次启动生成的文件为准。

| 字段 | 说明 |
|------|------|
| `Skin` / `SkinMode` / `SkinDark` / `SkinLight` | 主题名称、固定/跟随系统模式及深/浅色主题 |
| `UiFollowTheme` | 设置页、菜单、子窗口是否跟随主程序主题 |
| `MonitorItems` | 监控项列表（Key、显示位置、排序等） |
| `PanelWidth` / `UIScale` / `Opacity` | 面板宽度、界面缩放、透明度 |
| `Language` | 当前语言 |
| `TopMost` / `AutoStart` / `AutoHide` / `ClampToScreen` / `ClickThrough` | 窗口与启动行为 |
| `RefreshMs` / `AnimationSpeed` | 刷新间隔与动画速度 |
| `PreferredGpu` / `PreferredNetwork` / `PreferredDisk` | 首选设备（空=自动） |
| `MultiDeviceEnabled` / `MultiDeviceMaxExtra` | 多设备总开关与额外设备上限 |
| `TaskbarShowCpuCores` / `PanelShowCpuCores` / `WebShowCpuCores` | 三端每核心条带开关 |
| `TaskbarCustomStyle` / `TaskbarColor*` | 任务栏自定义色（浅色/深色两套） |
| `WebServerEnabled` / `WebServerPort` / `WebServerPassword` | 网页服务开关、端口、访问密码 |
| `WebUiAllowRemoteEdit` | 是否允许远程修改网页配置（默认关闭） |
| `WebUi` | 网页端外观、布局、卡片跨度、曲线指标、自定义 CSS/HTML |

---

## 🧩 目录结构

| 路径 | 说明 |
|------|------|
| `src/Core` | 设置、主题、语言、指标规则、刷新率、多设备键、纯逻辑策略 |
| `src/UI` | 主窗体、任务栏面板、布局、渲染器、设置页、控件与主题编辑器 |
| `src/UI/Helpers` | 任务栏/主题/窗口/唤醒等辅助逻辑 |
| `src/System` | 入口、硬件监控、采集服务、更新检查、开机自启 |
| `src/System/HardwareServices` | CPU/GPU/内存/电池/磁盘/网络/主板等采集与设备管理 |
| `src/System/WebServer` | 内置网页服务、会话与网页模板 |
| `src/Plugins` | 插件系统与插件执行器 |
| `resources/themes` | 主题 JSON |
| `resources/lang` | 9 种语言包 |
| `test` | 22 个手工回归工程（含渐进刷新回归，不在 sln 内，CI 会构建） |
| `.github/workflows/build.yml` | CI：还原、Release 构建、全部回归工程构建检查 |

---

## 🛠️ 编译说明

### 环境要求
- Windows 10 / 11 x64
- .NET 8 SDK（也验证过用 .NET 10 SDK 构建 `net8.0-windows`）
- Visual Studio 2022 / JetBrains Rider（可选）

### 编译命令

```bash
git clone https://github.com/GWRgerry/LiteMonitor.git
cd LiteMonitor
dotnet restore LiteMonitor.sln
dotnet build LiteMonitor.sln -c Release
```

输出位置：`bin/Release/net8.0-windows/LiteMonitor.exe`

当前构建基线：**0 个错误、214 个警告**；核对警告数时请加 `--no-incremental`。

### 回归测试

```powershell
dotnet run --project test/电池回归/电池回归.csproj -c Release
dotnet run --project test/每核占用回归/每核占用回归.csproj -c Release
dotnet run --project test/网页主题回归/网页主题回归.csproj -c Release
# 其余回归工程见 test/ 目录
```

所有回归工程单独构建方式：

```powershell
Get-ChildItem test -Recurse -Filter *.csproj | ForEach-Object {
  dotnet restore $_.FullName
  dotnet build $_.FullName -c Release --no-restore
}
```

开发约定与同步上游方法见 [AGENTS.md](./AGENTS.md)。

---

## 📄 开源协议

本项目基于 **MIT License** 开源。仓库将补充 `LICENSE` 文件并保留上游版权声明；在补充前，以上游 [Diorser/LiteMonitor](https://github.com/Diorser/LiteMonitor) 的许可声明为准。

---

## 📬 联系与致谢

- **Fork 维护者**：GWRgerry
- **上游项目**：[Diorser/LiteMonitor](https://github.com/Diorser/LiteMonitor)
- 问题反馈：[GWRgerry/LiteMonitor Issues](https://github.com/GWRgerry/LiteMonitor/issues)