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

- 当前基线：**0 个错误、214 个警告**（历史基线 215，去掉一处硬编码分支后减 1）。
  警告数明显增加时先查原因，不要顺手压警告。注意：不带 `--no-incremental` 的增量构建会显示「0 个警告」，
  那是跳过编译的假象，核对基线时必须加 `--no-incremental`。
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

- `test/` 下 23 个手工回归工程不在 sln 里：`反馈核验`、`发版审查`、`安全修复回归`、`节假日回退`、`电池回归`、`每核占用回归`、`刷新率回归`、`校准行布局回归`、`任务栏分列回归`、`任务栏留空列回归`、`任务栏策略回归`、`任务栏双套色回归`、`多设备键回归`、`多设备标签回归`、`主题跟随回归`、`着色规则回归`、`网页主题回归`、`设置行宽度回归`、`设置页配色回归`、`文本指标回归`、`电源唤醒回归`、`渐进刷新回归`、`监控项缓存回归`。
- `电池回归` 覆盖 `BatteryReader`/`BatteryDevice` 的布局解析、百分比/功率换算、缓存与失败自愈；
  `刷新率回归` 覆盖 `RefreshRate` 的常量、夹取边界与三种用途下限；
  `校准行布局回归` 覆盖 `LiteSettingsItem` 的标签/控件不重叠不变量（`Label.Right <= ctrl.Left`），
  以及 `UIUtils.FormatNumber` 的格式化结果与真实设置页控件显示文本；
  `任务栏分列回归` 覆盖 `TaskbarPairing` 的两两分组与「换列」语义；
  `任务栏留空列回归` 直接调用 `HorizontalLayout.Build`，验证「换列留空」列不会被压成 0 宽、
  下排为 `Rectangle.Empty`、上排保持顶部对齐，且面板模式不受该标记影响；
  `任务栏策略回归` 覆盖 `TaskbarShellDetector.ResolveLayoutKind` 的 ExplorerPatcher 优先判定
  （EP 的 `OldTaskbar`=2 是 Win10 (ExplorerPatcher) 挤占式，0 是原生浮层，1 只在 build<26002 算挤占）与结构/版本兜底，
  `TaskbarPanelWidth.Decide` 的宽度护栏三档（Accept/KeepOld/WaitStable），以及 `TaskbarAlignMigration` 的一次性迁移。
  该工程因要读注册表，目标框架是 `net8.0-windows`（`net8.0` 会报 CA1416）；
  `任务栏双套色回归` 覆盖 `TaskbarCustomColors` 的浅/深两套默认值、按系统深浅取色、「预览另一套」取反、
  非法十六进制回落与 `ParseColor`/`IsValidHex` 边界；
  `多设备标签回归` 覆盖 `LanguageManager` 的多设备文案派生（9 种语言：首选文案不变、额外设备不退回裸键名、
  组标题带编号且 emoji 不重复、`Short.` 保持原样、西文拼词补空格、俄语词尾不被编号插断），
  需要把 `resources/lang/*.json` 复制到输出目录；
  `多设备键回归` 覆盖 `MultiDeviceKeys` 的设备前缀/解析/换基/排序、额外设备数量夹取、
  「只有真正被勾选的额外项才采集」的开销门控，以及总开关关闭时签名必须回到全 0；
  `主题跟随回归` 覆盖 `ThemeManager.ResolveActiveSkin`/`IsFollowSystem`/`IsThemeAvailable` 与
  `SystemThemeProbe.ConsumeChanged` 的「首次只建基线」语义（需要把 `resources/themes/*.json` 复制到输出目录）；
  `着色规则回归` 覆盖 `StatusColorPolicy` 的阈值合并与三端一致；`网页主题回归` 覆盖 `WebThemePalette`
  的主题→CSS 变量换算，以及 `WebUiConfig.Normalize` 的网格行列夹取、跨行跨列串校验、每卡曲线清洗；
  `设置行宽度回归` 覆盖 `MonitorLayout` 在 1/1.25/1.5/2 四档缩放下的控件不重叠（必须在设置 `UIUtils.ScaleFactor`
  之后再访问 `MonitorLayout`，因此一档一个进程，缩放值从 `args[0]` 传）；
  `设置页配色回归` 覆盖 `UIColors` 的浅色回退逐字段等于旧值、`ApplyDark` 确实产出深色且卡片与主背景有层次、
  `UiFollowTheme` 开关与 `FollowTheme` 标记的联动，并在 `resources/themes` 的每套主题下断言
  正文/卡片文字对比度 ≥4.5:1、次要文字 ≥3:1（WCAG 相对亮度）；
  `电源唤醒回归` 覆盖 `PowerResumeMonitor` 的阶段阶梯（Hard 4000 / Soft 10000 / Slow 60000 / 硬上限 30000，
  Critical 各边界 +5000）、重复广播幂等、`ProbeDue` 每秒一次配额、`UiThreadWatchdog` 的连续 2 次降级与连续 10 次解除、
  以及两个类的全部公开常量（99 项，HintPath 引用已构建 dll，需先 `dotnet build LiteMonitor.sln -c Release`）。

