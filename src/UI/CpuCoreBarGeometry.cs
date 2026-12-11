using System;
using System.Collections.Generic;
using System.Drawing;

namespace LiteMonitor
{
    /// <summary>
    /// 单根核心条带的矩形与状态（0 = 正常，1 = 警告，2 = 危险）
    /// </summary>
    public readonly struct CoreBar
    {
        public readonly int X;
        public readonly int Y;
        public readonly int W;
        public readonly int H;
        public readonly int State;

        public CoreBar(int x, int y, int w, int h, int state)
        {
            X = x; Y = y; W = w; H = h; State = state;
        }
    }

    /// <summary>
    /// 每核心占用条带的纯几何计算（不依赖 GDI 与硬件，便于回归测试）
    /// </summary>
    public static class CpuCoreBarGeometry
    {
        // 合成列的 Key（不写入 MonitorItems，只在内存中构造）
        public const string MetricKey = "CPU.Cores";

        // 单根条带的最大总宽度（像素，未缩放）
        public const int MaxBandWidthPx = 160;

        // 基准条宽 / 条间距 / 左右内边距（像素，未缩放）
        public const int BarWidthPx = 3;
        public const int BarGapPx = 1;
        public const int PadPx = 2;

        // 条带列的锚点：条带插在 CPU 占用列之前（即面板最左），而不是其后
        public const string AnchorKey = "CPU.Load";

        /// <summary>
        /// 解析条带列应插入的索引：插在锚点列（CPU 占用）之前，让条带紧贴 CPU、位于面板最左侧。
        /// 找不到锚点列时退回 0（面板最左）。只依赖列键，不依赖 Column/MetricItem，便于回归测试。
        /// </summary>
        public static int ResolveInsertIndex(IReadOnlyList<string?>? columnTopKeys,
            IReadOnlyList<string?>? columnBottomKeys, string anchorKey = AnchorKey)
        {
            if (columnTopKeys == null || columnBottomKeys == null) return 0;

            int count = Math.Min(columnTopKeys.Count, columnBottomKeys.Count);
            for (int i = 0; i < count; i++)
            {
                if (columnTopKeys[i] == anchorKey || columnBottomKeys[i] == anchorKey) return i;
            }
            return 0;
        }

        /// <summary>
        /// 计算整条条带需要的宽度（供布局测量列宽使用）。
        /// 与 <see cref="Build"/> 共用同一套收缩规则，保证测得的宽度一定装得下所有条带。
        /// </summary>
        public static int GetBandWidth(int coreCount, float dpiScale)
        {
            if (coreCount <= 0) return 0;
            if (dpiScale <= 0f) dpiScale = 1f;

            int maxWidth = Math.Max(1, (int)Math.Round(MaxBandWidthPx * dpiScale));
            ResolveMetrics(coreCount, dpiScale, maxWidth, out int barW, out int gap, out int pad);
            int fit = FitCount(coreCount, barW, gap, pad, maxWidth);
            return TotalWidth(fit, barW, gap, pad);
        }

        /// <summary>
        /// 把任务栏列矩形换算成条带绘制区域：只裁高度（底部让出 1px），宽度原样交给 <see cref="Build"/>，
        /// 由它统一扣除左右内边距。宽度在这里不能再收一次，否则可用区会偏窄、条宽被压小甚至画不出条。
        /// </summary>
        public static Rectangle GetDrawArea(Rectangle columnBounds, float dpiScale)
        {
            if (dpiScale <= 0f) dpiScale = 1f;

            int height = columnBounds.Height;
            if (height > 2) height -= 1;
            if (height < 1) height = columnBounds.Height;

            return new Rectangle(columnBounds.X, columnBounds.Y, columnBounds.Width, height);
        }

        /// <summary>
        /// 渲染层等价入口：任务栏列矩形 → 条带数组。绘制代码只负责取色与画，不再自己换算区域。
        /// </summary>
        public static CoreBar[] BuildForColumn(float[]? loads, Rectangle columnBounds, float dpiScale,
            Func<float, int> stateOf)
        {
            if (loads == null || loads.Length == 0) return Array.Empty<CoreBar>();
            return Build(loads, GetDrawArea(columnBounds, dpiScale), dpiScale, stateOf);
        }

        /// <summary>
        /// 生成每根条带的矩形。loads 为 null 或空时返回空数组。
        /// 条带自底部向上生长，百分比按 0-100 截断；有负载但不足 1px 时至少 1px。
        /// </summary>
        public static CoreBar[] Build(float[]? loads, Rectangle area, float dpiScale, Func<float, int> stateOf)
        {
            if (loads == null || loads.Length == 0) return Array.Empty<CoreBar>();
            if (area.Width <= 0 || area.Height <= 0) return Array.Empty<CoreBar>();
            if (dpiScale <= 0f) dpiScale = 1f;
            if (stateOf == null) stateOf = _ => 0;

            int count = loads.Length;
            ResolveMetrics(count, dpiScale, area.Width, out int barW, out int gap, out int pad);

            // 核心数过多、宽度实在放不下时只画放得下的前若干根，绝不画出列宽之外
            int fit = FitCount(count, barW, gap, pad, area.Width);
            if (fit <= 0) return Array.Empty<CoreBar>();

            int pitch = barW + gap;
            var result = new CoreBar[fit];
            for (int i = 0; i < fit; i++)
            {
                float pct = loads[i];
                if (float.IsNaN(pct) || pct < 0f) pct = 0f;
                if (pct > 100f) pct = 100f;

                int h = (int)Math.Round(area.Height * (pct / 100f));
                if (h < 1 && pct > 0.5f) h = 1;
                if (h > area.Height) h = area.Height;

                int x = area.X + pad + i * pitch;
                int y = area.Bottom - h;
                result[i] = new CoreBar(x, y, barW, h, stateOf(pct));
            }
            return result;
        }

        /// <summary>
        /// 条宽 / 间距 / 内边距（设备像素）。核心多时先压条宽，再收间距，直到不超过 maxWidth。
        /// </summary>
        private static void ResolveMetrics(int coreCount, float dpiScale, int maxWidth,
            out int barW, out int gap, out int pad)
        {
            int rawW = BarWidthPx;
            if (coreCount > 32) rawW = 2;
            if (coreCount > 64) rawW = 1;

            barW = Math.Max(1, (int)Math.Round(rawW * dpiScale));
            gap = Math.Max(1, (int)Math.Round(BarGapPx * dpiScale));
            pad = Math.Max(1, (int)Math.Round(PadPx * dpiScale));

            while (barW > 1 && TotalWidth(coreCount, barW, gap, pad) > maxWidth) barW--;
            while (gap > 0 && TotalWidth(coreCount, barW, gap, pad) > maxWidth) gap--;
        }

        /// <summary>n 根条带占用的总宽度（含左右内边距）</summary>
        private static int TotalWidth(int n, int barW, int gap, int pad)
        {
            if (n <= 0) return 0;
            return pad * 2 + n * barW + (n - 1) * gap;
        }

        /// <summary>在 maxWidth 内最多能画几根条带</summary>
        private static int FitCount(int coreCount, int barW, int gap, int pad, int maxWidth)
        {
            if (coreCount <= 0 || barW <= 0) return 0;
            int avail = maxWidth - pad * 2;
            if (avail < barW) return 0;

            int fit = (avail + gap) / (barW + gap);
            if (fit < 1) fit = 1;
            return fit > coreCount ? coreCount : fit;
        }
    }
}
