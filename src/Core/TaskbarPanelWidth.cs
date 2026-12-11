using System;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏面板宽度的护栏（纯函数，不碰 UI，便于回归测试）。
    ///
    /// 背景：HorizontalLayout.Build 的宽度下限是 pad*2（= 2），远程桌面/虚拟显示器
    /// 会话切换时桌面 DC 量不到字形，所有列都测出 0 宽，PanelWidth 就会变成 2。
    /// 旧实现把 2 直接写进 Form.Width，之后 Tick 里的「宽度突变保护」又因为
    /// jumpLimit = max(60, 2/2) = 60 而永远拒绝 446 这类正常值，形成永久死锁：
    /// 面板只有 2px 宽（不可见），位置每帧按 2px 重算，托盘矩形一微动就整体漂移。
    ///
    /// 这里把「该不该采用这次测得的宽度」抽成纯判定：
    /// 1. 测得的宽度不合理（小于最小可见宽度）→ 一律不采用，保留旧宽度；
    /// 2. 旧宽度本身就不合理 → 直接采用新宽度，让面板能从坏状态自愈；
    /// 3. 列数变化 → 宽度本来就会变，直接采用；
    /// 4. 变化幅度在阈值内 → 直接采用；
    /// 5. 变化幅度过大 → 必须连续 StableTicksRequired 个 tick 都测得同一个新宽度才采用，
    ///    既挡住单帧测量抖动，又不会永久锁死。
    /// </summary>
    public static class TaskbarPanelWidth
    {
        /// <summary>低于这个宽度的面板不可能正常显示内容，判定为测量失败。</summary>
        public const int MinSaneWidth = 16;

        /// <summary>大跳变需要连续多少个 tick 稳定才认账。</summary>
        public const int StableTicksRequired = 3;

        public enum Decision
        {
            /// <summary>采用这次测得的宽度。</summary>
            Accept,
            /// <summary>保持旧宽度（测得值不合理）。</summary>
            KeepOld,
            /// <summary>测得值可疑但可能合法，等它连续稳定若干 tick 再采用。</summary>
            WaitStable
        }

        public static bool IsSane(int width) => width >= MinSaneWidth;

        /// <summary>
        /// 判断本次测得的面板宽度是否应被采用。
        /// </summary>
        /// <param name="oldWidth">当前生效的 Form.Width。</param>
        /// <param name="newWidth">本次 Build 测得的 PanelWidth。</param>
        /// <param name="colCount">本次布局的列数。</param>
        /// <param name="lastColCount">上次布局的列数。</param>
        /// <param name="isUninitialized">是否首次布局（Bounds 为空）。</param>
        /// <param name="stableTicks">同一个 newWidth 已连续出现的 tick 数。</param>
        public static Decision Decide(
            int oldWidth, int newWidth, int colCount, int lastColCount,
            bool isUninitialized, int stableTicks)
        {
            // 1. 测得的宽度不可能正常显示：一定是测量失败（远程会话切换时桌面 DC 失效）。
            if (!IsSane(newWidth)) return Decision.KeepOld;

            // 2. 首次布局：没有可比基准，直接采用。
            if (isUninitialized) return Decision.Accept;

            // 3. 旧宽度本身是坏状态（例如已被写成 2）：允许任何合理宽度把它纠正回来。
            if (!IsSane(oldWidth)) return Decision.Accept;

            // 4. 列数变了：宽度变化是预期行为。
            if (colCount != lastColCount) return Decision.Accept;

            // 5. 变化幅度在阈值内：正常的内容长度变化。
            int jumpLimit = Math.Max(60, oldWidth / 2);
            if (Math.Abs(newWidth - oldWidth) <= jumpLimit) return Decision.Accept;

            // 6. 大跳变：要求连续稳定，避免把单帧异常宽度写进去；但绝不永久锁死。
            return stableTicks >= StableTicksRequired ? Decision.Accept : Decision.WaitStable;
        }
    }
}