```powershell
dotnet run --project test/电池回归/电池回归.csproj -c Release
dotnet run --project test/每核占用回归/每核占用回归.csproj -c Release   # 150 项断言
dotnet run --project test/刷新率回归/刷新率回归.csproj -c Release       # 43 项断言
dotnet run --project test/校准行布局回归/校准行布局回归.csproj -c Release  # 146 项断言
dotnet run --project test/任务栏分列回归/任务栏分列回归.csproj -c Release      # 37 项断言
dotnet run --project test/任务栏留空列回归/任务栏留空列回归.csproj -c Release  # 22 项断言
dotnet run --project test/任务栏策略回归/任务栏策略回归.csproj -c Release      # 48 项断言
dotnet run --project test/任务栏双套色回归/任务栏双套色回归.csproj -c Release  # 30 项断言
dotnet run --project test/多设备键回归/多设备键回归.csproj -c Release          # 80 项断言
dotnet run --project test/多设备标签回归/多设备标签回归.csproj -c Release      # 365 项断言
dotnet run --project test/主题跟随回归/主题跟随回归.csproj -c Release          # 28 项断言
dotnet run --project test/着色规则回归/着色规则回归.csproj -c Release          # 203 项断言
dotnet run --project test/设置行宽度回归/设置行宽度回归.csproj -c Release      # 23 项断言/档，需传缩放
dotnet run --project test/设置页配色回归/设置页配色回归.csproj -c Release      # 55 项断言
dotnet run --project test/网页主题回归/网页主题回归.csproj -c Release          # 105 项断言
dotnet run --project test/电源唤醒回归/电源唤醒回归.csproj -c Release          # 99 项断言
dotnet run --project test/监控项缓存回归/监控项缓存回归.csproj -c Release        # 18 项断言，需先把主工程 Release 构建好
```

- **改 `src/Core` 或 WebServer 的公共代码时注意 `test/反馈核验`**：该工程 `EnableDefaultCompileItems=false`，
  只显式引用少数源文件，并自带精简 `Settings` 桩类。若被它引用的文件（如 `WebSessionManager.cs`）用到了
  新的 `Settings` 属性或新类型，要同步补桩字段、并把新源文件加进它的 csproj，否则 CI 的回归构建步骤会红。
- 单独构建（CI 也会做）：

```powershell
Get-ChildItem test -Recurse -Filter *.csproj | ForEach-Object {
  dotnet restore $_.FullName
  dotnet build $_.FullName -c Release --no-restore
}
```

- 改动涉及 CPU/GPU/磁盘/网络/任务栏/插件时，至少构建对应模块并做一次本地冒烟；硬件相关改动优先在真机验证。

## 分支与提交

- **少 push**：频繁推送会触发 GitHub 风控。本地累积提交，一个批次（一轮任务）结束时只推一次；
  中间过程用 `git commit` 留痕即可，不要把每个小改动都推上去。推送前先本地构建 + 回归通过。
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
- 任务栏布局的 DPI 必须与任务栏自身同源：`HorizontalLayout.ResolveDpiScale()` 在任务栏模式优先 `TaskbarWinHelper.GetTaskbarDpi()`（`GetDpiForWindow(Shell_TrayWnd)`），不要直接用 `Graphics.FromHwnd(IntPtr.Zero)` 的桌面 DC —— 远程桌面/虚拟显示器下两者会不一致，导致整窗宽度按比例（如 ×0.8）收缩。
- 任务栏策略只有一处判定：`src/Core/TaskbarShellDetector.ResolveLayoutKind()`（由 `TaskbarWinHelper.DetectLayoutKind()` 调用），
  结果是 `TaskbarLayoutKind.LegacySqueeze`（Win10 式挤占，面板 `SetParent` 到 ReBarWindow32 下）或 `TaskbarLayoutKind.NativeWin11`（原生浮层）。
  **判定顺序不能改回「只看窗口结构」**：装了 ExplorerPatcher 时以注册表 `HKCU\Software\ExplorerPatcher` 的 `OldTaskbar` 为准——
  `0` = Windows 11 (default)，原生浮层；`2` = Windows 10 (ExplorerPatcher)，EP 的 Win10 式任务栏（挂 ReBar）；`1` = 库存 Win10 任务栏，
  只有 build<26002 时可用（EP 的 `AdjustTaskbarStyleValue` 在 build>=26002 会把残留的 1 归一化为 0，按原生浮层处理）；
  Win10 系统（build<22000）无条件按 Win10 式处理。没装 EP 或配置缺失/无效时才退回「`Shell_TrayWnd → ReBarWindow32 →
  MSTaskSwWClass/MSTaskListWClass` 链存在即 Win10 式，否则 `osBuild < 22000`」。
  原因（2026-12-11 实测）：原生 Win11 任务栏里**同样存在** ReBar→MSTaskSwWClass 这条链，只看结构会把原生 Win11 误判成挤占式，
  面板被挂到 ReBar 下挤压任务列表，而原生 Win11 任务栏是 XAML 合成的（`Windows.UI.Composition.DesktopWindowContentBridge`
  覆盖整条任务栏），面板作为兄弟子窗口被完全遮住 —— 表现为「任务栏小窗彻底不显示」，主面板不受影响。
  （更早的 1.3.7 基线曾把 0/1/2 语义写反，2026-12-19 对照 EP 官方 GUI 资源与 `AdjustTaskbarStyleValue` 源码修正；
  `EP_OLD_TASKBAR_*` 常量已改名为 `EP_STYLE_*`，不要再按旧映射改回。）
  布局类型在当前进程内不是常量：`TaskbarWinHelper` 每个实例保存自己的 `_layoutKind`，
  `TaskbarBizHelper.FindHandles()` 发现 Shell_TrayWnd 句柄换代时调 `RefreshLayoutKind()` 重探并切换策略、
  清掉 `GetTaskbarRect` 缓存（缓存键含 hTaskbar），同时 `ResetSqueezeState()`。不要改回 static readonly 缓存或
  构造时快照 `_isNativeWin11`。Explorer 重启/EP 重启任务栏会销毁挂在 ReBar 下的子窗句柄：`TaskbarForm.OnHandleCreated`
  负责重放 `ApplyLayeredStyle` 并重新 Attach（`_constructed` 之前跳过）；`Tick` 发现 `!IsHandleCreated` 时不再碰
  守卫/主题/定位，而是进 `TryRecoverAfterShellRestart()`（每 2s 一次，重建句柄→Attach→UpdateTaskbarRect→ReloadLayout→
  UpdatePlacement→EnsureVisible→ReloadMode，异常记 `[SHELL]` 日志不外抛）。`MainForm` 收到 `WM_TASKBARCREATED` 后
  用 `_taskbarRebuildVersion` 版本号去抖（600ms，只保留最后一次；手动 `ToggleTaskbar` 与关闭窗口会作废排队回调），
  不要改回无去重的 3 秒 `Task.Delay` 回调。
  **挂载降级（低完整性/权限受限）**：`TaskbarWinHelper.AttachToTaskbar` 在挤占式 `Attach` 后核对
  `GetParent(form.Handle)` 是否等于策略期望父窗；不等（实测工作区目录带 `Low Mandatory Level` 标签，
  从其中启动的 exe 也是 Low IL，对 explorer 的 ReBar 调 `SetParent` 返回 `ERROR_ACCESS_DENIED(5)`，
  Windows 把子窗留在桌面 Progman 下、面板跑到屏幕顶部 `(0,0)`）时，立刻把 `_layoutKind` 改为
  `NativeWin11`、换用原生浮层策略重新 `Attach` 并清定位缓存；`SetPosition` 收到降级结果当帧返回，
  下一帧按浮层公式定位。不要让它在低完整性下每帧重试挤占式挂载。真机验证请在 `%TEMP%`（不带 Low 标签）
  构建/运行，否则会命中这条降级而看不到 Win10 挤占式挂载。
