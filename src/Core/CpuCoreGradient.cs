using System;
using System.Collections.Generic;
using System.Globalization;

namespace LiteMonitor
{
    /// <summary>
    /// 色带上的一个颜色关键点：Position 为 0..100（占用百分比），颜色为 RGB。
    /// 纯数据 + 纯函数，便于回归测试，不依赖 GDI。
    /// </summary>
    public readonly struct GradientStop
    {
        public readonly float Position;
        public readonly int R;
        public readonly int G;
        public readonly int B;

        public GradientStop(float position, int r, int g, int b)
        {
            Position = CpuCoreGradient.ClampPosition(position);
            R = Clamp255(r);
            G = Clamp255(g);
            B = Clamp255(b);
        }

        private static int Clamp255(int v) => v < 0 ? 0 : (v > 255 ? 255 : v);

        public string Hex => "#" + R.ToString("X2", CultureInfo.InvariantCulture)
                                  + G.ToString("X2", CultureInfo.InvariantCulture)
                                  + B.ToString("X2", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 每核心条带渐变：颜色关键点的解析 / 规范化 / 取值。
    /// 语义：整个绘制区高度等于 100%，柱子只从底部截取自己负载对应的那一段，
    /// 所以低负载的柱子自然偏冷色，满负载的柱顶才是 100% 那一档颜色。
    /// 设置值格式为 "百分比:#rrggbb" 的字符串列表，兼容旧配置（缺键即默认 4 档）。
    /// </summary>
    public static class CpuCoreGradient
    {
        /// <summary>颜色点数量上限（防止极端配置拖慢绘制）。</summary>
        public const int MaxStops = 16;

        public const float MinPosition = 0f;
        public const float MaxPosition = 100f;

        /// <summary>默认 4 档：0% 蓝 / 33% 绿 / 67% 黄 / 100% 红。</summary>
        public static readonly string[] DefaultStops = { "0:#3B82F6", "33:#22C55E", "67:#EAB308", "100:#EF4444" };

        public static List<string> CreateDefault() => new List<string>(DefaultStops);

        public static float ClampPosition(float p)
        {
            if (float.IsNaN(p)) return MinPosition;
            if (p < MinPosition) return MinPosition;
            if (p > MaxPosition) return MaxPosition;
            return p;
        }

        /// <summary>
        /// 解析设置值：跳过非法项，超出范围的百分比夹到 0..100。
        /// 返回的顺序保持不变（不排序），便于设置页按用户顺序编辑。
        /// </summary>
        public static GradientStop[] Parse(IEnumerable<string>? raw)
        {
            var list = new List<GradientStop>();
            if (raw != null)
            {
                foreach (var entry in raw)
                {
                    if (TryParseStop(entry, out var stop)) list.Add(stop);
                }
            }
            return list.ToArray();
        }

        /// <summary>
        /// 规范化：解析 → 排序 → 同位置去重 → 截断到上限 → 空则回退默认。
        /// 渲染与预览都用它，保证乱序输入也按百分比从小到大上色。
        /// </summary>
        public static GradientStop[] Normalize(IEnumerable<string>? raw)
        {
            var stops = Parse(raw);
            if (stops.Length == 0) stops = Parse(DefaultStops);

            Array.Sort(stops, (a, b) => a.Position.CompareTo(b.Position));

            var deduped = new List<GradientStop>(stops.Length);
            foreach (var s in stops)
            {
                if (deduped.Count > 0 && Math.Abs(deduped[deduped.Count - 1].Position - s.Position) < 0.001f)
                    continue; // 同位置只保留先出现的一个
                deduped.Add(s);
            }

            if (deduped.Count > MaxStops) deduped.RemoveRange(MaxStops, deduped.Count - MaxStops);
            return deduped.ToArray();
        }

        /// <summary>把颜色点写回设置值：位置取整（0..100），颜色用 #RRGGBB。</summary>
        public static List<string> ToSettings(IEnumerable<GradientStop> stops)
        {
            var list = new List<string>();
            if (stops == null) return list;
            foreach (var s in stops)
            {
                int pct = (int)Math.Round(ClampPosition(s.Position));
                list.Add(pct.ToString(CultureInfo.InvariantCulture) + ":" + s.Hex);
            }
            return list;
        }

        /// <summary>取 pct（0..100）处的颜色，超出两端时取端点颜色。</summary>
        public static GradientStop Interpolate(GradientStop[] stops, float pct)
        {
            if (stops == null || stops.Length == 0) stops = Parse(DefaultStops);
            if (stops.Length == 1) return new GradientStop(pct, stops[0].R, stops[0].G, stops[0].B);

            float p = ClampPosition(pct);
            if (p <= stops[0].Position) return new GradientStop(p, stops[0].R, stops[0].G, stops[0].B);

            for (int i = 1; i < stops.Length; i++)
            {
                var hi = stops[i];
                if (p > hi.Position) continue;

                var lo = stops[i - 1];
                float span = hi.Position - lo.Position;
                float t = span <= 0.0001f ? 0f : (p - lo.Position) / span;
                return new GradientStop(p,
                    Lerp(lo.R, hi.R, t),
                    Lerp(lo.G, hi.G, t),
                    Lerp(lo.B, hi.B, t));
            }

            var last = stops[stops.Length - 1];
            return new GradientStop(p, last.R, last.G, last.B);
        }

        /// <summary>
        /// 竖直色带的混合位置：GDI+ 的竖直渐变从上到下，位置 0 在顶部，
        /// 而百分比 100 也在顶部，所以位置 = 1 - pct/100（升序）。
        /// 端点强制补 0 / 1，保证 GDI+ 接受。
        /// </summary>
        public static float[] BuildBlendPositions(GradientStop[] stops, bool vertical)
        {
            var normalized = stops == null || stops.Length == 0 ? Parse(DefaultStops) : stops;
            int n = normalized.Length;
            var positions = new float[n];

            for (int i = 0; i < n; i++)
            {
                var s = vertical ? normalized[n - 1 - i] : normalized[i];
                positions[i] = vertical ? 1f - s.Position / MaxPosition : s.Position / MaxPosition;
            }

            if (n == 1)
            {
                // 单色点：整条纯色，位置无意义，统一返回 0 便于调用方判断
                positions[0] = 0f;
                return positions;
            }

            positions[0] = 0f;
            positions[n - 1] = 1f;
            return positions;
        }

        /// <summary>
        /// 与 <see cref="BuildBlendPositions"/> 同序的颜色（0..255），供 GDI+ ColorBlend 使用。
        /// </summary>
        public static int[] BuildBlendColors(GradientStop[] stops, bool vertical)
        {
            var normalized = stops == null || stops.Length == 0 ? Parse(DefaultStops) : stops;
            int n = normalized.Length;
            var colors = new int[n];

            for (int i = 0; i < n; i++)
            {
                var s = vertical ? normalized[n - 1 - i] : normalized[i];
                colors[i] = (s.R << 16) | (s.G << 8) | s.B;
            }
            return colors;
        }

        private static int Lerp(int a, int b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            int v = (int)Math.Round(a + (b - a) * t);
            return v < 0 ? 0 : (v > 255 ? 255 : v);
        }

        /// <summary>解析 "50:#FF0000" 形式；颜色也接受不带 # 的写法。</summary>
        public static bool TryParseStop(string? entry, out GradientStop stop)
        {
            stop = default;
            if (string.IsNullOrWhiteSpace(entry)) return false;

            string text = entry.Trim();
            int colon = text.IndexOf(':');
            if (colon <= 0 || colon >= text.Length - 1) return false;

            string posText = text.Substring(0, colon).Trim();
            string hexText = text.Substring(colon + 1).Trim();

            if (!float.TryParse(posText, NumberStyles.Float, CultureInfo.InvariantCulture, out float pos))
                return false;
            if (!TryParseHex(hexText, out int r, out int g, out int b)) return false;

            stop = new GradientStop(pos, r, g, b);
            return true;
        }

        public static bool TryParseHex(string? text, out int r, out int g, out int b)
        {
            r = g = b = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string hex = text.Trim();
            if (hex.StartsWith("#", StringComparison.Ordinal)) hex = hex.Substring(1);
            if (hex.Length != 6) return false;

            for (int i = 0; i < 6; i++)
            {
                if (!Uri.IsHexDigit(hex[i])) return false;
            }

            r = int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            g = int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            b = int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>把任意输入规范成 #RRGGBB；无法解析时回退到 fallback。</summary>
        public static string SanitizeHex(string? text, string fallback = "#808080")
        {
            return TryParseHex(text, out int r, out int g, out int b)
                ? "#" + r.ToString("X2", CultureInfo.InvariantCulture)
                     + g.ToString("X2", CultureInfo.InvariantCulture)
                     + b.ToString("X2", CultureInfo.InvariantCulture)
                : fallback;
        }
    }
}
