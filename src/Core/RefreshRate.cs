using System;

namespace LiteMonitor
{
    /// <summary>
    /// 刷新率的统一约束。桌面端与网页端共用同一套区间，避免两边各写一份 clamp。
    /// 纯函数、无副作用，便于回归测试。
    /// </summary>
    public static class RefreshRate
    {
        /// <summary>最小刷新间隔（最高刷新率约 10Hz）。低于此值对硬件轮询没有意义，且网页端会明显耗电。</summary>
        public const int MinMs = 100;

        /// <summary>最大刷新间隔（最低刷新率约 0.1Hz）。再慢就不像实时监控了。</summary>
        public const int MaxMs = 10000;

        /// <summary>默认刷新间隔，与 Settings.RefreshMs 的默认值保持一致。</summary>
        public const int DefaultMs = 1000;

        /// <summary>把任意输入约束到 [MinMs, MaxMs]；非正数（含 0、负数、异常值）回落到默认值。</summary>
        public static int Clamp(int ms)
        {
            if (ms <= 0) return DefaultMs;
            if (ms < MinMs) return MinMs;
            if (ms > MaxMs) return MaxMs;
            return ms;
        }

        /// <summary>主面板定时器使用的间隔：主面板比网页端更吃性能，保留既有的 80ms 下限。</summary>
        public static int ForMainPanel(int ms) => Math.Max(80, Clamp(ms));

        /// <summary>任务栏面板定时器使用的间隔：保留既有的 60ms 下限。</summary>
        public static int ForTaskbar(int ms) => Math.Max(60, Clamp(ms));

        /// <summary>网页端 WebSocket 广播间隔：与设置页的刷新率保持一致，约束到统一区间。</summary>
        public static int ForWebBroadcast(int ms) => Clamp(ms);
    }
}