- 原生 Win11 结构下走 `src/UI/Helpers/TaskbarStrategyNativeWin11.cs`：`Attach` 先 `SetParent(form, 0)` 退回顶层窗口再
  `ApplyTopLevelWindowStyle`（清 `WS_CHILD`、补 `WS_VISIBLE|WS_CLIPSIBLINGS`），`GetExpectedParent` 返回 `IntPtr.Zero`（永远不挂在任务栏下）。
  `SetPosition` 只在窗口还**不是置顶**（`WS_EX_TOPMOST` 未置位）时用 `HWND_TOPMOST`；已经是置顶窗口时改用
  `SWP_NOZORDER|SWP_NOACTIVATE|SWP_SHOWWINDOW` 只改位置尺寸、**绝不再传 `HWND_TOPMOST`**——实测对已置顶窗口重发
  `HWND_TOPMOST` 会把它重新插到同层置顶窗口最上面，每 Tick 一次就会把面板压到 Windows 任务栏自己的右键菜单
  （`#32768`，同样在置顶层）之上。需要重新置顶时交给 `TaskbarZOrderGuard.EnsureOnTop`。
  `TaskbarZOrderGuard.IsLikelyCovered` 对顶层浮层要沿 `GW_HWNDPREV` 扫描整条链（上限 32）：跳过不可见/最小化/本 PID 窗口，面板是置顶窗而上面遇到非置顶窗口即停止；只有**可见、置顶、与面板矩形相交的 shell 宿主**（`Shell_TrayWnd`/`Shell_SecondaryTrayWnd`/`Windows.UI.Core.CoreWindow`/`XamlExplorerHostIslandWindow`/`MultitaskingViewFrame`）才算遮挡，右键菜单（`#32768`）和其它置顶浮窗属于合法在上、不能抬面板压它。WS_CHILD 挤占式保留原来的单兄弟相交判断。前台变化钩子立即 `BeginInvoke(EnsureVisible)` 之外再用一次性 WinForms Timer 在 300ms 后补查一次（Explorer 往往先切前台再把任务栏抬上置顶，立刻查会扑空）；Tick 里的兜底保留。
  浮层位置由 `TaskbarBizHelper.UpdatePlacement` 自己按屏幕算：`alignLeft = _cfg.TaskbarAlignLeft && (sysCentered || _isNativeWin11)`，
  原生结构下不要求系统居中也允许左对齐。**不要试图在原生 Win11 上用 `SetParent` 挂到任务栏**，必然被 XAML 合成层遮住。
- **子窗口探测不要用 `FindWindowEx`**：ExplorerPatcher 改造过的任务栏里 `FindWindowEx(rebar, 0, "MSTaskSwWClass", null)`
  返回 0（跨进程类名匹配不上），必须用 `TaskbarWinHelper.FindChildByClass()`（`GetWindow(GW_CHILD)` + `GetClassName` + `GW_HWNDNEXT` 深度走查）。
