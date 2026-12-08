using System;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 进度条显示规则的唯一判定点（桌面端与网页端共用）。
    ///
    /// 背景：此前 `MetricUtils.GetProgressValue` 对任何指标都会返回一个 0-100 比例，
    /// 网页端又无条件为每一行创建进度条元素，导致两类错误显示：
    ///   1. 纯文本项（电池剩余时间 / 剩余容量）没有比例语义，却被画出一条假进度；
    ///   2. 流量 / 数据量（NET.Up、DISK.Read、DATA.DayUp…）没有上限，数值 &gt; 100 时恒满条。
    ///
    /// 规则：
    ///   - Percent / Memory / Temperature / Frequency / Power / RPM / Voltage / Current / FPS：
    ///     有天然 0-100 或「相对上限」语义，画条；
    ///   - Text（MEM.Committed / MEM.Virtual / BAT.Remain / BAT.Wh 等）：
    ///     仅当 <see cref="TextMetrics.GetUsageRatio"/> 给出真实「已用 / 总量」比例时画条；
    ///   - DataSpeed / DataSize / Unknown：没有上限，不画条。
    ///
    /// 本类不依赖 WinForms，可被 test/ 下的回归工程单独编译。
    /// </summary>
    public static class BarVisibility
    {
        /// <summary>该指标是否应该显示进度条。</summary>
        public static bool ShouldDrawBar(string? key)
        {
            if (string.IsNullOrEmpty(key)) return false;

            var type = MetricUtils.GetType(key);
            switch (type)
            {
                case MetricType.Percent:
                case MetricType.Memory:
                case MetricType.Temperature:
                case MetricType.Frequency:
                case MetricType.Power:
                case MetricType.RPM:
                case MetricType.Voltage:
                case MetricType.Current:
                case MetricType.FPS:
                    return true;

                case MetricType.Text:
                    // 只有真正有「已用 / 总量」比例的文本项才画条
                    return TextMetrics.GetUsageRatio(key).HasValue;

                // DataSpeed / DataSize / Unknown：无上限，不画条
                default:
                    return false;
            }
        }

        /// <summary>
        /// 取进度条比例（0.0 - 1.0）。不画条的指标返回 false。
        /// </summary>
        public static bool TryGetBarPercent(string? key, double value, out double percent)
        {
            percent = 0.0;
            if (string.IsNullOrEmpty(key)) return false;
            if (!ShouldDrawBar(key)) return false;

            // 文本项的比例来自 TextMetrics 的真实容量比，不走数值链路
            if (MetricUtils.GetType(key) == MetricType.Text)
            {
                var ratio = TextMetrics.GetUsageRatio(key);
                if (!ratio.HasValue) return false;
                percent = Clamp01(ratio.Value);
                return true;
            }

            percent = MetricUtils.GetProgressValue(key, value);
            return true;
        }

        private static double Clamp01(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return 0.0;
            if (v < 0.0) return 0.0;
            return v > 1.0 ? 1.0 : v;
        }
    }
}
