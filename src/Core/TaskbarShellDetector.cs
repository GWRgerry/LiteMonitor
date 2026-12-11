using System;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏 shell 结构判定（纯函数，不碰 WinForms/PInvoke，便于回归测试）。
    ///
    /// 背景：系统版本号不足以决定任务栏结构。ExplorerPatcher / StartAllBack 之类工具会把
    /// Win11 的任务栏改成 Win10 样式（Shell_TrayWnd 下重新出现 ReBarWindow32 + MSTaskSwWClass），
    /// 此时 build 仍然 ≥ 22000，但「挤占任务列表腾空间」的 Win10 策略才是正确做法；
    /// 按版本号选 Win11 策略会把面板直接挂到 Shell_TrayWnd 上、靠托盘左侧算绝对坐标，
    /// 表现为面板被推到任务栏右侧且随托盘位置漂移。
    ///
    /// 因此策略选择必须以**真实 shell 结构**为准，版本号只在探测不到结构时兜底。
    /// </summary>
    public static class TaskbarShellDetector
    {
        /// <summary>
        /// 是否应使用 Win10 式「挤占任务列表」布局。
        /// </summary>
        /// <param name="hasReBarWithTaskList">
        /// Shell_TrayWnd → ReBarWindow32 → MSTaskSwWClass/MSTaskListWClass 这条链是否存在。
        /// 存在即说明任务列表被放在 ReBar 里，属于 Win10 式结构（含被改造过的 Win11）。
        /// </param>
        /// <param name="osBuild">系统 build 号，仅在结构探测失败时作为兜底。</param>
        public static bool UseLegacySqueezeLayout(bool hasReBarWithTaskList, int osBuild)
        {
            // 结构优先：只要探测到 Win10 式任务列表，就按 Win10 策略处理，与版本号无关。
            if (hasReBarWithTaskList) return true;

            // 探测不到结构时按版本号兜底：22000 之前一定是 Win10 式。
            return osBuild < 22000;
        }
    }
}