- 任务栏宽度变更要走稳定化 + **护栏**：`TaskbarForm` 的布局签名需连续 2 tick 稳定才重建；宽度应用统一走
  `src/Core/TaskbarPanelWidth.cs` 的 `Decide()` 三档（`Accept` / `KeepOld` / `WaitStable`），大跳变需连续
  `StableTicksRequired = 3` tick 确认才接受，宽度 `< MinSaneWidth = 16` 一律视为测量失败保持旧值。
  **不要写成「超过阈值就永久忽略」**：旧宽度已经异常（如被写成 2px）时必须靠「旧宽不可信就接受新值」自愈，
  否则会永久锁死在 2px。`ReloadLayout()` 与 `TryRelayoutOnDpiChange()` 两处直接写 `Width` 的路径也要先过 `IsSane`。
  DPI 变化由 `TryRelayoutOnDpiChange()` 自动重建，不要求用户重启。异常写入 exe 同目录 `LiteMonitor_Ui.log`（`src/UI/Helpers/UiWidthLog.cs`，已限流）。
- 文本类指标（`MEM.Committed`、`MEM.Virtual`、`BAT.Remain`、`BAT.Wh`）走 `src/Core/TextMetrics.cs`：`MetricUtils.GetType` 判为 `Text`，`TextValue` 由 `TextMetrics.GetText(key)` 提供且 `Value = null`，**不参与数值平滑**；进度条只有在 `TextMetrics.GetUsageRatio(key)` 返回非空（真有「已用/总量」比例，如 `MEM.Committed`/`MEM.Virtual`）时才画。新增此类键必须同时登记到 `InitDefaultItems`、`Keys` 数组与 9 份语言包，并确认 `UIGroup` 落点（`MEM.Committed`/`MEM.Virtual` 归 `HOST`）。
- FPS 是**反向指标**：`MetricUtils.GetState` 中低于 `Thresholds.Fps.Crit` 判红、低于 `Warn` 判黄（默认 30/45），不要把它放回「自适应百分比越高越红」的分支。
- 电池文本项的两个开关（`Settings.BatteryShowRemain`、`Settings.BatteryShowWh`）与可见性是双向同步的：改开关后调 `SyncBatteryTextVisibility()`，直接改 `VisibleInPanel` 后调 `SyncBatteryTextSwitchesFromItems()`，两边不要各写一套判断。
- 任务栏双行分列只有一处规则：`src/Core/TaskbarPairing.cs`。任务栏双行模式下已勾选项按 `TaskbarSortIndex` 顺序**两两并一列**；
  某项勾了「换列」（`MonitorItemConfig.TaskbarBreakAfter`）就在它之后结束当前列、另起一列，那一列只剩上排一项、下排留空位。
  `BuildColumnIndex`/`BuildColumnLastFlags`/`BuildHalfTopFlags` 同时供设置页分组横线与 `UIController.BuildColumnsCore` 使用，
  不要在两端各写一套判断。留空列必须靠 `Column.TopAlignTop` 让布局层与绘制层把它当「只画上排」，
  不要试图塞一个 `Top = null` 的空列——`col.ColumnWidth = Math.Max(widthTop, widthBottom)` 会把它压成 0 宽。
  这个标记是逐项布尔字段，不走 `SettingsHelper` 标准键白名单，不需要新增 `MonitorItemConfig` 键。
  **未勾选「任务栏」的项一律不参与配对**：设置页列表先取已勾选项算列号，再用 `TaskbarPairing.ExpandFlags`
  把结果摊回整表，未勾选行的 `SetPairing(..., participates: false)` 会置 `_pairingActive = false`、不画任何横线。
  勾选状态变化由 `MonitorItemRow.TaskbarVisibilityChanged` 触发 `MonitorPage.RefreshTaskbarPairing()` 重算，
  不要在绘制层再判断一次可见性。
- 任务栏「每核心 CPU 占用」条带（`src/UI/CpuCoreBarGeometry.cs` + `TaskbarRenderer.DrawCpuCores`）：条带是**合成列**（`Key = CPU.Cores`），不写回 `MonitorItems`，因此不要试图用 `MonitorItemConfig` 或标准键白名单去配置它。
  开关有三个独立字段，**三端各管各的**：`Settings.TaskbarShowCpuCores`（任务栏）、`Settings.PanelShowCpuCores`（主面板）、`Settings.WebShowCpuCores`（网页端），默认都是 true。
  绘制只有一处实现：`src/UI/CpuCoreBarPainter`（`ReloadGradient` 缓存 1px 色带位图 + `Draw`），任务栏与主面板都转调它，不要在任一端再写一套画笔；
  主面板的条带项由 `UIController.InsertPanelCpuCoresItem()` 在 `CPU.Load` 之后插一条 `MetricRenderStyle.CoreBars` 的 `MetricItem`（`UILayout` 里独占一行）。
  网页端由 `LiteWebServer.WriteSnapshotJson` 输出 `cpuCores{loads,grad,stops}` 字段（仅在开关开启时输出），页面侧 `renderCores` 负责画。
  条带负载数组要**与桌面端同口径沿用上一帧**：`GetCpuCoreLoads()` 在硬件重载/枚举期间会返回 null，
  网页端若直接输出会每几帧闪一次空条带（实测 20 次采样 12 次为空）。`LiteWebServer` 用 `_lastCoreLoads` 缓存：
  开关关闭立刻清空，取到非空就更新，取不到就沿用上一帧——不要在网页端另写一套判断。
  几何规则全部集中在 `CpuCoreBarGeometry`（宽度上限、降级、DPI），改绘制时不要在那里之外再收一次宽度；条带**只画负载彩条、不画轨道底色也不填背景**，透明键区域必须保持镂空。垂直任务栏不显示条带。
  条带列的位置由 `CpuCoreBarGeometry.ResolveInsertIndex` 决定：**插在 CPU 占用列之前**（面板最左侧、紧贴 CPU），不是其后；找不到 `CPU.Load` 列时退回索引 0。改位置时改这个纯函数，不要在 `UIController` 里再写一套索引判断。
