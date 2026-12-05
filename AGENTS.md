# AGENTS.md — LiteMonitor 仓库开发约定

本文件适用于**本仓库（GWRgerry/LiteMonitor 的 fork）**内的开发工作。
上游为 Diorser/LiteMonitor；本仓库只维护自己的开发线，不向上游推送、不开 PR。

## 构建

- 环境：Windows x64 + .NET 8 SDK（本机也验证过用 .NET 10 SDK 构建 net8.0-windows）。
- 完整构建：

```powershell
dotnet restore LiteMonitor.sln
dotnet build LiteMonitor.sln -c Release
```

- 当前基线：**0 个错误、215 个警告**。警告数明显增加时先查原因，不要顺手压警告。
- 干净克隆必须能直接构建。csproj 里 `使用说明(必读).txt` 用 `Condition="Exists(...)"` 保护，该文件不在仓库属正常。
- sln 只有 Debug/Release | Any CPU 配置，不要新增平台配置，除非确有需要。

## 运行与调试

- 程序清单 `app.manifest` 为 **requireAdministrator**：正常运行时需要管理员权限。
- 非提权冒烟：用临时 asInvoker 清单覆盖构建，不改动仓库内的 app.manifest：
  `dotnet build LiteMonitor.csproj -c Debug -p:ApplicationManifest=<临时目录>\asInvoker.manifest -o <临时目录>\out`
  注意非提权下 CPU 温度会显示 0.00°C（PawnIO 传感器需要管理员权限），这是预期，不是回归。
- 设置文件 `settings.json` 在 **exe 同目录**，首次启动会补全默认值；该文件不提交。
- 单实例：基于 exe 路径的 Mutex，冒烟时同一 exe 只能跑一个实例。
- 网页端：settings.json 里 `WebServerEnabled=true`、`WebServerPort` 指定端口，启动后访问 `http://127.0.0.1:<port>/` 应返回 200（标题 LiteMonitor WebServer）。
- 冒烟结束用 `Stop-Process` 结束进程；无边框窗口下 `CloseMainWindow` 不可靠。

## 测试

- `test/` 下 6 个手工回归工程不在 sln 里：`反馈核验`、`发版审查`、`安全修复回归`、`节假日回退`、`电池回归`、`每核占用回归`。
- `电池回归` 覆盖 `BatteryReader`/`BatteryDevice` 的布局解析、百分比/功率换算、缓存与失败自愈：

```powershell
dotnet run --project test/电池回归/电池回归.csproj -c Release
dotnet run --project test/每核占用回归/每核占用回归.csproj -c Release   # 90 项断言
```
- 单独构建（CI 也会做）：

```powershell
Get-ChildItem test -Recurse -Filter *.csproj | ForEach-Object {
  dotnet restore $_.FullName
  dotnet build $_.FullName -c Release --no-restore
}
```

- 改动涉及 CPU/GPU/磁盘/网络/任务栏/插件时，至少构建对应模块并做一次本地冒烟；硬件相关改动优先在真机验证。

## 分支与提交

- `master` 是开发主线，保持可构建、CI 绿色。
- 功能用 `feat/<简短英文>`，修复用 `fix/<简短英文>`，合并回 master 后再推送。
- 提交信息用中文、conventional 前缀（`feat:`、`fix:`、`chore:`、`docs:`），一行主题 + 必要说明。
- 不提交：`settings.json`、`*.log`、`bin/`、`obj/`、个人配置与截图（见 `.gitignore`）。

## 上游同步

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-upstream.ps1          # 只同步、不推送
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/sync-upstream.ps1 -Push   # 同步并推送 origin
```

- 脚本只拉取上游 `master` 单分支（全分支 fetch 在慢网络下容易挂）。
- 合并后先构建 + 冒烟，通过再 `-Push`。
- 上游的 issue/PR 只作为参考，不直接改写上游仓库。

## 修改原则

- 最小改动，优先沿用现有 UI/主题/多语言/设置体系。
- 不引入新依赖，除非有明确理由并在提交说明里写清。
- 改行为前先读 `src/UI`、`src/System/HardwareServices`、`src/Core/Settings.cs` 相关代码，保持现有配置键兼容。
- 电池指标（`BAT.*`）优先走 `BatteryService` 里的原生读取器 `BatteryReader`（句柄失效自动重枚举），LHM 传感器只作兜底；改这块时保持 `BatteryDevice` 的两种 `BATTERY_INFORMATION` 布局兼容与插电/放电符号约定。
- 网页端自定义配置存在 `settings.json` 的 `WebUi` 节（`src/Core/WebUiConfig.cs`），整页模板占位符为 `FAVICON`、`AUTH_REQUIRED`、`WEBUI_JSON`；改内置页 `WebPageContent.IndexHtml` 时不要引入新的双花括号占位符以外的模板语法。
- 任务栏「每核心 CPU 占用」条带（`src/UI/CpuCoreBarGeometry.cs` + `TaskbarRenderer.DrawCpuCores`）：条带是**合成列**（`Key = CPU.Cores`），不写回 `MonitorItems`，因此不要试图用 `MonitorItemConfig` 或标准键白名单去配置它；开关是 `Settings.TaskbarShowCpuCores`（默认 true）。几何规则全部集中在 `CpuCoreBarGeometry`（宽度上限、降级、DPI），改绘制时不要在那里之外再收一次宽度；条带**只画负载彩条、不画轨道底色也不填背景**，透明键区域必须保持镂空。垂直任务栏不显示条带。
