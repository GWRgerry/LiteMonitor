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
    /// 1) 装了 ExplorerPatcher 时，以它的 OldTaskbar 设置为准（0=原生 Win11，1=Win10 式，2=EP 的 Win11 式）；
    /// 2) 没装 EP 时才退回窗口结构 + 版本号兜底。
    /// </summary>
    public static class TaskbarShellDetector
    {
        /// <summary>ExplorerPatcher 配置注册表路径。</summary>
        public const string EP_REGISTRY_KEY = @"Software\ExplorerPatcher";

        /// <summary>EP 设置：使用 Win10 式任务栏。</summary>
        public const int EP_OLD_TASKBAR_WIN10 = 1;

        /// <summary>EP 设置：使用原生 Win11 任务栏。</summary>
        public const int EP_OLD_TASKBAR_NATIVE = 0;

        /// <summary>EP 设置：使用 EP 自己的 Win11 式任务栏（仍是 XAML 合成）。</summary>
        public const int EP_OLD_TASKBAR_EP_WIN11 = 2;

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
            // 1) EP 装了且明确写了任务栏样式：以它的设置为准。
            //    原生 Win11 / EP 的 Win11 都是 XAML 合成任务栏，必须走浮层；只有 1 才是 Win10 式结构。
            if (epInstalled && epOldTaskbar.HasValue)
            {
                return epOldTaskbar.Value == EP_OLD_TASKBAR_WIN10
                    ? TaskbarLayoutKind.LegacySqueeze
                    : TaskbarLayoutKind.NativeWin11;
            }

            // 2) 没装 EP：结构优先（Win10 及被其它工具改造过的 Win11），版本号兜底。
            if (hasReBarWithTaskList) return TaskbarLayoutKind.LegacySqueeze;
            return osBuild < 22000 ? TaskbarLayoutKind.LegacySqueeze : TaskbarLayoutKind.NativeWin11;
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