- 设置页数字输入框的回填统一走 `src/Core/UIUtils.cs` 的 `UIUtils.FormatNumber`（最多 2 位小数、去掉末尾 0、
  固定用 `.` 作小数点，InvariantCulture）。**不要写 `((int)get()).ToString()`**——上限是 float，强转会吃掉小数
  （12.6 → 12、1.6 → 1）；**也不要直接 `ToString()`**——float 转 double 会带出 `9.10000038146973` 这种尾巴。
  `AddInt` 是 int 语义、保持 `ToString()` 即可；`AddDouble` 与硬件校准区（`AddCalib`）已经用它。
- 设置页滚动容器（`SettingsForm` 内容区与 6 个设置页共用的 `src/UI/Controls/LiteUI.cs` 的 `BufferedPanel`）：
  **不要叠 `WS_EX_COMPOSITED`**（拖动滚动条时整窗停在按下帧、且动态切换嵌套控件可见性会报 "Unable to set Win32 parent"），
  也**不要重写 `WM_ERASEBKGND` 拦截**（`AllPaintingInWmPaint` 下基类本就忽略背景擦除，旧拦截冗余）。
  `BufferedPanel` 的 `AutoScroll` setter 在 `base.AutoScroll = value` 后对 true 强制 `SetScrollState(ScrollStateFullDrag, true)`，
  并在 `WndProc` 调 `base.WndProc` 之后、收到 `WM_SETTINGCHANGE(0x001A)` 且 `AutoScroll` 为真时再次强制——本机实测
  `SPI_GETDRAGFULLWINDOWS=0`（即使注册表 `DragFullWindows=1`），WinForms 默认只在松手时滚动，表现为「拖动时只有滑块动、内容不跟着走」。
  `PluginPage` 的旧 `SafeBufferedPanel` 克隆已删除，统一复用 `BufferedPanel`；设置页不要再另建自己的滚动容器实现。
- 刷新率只有一处约束：任何把 `Settings.RefreshMs` 当定时器间隔的地方都必须走 `src/Core/RefreshRate.cs`，
  不要在调用点各自写死上下限。主面板用 `ForMainPanel`（≥80 ms）、任务栏用 `ForTaskbar`（≥60 ms）、
  网页推送用 `ForWebBroadcast`（没有 60/80 ms 的历史下限，直接 clamp 到 [100, 10000]）。
  `Settings` 是单例，改完保存后下一轮读取即生效，不需要重启程序或网页服务。
- 网页端过渡时长是 CSS 变量 `--t-bg` / `--t-ring` / `--t-bar`，由 `syncTransitionTiming()` 按实测推送间隔动态设置；
  改过渡效果时改这两个变量或函数，不要再写死 `transition: ... 0.4s` 这类固定时长。
- 进度条是否显示只有一处判定：`src/Core/BarVisibility.cs`。`ShouldDrawBar(key)` 按 `MetricUtils.GetType` 分类——`Percent`/`Memory`/`Temperature`/`Frequency`/`Power`/`RPM`/`Voltage`/`Current`/`FPS` 画条；`Text` 仅在 `TextMetrics.GetUsageRatio` 有值时才画（目前只有 `MEM.Committed`/`MEM.Virtual` 有真实比例，`BAT.Remain`/`BAT.Wh` 无比例、不画）；`DataSpeed`/`DataSize`/`Unknown`（`NET.*`、`DISK.Read/Write`、`DATA.*`）**没有天然上限，不画条**。
  桌面端 `UILayout`（布局层留空 `BarRect`）与 `UIRenderer.DrawStandardItem`（渲染层二次确认）、网页端 `LiteWebServer` 的 `bar` 字段与 `WebPageContent` 的进度条元素都走这同一个判定，不要在任何一端另写规则；网页端 `pct = -1` 表示无条。
- `MetricUtils.GetProgressValue` **不要加回 `Math.Max(0.05, ...)` 之类的视觉下限**：0 必须显示成 0，否则文本项/零负载会出现假进度。
- 上限自动学习与手动锁定：`SettingsHelper.UpdateMaxRecord` 是唯一入口（5 个调用点全在硬件处理层），它先判 `IsMaxLearningEnabled()`（`Settings.MaxLearnEnabled`，默认 true）与 `IsMaxLocked(key)`（`Settings.LockedMaxKeys`），再按 key 上调 `RecordedMax*`。电压/电流/电池功率的上限也已改成可学习、可手填（`RecordedMaxCpuVoltage`/`RecordedMaxBatPower`/`RecordedMaxBatVoltage`/`RecordedMaxBatCurrent`），不要再写死常量。设置页「硬件参数校准」里每项右侧的锁定按钮通过 `SetMaxLocked` 落库。

