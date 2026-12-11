using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace LiteMonitor
{
    /// <summary>
    /// 「每核心 CPU 占用条带」的共用绘制器：任务栏横向面板与桌面竖版主面板都走这里。
    ///
    /// 只画负载彩条本身——不画轨道底色、不填背景（任务栏的透明键区域必须保持镂空）。
    /// 几何全部由 <see cref="CpuCoreBarGeometry"/> 决定，颜色由调用方传入：
    /// 任务栏用系统明暗/自定义色，主面板用主题色，保证两端观感与各自上下文一致。
    ///
    /// 渐变模式（<see cref="CpuCoreGradient"/>）下按绘制区高度缓存一张 1px 宽的竖直色带，
    /// 每根柱子只截取自身负载那一段，避免逐柱创建渐变刷。
    /// </summary>
    public static class CpuCoreBarPainter
    {
        private static bool _gradEnabled = true;
        private static GradientStop[] _gradStops = CpuCoreGradient.Parse(CpuCoreGradient.DefaultStops);
        private static Bitmap? _gradBitmap = null;
        private static int _gradBitmapHeight = 0;
        private static string _gradKey = "";
        private static string _gradBuiltKey = "";

        /// <summary>
        /// 刷新渐变配置（开关 + 颜色点）。颜色点变化即作废位图缓存。
        /// 设置页改颜色点后可只调这里，不必重建字体等重活。
        /// </summary>
        public static void ReloadGradient(bool enabled, IEnumerable<string>? stops)
        {
            _gradEnabled = enabled;
            _gradStops = CpuCoreGradient.Normalize(stops);
            _gradKey = BuildSignature(_gradStops);
        }

        /// <summary>
        /// 在 <paramref name="area"/> 内画一组条带（底部对齐、自下向上生长）。
        /// <paramref name="stateColor"/> 在非渐变模式下提供每根柱子的颜色。
        /// </summary>
        public static void Draw(Graphics g, float[]? loads, Rectangle area, float dpiScale,
            Func<float, int> stateOf, Func<int, Color> stateColor)
        {
            if (loads == null || loads.Length == 0) return;
            if (area.Width <= 0 || area.Height <= 0) return;
            if (dpiScale <= 0f) dpiScale = 1f;

            var bars = CpuCoreBarGeometry.Build(loads, area, dpiScale, stateOf);
            if (bars.Length == 0) return;

            Bitmap? rainbow = _gradEnabled ? EnsureGradientBitmap(area.Height) : null;

            foreach (var bar in bars)
            {
                if (bar.H <= 0) continue;

                if (rainbow != null)
                {
                    // 色带顶部＝100%、底部＝0%；柱子底部对齐绘制区底部，
                    // 所以源区域从色带底部往上取 bar.H，短柱自然只露出冷色的低百分比段。
                    int srcH = bar.H > rainbow.Height ? rainbow.Height : bar.H;
                    g.DrawImage(rainbow,
                        new Rectangle(bar.X, bar.Y, bar.W, bar.H),
                        new Rectangle(0, rainbow.Height - srcH, 1, srcH),
                        GraphicsUnit.Pixel);
                    continue;
                }

                Color c = stateColor != null ? stateColor(bar.State) : Color.LimeGreen;
                using (var brush = new SolidBrush(c))
                {
                    g.FillRectangle(brush, bar.X, bar.Y, bar.W, bar.H);
                }
            }
        }

        /// <summary>
        /// 生成并缓存 1px 宽的竖直渐变色带位图（高度＝绘制区高度）。
        /// 色点顺序、数量、颜色任一变化或高度变化都重建；条带是纯竖直渐变，1px 宽足够。
        /// </summary>
        private static Bitmap? EnsureGradientBitmap(int height)
        {
            if (height <= 0) return null;

            string key = height.ToString() + "|" + _gradKey;
            if (_gradBitmap != null && _gradBitmapHeight == height && _gradBuiltKey == key)
                return _gradBitmap;

            try
            {
                var bmp = new Bitmap(1, height);
                using (var gg = Graphics.FromImage(bmp))
                {
                    var positions = CpuCoreGradient.BuildBlendPositions(_gradStops, true);
                    var colors = CpuCoreGradient.BuildBlendColors(_gradStops, true);

                    if (positions.Length <= 1)
                    {
                        // 单色点：整条纯色
                        using (var b = new SolidBrush(Color.FromArgb(colors[0] >> 16, (colors[0] >> 8) & 0xFF, colors[0] & 0xFF)))
                            gg.FillRectangle(b, 0, 0, 1, height);
                    }
                    else
                    {
                        var blend = new System.Drawing.Drawing2D.ColorBlend(positions.Length) { Positions = positions, Colors = ToColorArray(colors) };
                        using (var lb = new System.Drawing.Drawing2D.LinearGradientBrush(
                            new Point(0, 0), new Point(0, height), Color.Black, Color.White))
                        {
                            lb.InterpolationColors = blend;
                            gg.FillRectangle(lb, 0, 0, 1, height);
                        }
                    }
                }

                _gradBitmap?.Dispose();
                _gradBitmap = bmp;
                _gradBitmapHeight = height;
                _gradBuiltKey = key;
                return _gradBitmap;
            }
            catch
            {
                _gradBitmap?.Dispose();
                _gradBitmap = null;
                _gradBitmapHeight = 0;
                _gradBuiltKey = "";
                return null;
            }
        }

        private static string BuildSignature(GradientStop[] stops)
        {
            if (stops == null || stops.Length == 0) return "0";
            var sb = new System.Text.StringBuilder(stops.Length * 10);
            foreach (var s in stops)
            {
                sb.Append(s.Position.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(':');
                sb.Append(s.Hex);
                sb.Append(';');
            }
            return sb.ToString();
        }

        private static Color[] ToColorArray(int[] rgb)
        {
            var arr = new Color[rgb.Length];
            for (int i = 0; i < rgb.Length; i++)
            {
                int v = rgb[i];
                arr[i] = Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
            }
            return arr;
        }
    }
}
