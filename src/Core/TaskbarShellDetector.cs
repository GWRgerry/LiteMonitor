using System;
using Microsoft.Win32;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏布局类型。
    /// </summary>
    public enum TaskbarLayoutKind
    {
        /// <summary>Win10 式「挤占任务列表」布局（含 ExplorerPatcher/StartAllBack 改造过的 Win11）：面板挂到 ReBarWindow32 下。</summary>
        LegacySqueeze = 0,

        /// <summary>原生 Win11（XAML 任务栏）：不能用子窗口挂载，只能作为置顶浮层压在任务栏上。</summary>
        NativeWin11 = 1
    }

    /// <summary>
    /// 任务栏 shell 结构判定（纯函数，不碰 WinForms/PInvoke，便于回归测试）。
    ///
    /// 背景（2026-12-11 实测结论，两种状态都测过）：
    /// 只按窗口结构判断是不可靠的。原生 Win11 任务栏下，Shell_TrayWnd 里**同样存在**
    /// ReBarWindow32 → MSTaskSwWClass 这条链（ExplorerPatcher 注入后两种状态窗口树一模一样），
    /// 于是「探测到 ReBar 里的任务列表就按 Win10 处理」会把原生 Win11 误判成挤占式：
    /// 面板被 SetParent 到 ReBar 下面挤压任务列表，而原生 Win11 的任务栏是 XAML 合成的
    /// （Windows.UI.Composition.DesktopWindowContentBridge 覆盖整条任务栏），
    /// 面板作为它的兄弟子窗口被完全遮住 —— 表现为「任务栏小窗彻底不显示」，主面板不受影响。
    ///
    /// 因此判定顺序改为：
    /// 1) Win10 系统（build<22000）自身就是 Win10 式任务栏；
    /// 2) 装了 ExplorerPatcher 时，以它的 OldTaskbar 设置为准（见下方取值说明，已按 EP 源码校正）；
    /// 3) 没装 EP 或配置缺失/无效时才退回窗口结构 + 版本号兜底。
    /// </summary>
    public static class TaskbarShellDetector
    {
        /// <summary>ExplorerPatcher 配置注册表路径。</summary>
        public const string EP_REGISTRY_KEY = @"Software\ExplorerPatcher";

        /// <summary>EP 设置 0：Windows 11 (default)，原生 XAML 任务栏。</summary>
        public const int EP_STYLE_WIN11_DEFAULT = 0;

        /// <summary>EP 设置 1：Windows 10（库存 Win10 任务栏，只在 build 26002 以前可用）。</summary>
        public const int EP_STYLE_WIN10 = 1;

        /// <summary>EP 设置 2：Windows 10 (ExplorerPatcher)，EP 自己的 Win10 式任务栏（可挂子窗口）。</summary>
        public const int EP_STYLE_WIN10_EXPLORERPATCHER = 2;

        /// <summary>
        /// EP 的 IsStockWindows10TaskbarAvailable() 边界：x64 上 build 小于 26002 才提供库存 Win10 任务栏。
        /// build>=26002 时 EP 的 AdjustTaskbarStyleValue 会把残留的 OldTaskbar=1 归一化成 0（原生 Win11）。
        /// </summary>
        public const int EP_STOCK_WIN10_TASKBAR_LAST_BUILD = 26001;

        /// <summary>
        /// 解析任务栏布局类型。
        /// </summary>
        /// <param name="hasReBarWithTaskList">
        /// Shell_TrayWnd → ReBarWindow32 → MSTaskSwWClass/MSTaskListWClass 这条链是否存在。
        /// 注意：原生 Win11 也可能存在，单靠它不足以判定，必须结合 <paramref name="epOldTaskbar"/>。
        /// </param>
        /// <param name="osBuild">系统 build 号，仅在结构探测失败时兜底。</param>
        /// <param name="epInstalled">是否装了 ExplorerPatcher（注册表键存在）。</param>
        /// <param name="epOldTaskbar">EP 的 OldTaskbar 值；未配置或读不到时传 null。</param>
        public static TaskbarLayoutKind ResolveLayoutKind(bool hasReBarWithTaskList, int osBuild,
            bool epInstalled, int? epOldTaskbar)
        {
            // 1) Win10 系统自身（含少量 Win10 风格 shell）：直接按 Win10 式处理。
            if (osBuild < 22000) return TaskbarLayoutKind.LegacySqueeze;

            // 2) EP 装了且写了合法任务栏样式：以它的设置为准。
            //    0 = Windows 11 (default) → 原生 XAML 浮层；
            //    2 = Windows 10 (ExplorerPatcher) → EP 自己的 Win10 式任务栏，应挂 ReBar；
            //    1 = Windows 10（库存 Win10 任务栏）→ build<26002 是 Win10 式；
            //        build>=26002 时 EP 自己会把 1 当成 0（stock 任务栏不可用），按原生 Win11。
            if (epInstalled && epOldTaskbar.HasValue)
            {
                switch (epOldTaskbar.Value)
                {
                    case EP_STYLE_WIN10_EXPLORERPATCHER:
                        return TaskbarLayoutKind.LegacySqueeze;
                    case EP_STYLE_WIN10:
                        return osBuild <= EP_STOCK_WIN10_TASKBAR_LAST_BUILD
                            ? TaskbarLayoutKind.LegacySqueeze
                            : TaskbarLayoutKind.NativeWin11;
                    case EP_STYLE_WIN11_DEFAULT:
                        return TaskbarLayoutKind.NativeWin11;
                    // 其它未知值视为配置无效，继续走下面的结构/版本兜底。
                }
            }

            // 3) 没装 EP 或旧设置无效：结构优先（被其它工具改造过的 Win11），版本号兜底。
            if (hasReBarWithTaskList) return TaskbarLayoutKind.LegacySqueeze;
            return TaskbarLayoutKind.NativeWin11;
        }

        /// <summary>
        /// 兼容旧调用：是否使用 Win10 式「挤占任务列表」布局。
        /// </summary>
        public static bool UseLegacySqueezeLayout(bool hasReBarWithTaskList, int osBuild)
        {
            return ResolveLayoutKind(hasReBarWithTaskList, osBuild, false, null) == TaskbarLayoutKind.LegacySqueeze;
        }

        /// <summary>
        /// 读取 ExplorerPatcher 的任务栏设置。没装 EP 时返回 (false, null)。
        /// 读取失败绝不抛异常：注册表缺失/无权限都按「未安装」处理。
        /// </summary>
        public static (bool installed, int? oldTaskbar) ReadExplorerPatcherSetting()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(EP_REGISTRY_KEY, writable: false);
                if (key == null) return (false, null);

                object? val = key.GetValue("OldTaskbar");
                if (val is int i) return (true, i);
                return (true, null);
            }
            catch
            {
                return (false, null);
            }
        }
    }
}