- 主题只有两处「当前生效哪套」的判定：固定模式用 `Settings.Skin`，跟随系统用 `ThemeManager.ResolveActiveSkin(cfg)`（内部按 `SystemThemeProbe.IsLightTheme()` 选 `SkinDark`/`SkinLight`，目标不可用时按 `cfg.Skin` → `DefaultDarkSkin` 逐级回落）。所有「应用主题」的入口都必须走它，**不要直接读 `cfg.Skin` 再 ApplyTheme**——跟随时那会用到用户根本不看的固定主题；唯一例外是主题编辑器的「应用」，它就是要立刻看到被编辑的那套主题。系统深浅变化由 `UIController.Tick` 每 ≥2000ms 采样一次（`SystemThemeChanged()` 首次只建基线），检测到变化用 `ApplyTheme(..., retainData: true)` 只换配色、不重建列数据。
- 设置页与右键菜单的配色只有一个来源：`src/UI/Controls/LiteUI.cs` 的 `UIColors`。`ApplyLight()` 是旧浅色原值（必须逐字段保持不变），`ApplyDark(ColorConfig?)` 由 `WebThemePalette` 的背景派生，`ApplyForSettings(cfg)` 在 `UiFollowTheme` 为真时跟随 `ThemeManager.Current`、为假时完全回旧浅色。控件里**不要直接写 `Color.White`/`Color.Gray`/`Color.FromArgb(2xx,…)`**，一律写成 `UIColors.IsLight ? 旧值 : UIColors.X`；子窗口在建窗时调 `UIColors.ApplyForSettings`（设置页在 `SettingsForm` 构造函数里 `InitPages()` 之前），右键菜单调 `LiteMenuRenderer.Apply(menu)`。图表里的数据线/状态色不要跟着改。
- 多硬件同时显示（上游 #667 第 4 条）的键规则只有一处：`src/Core/MultiDeviceKeys.cs`。首选设备沿用旧键（`GPU.Load`/`NET.Up`/`DISK.Read`），第 2 台起是 `GPU2.*`/`NET2.*`/`DISK2.*`（编号从 2 开始）。**额外设备默认必须隐藏**：`SettingsHelper.InitDefaultItems` 预登记 `GPU2..GPU5/NET2..NET5/DISK2..DISK5` 共 44 项且 `VisibleInPanel=VisibleInTaskbar=false`，采集侧一律先过 `MultiDeviceKeys.HasEnabledExtraItems(cfg, category)` 门控——只看 `MultiDeviceEnabled` 会让默认配置去轮询所有额外硬盘、白白唤醒休眠盘。额外设备取不到值时必须返回 `null`，**绝不能回落到首选设备的值**（否则 `NET2.Up` 会显示首选网卡的速率）；上限学习用 `NormalizeMaxKey` 归一到首选设备的 `RecordedMax*`。任务栏不显示额外设备项。**排查提示**：真机 `settings.json` 里看不到 `GPU2.*` 不等于补登记失效——`SettingsHelper.Load()` 只在内存里补，没有触发保存（改设置/退出）就不会写回磁盘；实测真机配置副本调 `Load()` 得 80 项、44 个多设备键全在白名单且全隐藏，磁盘文件仍是 36 项。核对补登记要调 `Load()` 看内存结果，别直接数 JSON 文件。
  **额外设备不要加「空闲 N 分钟就停更」的退避**（2026-12-12 实测）：一块盘/一张网卡一旦停更，之后重新有流量也永远不会再被采样，`DISK2.Read`/`NET2.Up` 会永久停在 0，功能等于失效。不唤醒休眠设备的诉求由 `enabled.Contains(index)` 承担——**没勾选的设备一个都不碰，并且必须 `return false` 交回调用方的原有退避逻辑**，返回 `true` 会让它既不走额外采集也不走慢速扫描、读数永久停更。首选网卡分支调 `ProcessExtraNetwork(hw, cfg, allowUpdate: false)` 只登记序号，**绝不能再 `hw.Update()` 一次**——LHM 的 Throughput 是「字节差/时间差」，二次采样间隔≈0 会把刚读到的速率打成 0。
  **序号是「去掉首选后的枚举第 N 个」**：`ResolveNetIndex`/`ResolveDiskIndex` 按物理枚举顺序跳过首选设备编号，所以以太网不一定是 NET2。本机实测 5 张网卡里有 2 个「本地连接*」Wi-Fi Direct 虚拟适配器没有被 `_virtualNicKW` 过滤掉，占了序号，导致「以太网」落到 NET5；提权实测 NET5.Up/Down 连续 8 次采样有值（26.6/557KB/s）证明链路正常，只是名字与用户预期不符。要按名字精确指定设备，用 `PreferredNetwork`/`PreferredDisk` 先锁定首选。
- 多设备标签**不要往 9 份语言包各写 44 个键**：额外显卡/网卡/硬盘的文案由 `src/Core/LanguageManager.cs` 在查表失败后运行时派生（`TryDeriveMultiDeviceText`/`TryParseDeviceToken`/`RenameCategoryWord`）——把编号插在类别词之后（GPU使用率→GPU2使用率），文案本身没有类别词时给 `Items.` 补前缀（显存占用→GPU2显存占用、上传→网络2上传），`Short.` 不补前缀（GCLK 保持原样），编号后紧邻的小写字母要吃掉（俄语 Диска 属格不会变成 Диск3а），西文词拼接要补空格（GPU2 VRAM Use）。`test/多设备标签回归`（365 项）覆盖 9 种语言，改这段逻辑必须跑它。
- 设置页「监控项显示」的两个标签各自缓存一份列表视图（`src/UI/Settings/MonitorPage.cs` 的 `_container` / `_containerBar`，旧 `_container` 保留给回归反射）。切换 `SwitchTab` 只保存当前标签、刷新签名、切换面板可见性，不再每次 `ReloadList` 销毁重建；首次进入或 `ComputeViewSignature` 发现该标签显示的字段/顺序变化时才重建目标视图。两个标签的输入控件分别对应原生模式字段，`MonitorItemRow.SyncToConfig` 必须按 `_isTaskbarMode` 只回写本标签的字段（主界面：名称/主面板单位/`VisibleInPanel`；任务栏：简称/任务栏单位/`VisibleInTaskbar`），否则缓存后隐藏的旧输入框会覆盖另一标签刚改的值。改这段必须跑 `test/监控项缓存回归`。
- 多设备项在设置页的落点：`MonitorPage` 的任务栏分支直接排除全部多设备键（任务栏设计上不显示它们），`ThresholdPage` 只列出「用户真勾选了这台设备」的项（`MultiDeviceKeys.IsDeviceItemEnabled`）。**取值层**也要拦：`HardwareValueProvider.GetValue` 的 default 分支入口用 `IsDeviceItemEnabled` 返回 null 并清掉 `_lastValidMap`——网页端按「有没有值」判断是否显示，不拦的话勾了 DISK2 之后未勾选的 DISK3 也会冒出来。
- 网页卡片网格与折线只有一处配置：`WebUiConfig` 的 `AutoFit`/`GridCols`/`GridRows`/`CardSpans`/`ChartMetrics`/`ChartPoints`，清洗在 `Normalize()`（行列 0..8，跨度必须是 `1x1`..`4x4`，非法项直接丢弃；每卡最多 6 条曲线，**空列表要保留**——它表示「这张卡不画曲线」，与「没配置」不同）。网页侧网格由 `applyGrid()` 写 `--grid-cols/--grid-rows/--card-h` 并打 `html[data-grid='fit'|'fit-scroll'|'manual']`，多线由 `buildChartSvgMulti` 每系列**各自归一化**（量纲不同，共用 y 轴会把小量纲压平）。改这两段 CSS/JS 时**不要压掉窄屏的两条 @media 查询**（`max-width:600px` 上下堆叠、`orientation:landscape and max-height:520px` 双列），否则手机端大号数值会被卡片右边缘裁掉。
- 网页端整页响应必须带 `Cache-Control: no-store`（`WebSessionManager.SendHttpResponse`）：否则页面改版后浏览器仍拿旧 HTML（旧的 `:root` 默认色与旧 JS），用户会看到「改了没生效」。网页圆环尺寸用 CSS 变量 `--ring-size`（`applyGrid` 在 fit 模式按行高/列宽算出并写入；非 fit 模式移除）。**autoGrid 的两个下限不能随手调小**：`GRID_FIT_COL_FLOOR = 260`、`GRID_FIT_ROW_FLOOR = 180`（低于此圆环与明细会被裁切）；候选列数枚举 1..8，行数 `min(8, ceil(cells/cols) + dashRows)`，打分 `min(cellW/420, cellH/300)` 取最大，都装不下返回 `data-grid='fit-scroll'`。**必须有 hysteresis**：上一次自动选择的 cols/rows 如果现在还装得下（`pCap >= cells && pCellW >= 260 && pCellH >= 180`）就沿用，否则 `/api/snapshot` 卡片数在 7/8 间抖动（CPU.Load 偶发缺失）会让网格每帧重排、卡片忽大忽小。fit 模式 (`html[data-grid='fit']`) 下 `.detail-list .d-lbl` 必须 `white-space: nowrap`，否则窄卡里标签被挤成 3 行。
- 网页颜色迁移：`WebUiConfig.MigrateLegacyDefaults()` 在 `Settings.Load()` 的 `WebUi == null` 分支之后调用，把老配置残留的旧默认色 `#09090b`→`#000000`、`#71717a`→`#a1a1aa`（`TextSub`）。**手挑的其他颜色不动**；网页侧 `pick()` 也把 `LEGACY_DEFAULTS` 视为「没改过」以便跟随桌面主题。
- 任务栏自定义颜色现在是浅/深两套：`src/Core/TaskbarCustomColors.cs` 的 `Resolve(cfg)` 按 `UseDarkScheme` 取那套，旧的 `TaskbarColorLabel/Safe/Warn/Crit/Bg` 就是浅色那套（保证老配置不变），深色那套是 `...Dark` 后缀字段。设置页的「预览另一套」只写 `[JsonIgnore] TaskbarPreviewOtherScheme` 并即时刷新任务栏（`TaskbarForm.RefreshThemeNow()`），**保存或关闭设置页时必须复位**，不要把它落库。

- 睡眠唤醒后的行为由两处纯类决定（2026-12-14 新增，修 WER `AppHangXProcB1`）：`src/UI/Helpers/PowerResumeMonitor.cs` 的静态状态机与 `src/UI/Helpers/UiThreadWatchdog.cs` 的看门狗。
  **基线**是 HardCooldown 4s（零跨进程调用）→ SoftCooldown 10s（每秒最多一次 `ProbeDue` 放行的 tick）→ SlowMode 60s（Tick 降到 1s 一次）→ Running，硬上限 `CooldownMaxMs=30000` 无条件回 Running；关键唤醒 `PBT_APMRESUMECRITICAL` 各边界 +5s；用户输入唤醒 `PBT_APMRESUMESUSPEND` 把软期缩到 5s。同一次唤醒的重复广播（WndProc 与 `SystemEvents.PowerModeChanged` 两条路）只刷新 `ResumeTick` 不重复 `ResumeEpoch`（2s 去重窗口）。
  电源广播**必须挂在 `MainForm` 的 WndProc**（`WM_POWERBROADCAST=0x0218`）：LegacySqueeze 下 `TaskbarForm` 被 `SetParent` 成 WS_CHILD 子窗口，收不到广播。`OnBroadcast` 里只写 Interlocked 字段，**绝不做窗口调用或 I/O**（系统同步广播）。`SystemEvents.PowerModeChanged` 回调跑在专用隐藏窗口线程上，只写静态字段、绝不碰控件。
  `TaskbarForm.Tick()` 开头必须按序：写 `UiThreadWatchdog.LastTickStamp` → `PowerResumeMonitor.Evaluate(now)` 早退（Hard 只 `Invalidate()` 重画旧帧、Soft 看 `ProbeDue`、SlowMode 限 1s 一次）→ `UiThreadWatchdog.ThrottleMs` 节流 → `ResumeEpoch` 变化时跑 `RunResumeRecovery()`。**不要 `_timer.Stop()` / 不要改 `_timer.Interval`**：停了没人恢复、改了会和 `ApplyRefreshRate` 打架。
  恢复流程 `RunResumeRecovery()` 的 10 步顺序不能调：`WaitShellReady`（Shell_TrayWnd 存在且宽>0、高>=24、DPI>0）→ `FindHandles` → `ResetSqueezeState` → `AttachToTaskbar` → `UpdateTaskbarRect` → `ReloadLayout`（必须重建 HorizontalLayout 以重读 DPI）→ 宽度护栏 `TaskbarPanelWidth.IsSane` → `UpdatePlacement` → `EnsureVisible(force:true)` → `ReloadMode`。任一步异常只记 `UiWidthLog.Note("[RESUME] stepN ...")` 并把 `_handledResumeEpoch` 回退重跑，**绝不外抛**（会走 `Program.LogCrash` → 弹窗 → 把 explorer 按死）。
  重活条件化延后：`WM_RBUTTONUP` 的 `ShowContextMenu()` 与 `WM_LBUTTONDBLCLK` 的 `HandleDoubleClick()` 只在 `PowerResumeMonitor.ShouldDeferHeavyUi || UiThreadWatchdog.IsDegraded` 时改 `BeginInvoke`，**常规路径必须保持同步**（现有注释：晚一拍会让菜单在鼠标捕获转移后才出现）。`EnsureEnabled()` 永远同步。
  `TaskbarZOrderGuard.EnsureVisible` 冷静期早退（`force` 除外）、SlowMode 限流 1s；`MainFormBizHelper.TopMostTick` 冷静期整轮跳过；`Program.LogCrash` 在冷静期/降级期只写日志不弹 `MessageBox`；`TaskbarForm` 的 `Environment.TickCount` 已换 `TickCount64`（原写法每 24.8 天在 `int.MinValue` 抛 `OverflowException`）。`TaskbarStrategyWin10` 的 `MoveWindow(..., bRepaint)` 全部改 `false`（让 explorer 自己重绘，不在我们调用栈里同步重绘它）。
  `UiThreadWatchdog` 必须用 `System.Threading.Timer`（线程池）——WinForms Timer 跑在被监视的 UI 线程上，UI 卡死它也不跑。判定：`runDelta>CriticalMs(10000)` 强制降级；`runDelta>DegradeMs(3000)` 连续 `DegradeStrikes(2)` 次降级（`ThrottleMs=2000`）；`runDelta>WarnMs(1000)` 只写日志；连续 `RecoverProbes(10)` 次正常解除。`wallDelta>5000 && runDelta<500` 判系统睡眠（广播可能丢）并补发 `OnBroadcast(PBT_APMRESUMEAUTOMATIC)`。改阈值要同步改 `test/电源唤醒回归`（99 项，常量全部钉住）。

- 网页端圆环比例由 `pct` 直接驱动（`.ring-svg` **不要**再写 `rotate(-90deg)`，SVG path 本身就是 12 点顺时针）；`<path>` 带 `pathLength='100'`，`stroke-dasharray` 写 `pct 100`；0%/100% 用 `butt` 线帽避免圆点残留。
  网页历史折线按**时间窗口**裁剪：`WebUiConfig.ChartWindowMinutes`（默认 5，Normalize 夹 1..120）只画 `[now - 窗口, now]` 内的点，`ChartPoints` 降级为「采样点上限」保护；`chartHistory` 存 `{t,v}`，图例/卡片标注「最近 N 分钟」。深色默认背景为纯黑 `#000000`（`WebUiConfig.Bg`、`WebThemePalette.Palette.Bg`、`WebPageContent` 的 `:root`/`UI_DEFAULTS` 三处必须一致），次要文字 `#a1a1aa`（纯黑上对比度 8.19:1，旧的 `#71717a` 只有 4.35:1 不达标）。
