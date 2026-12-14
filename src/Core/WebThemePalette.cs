using System;
using System.Collections.Generic;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 把桌面端当前主题（<see cref="ThemeManager.Current"/>）换算成网页端一套 CSS 变量。
    ///
    /// 只做「主题色 → 十六进制串」的纯映射，不碰 WinForms、不读文件，因此可以进回归工程直接断言。
    /// 网页端拿到 sys.theme 后，只覆盖用户没有手动改过的字段（见 WebPageContent 的 applyDesktopTheme），
    /// 用户自己调过的颜色优先级更高。
    /// </summary>
    public static class WebThemePalette
    {
        /// <summary>网页端会用到的一组颜色，键名与前端 CSS 变量一一对应。</summary>
        public sealed class Palette
        {
            // 深色分支默认值必须与 WebUiConfig 保持一致（#000000 背景），避免设置页重置后又回到旧的近黑色。
            public string Bg { get; set; } = "#000000";
            public string Card { get; set; } = "#141417";
            public string Border { get; set; } = "#27272a";
            public string TextMain { get; set; } = "#f4f4f5";
            public string TextSub { get; set; } = "#a1a1aa";
            public string Accent { get; set; } = "#10b981";
            public string Warn { get; set; } = "#f59e0b";
            public string Crit { get; set; } = "#ef4444";
            /// <summary>是否为浅色主题（前端据此决定发光/阴影强度）。</summary>
            public bool IsLight { get; set; }
        }

        /// <summary>
        /// 依据桌面端主题颜色构建网页调色板。
        /// 颜色串非法（空、非 #RRGGBB）时回退到网页默认值，绝不给前端下发坏值。
        /// </summary>
        public static Palette Build(ColorConfig? cfg)
        {
            var p = new Palette();
            if (cfg == null) return p;

            string bg = SafeColor(cfg.Background, p.Bg);
            p.Bg = bg;
            p.Card = Blend(bg, 0.12);            // 卡片比背景略亮/略暗一层
            p.Border = Blend(bg, 0.28);
            p.TextMain = SafeColor(cfg.TextPrimary, p.TextMain);
            p.TextSub = SafeColor(cfg.TextGroup, p.TextSub);
            p.Accent = SafeColor(cfg.ValueSafe, p.Accent);
            p.Warn = SafeColor(cfg.ValueWarn, p.Warn);
            p.Crit = SafeColor(cfg.ValueCrit, p.Crit);
            p.IsLight = Luminance(bg) > 0.55;
            return p;
        }

        public static Palette Build(Theme? theme) => Build(theme?.Color);

        /// <summary>把 #RRGGBB 解析成 (r,g,b)；失败返回 null。</summary>
        public static (int r, int g, int b)? ParseHex(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string v = value.Trim();
            if (v.Length != 7 || v[0] != '#') return null;
            int r = HexPair(v, 1), g = HexPair(v, 3), b = HexPair(v, 5);
            if (r < 0 || g < 0 || b < 0) return null;
            return (r, g, b);
        }

        public static string ToHex(int r, int g, int b) =>
            "#" + ClampByte(r).ToString("x2") + ClampByte(g).ToString("x2") + ClampByte(b).ToString("x2");

        /// <summary>
        /// 以背景色为基准，按比例向对比方向偏移，得到卡片/边框的层次色。
        /// 深色背景往白偏移、浅色背景往黑偏移，保证任何主题都有可见层次。
        /// </summary>
        public static string Blend(string background, double amount)
        {
            var c = ParseHex(background);
            if (c == null) return background;
            bool light = Luminance(background) > 0.55;
            int target = light ? 0 : 255;
            double a = Math.Clamp(amount, 0, 1);
            return ToHex(
                Mix(c.Value.r, target, a),
                Mix(c.Value.g, target, a),
                Mix(c.Value.b, target, a));
        }

        /// <summary>相对亮度（0=黑，1=白），用于判断主题深浅。</summary>
        public static double Luminance(string background)
        {
            var c = ParseHex(background);
            if (c == null) return 0;
            return (0.2126 * c.Value.r + 0.7152 * c.Value.g + 0.0722 * c.Value.b) / 255.0;
        }

        private static int Mix(int from, int to, double amount) =>
            ClampByte((int)Math.Round(from + (to - from) * amount, MidpointRounding.AwayFromZero));

        private static int ClampByte(int v) => v < 0 ? 0 : (v > 255 ? 255 : v);

        private static int HexPair(string s, int index)
        {
            int hi = HexDigit(s[index]), lo = HexDigit(s[index + 1]);
            return (hi < 0 || lo < 0) ? -1 : hi * 16 + lo;
        }

        private static int HexDigit(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        private static string SafeColor(string value, string fallback)
        {
            var c = ParseHex(value);
            return c == null ? fallback : ToHex(c.Value.r, c.Value.g, c.Value.b);
        }

        /// <summary>供前端使用的键值对（顺序固定，便于回归断言）。</summary>
        public static List<KeyValuePair<string, string>> ToCssVars(Palette p)
        {
            if (p == null) p = new Palette();
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("--bg", p.Bg),
                new KeyValuePair<string, string>("--card", p.Card),
                new KeyValuePair<string, string>("--border", p.Border),
                new KeyValuePair<string, string>("--text-main", p.TextMain),
                new KeyValuePair<string, string>("--text-sub", p.TextSub),
                new KeyValuePair<string, string>("--c-0", p.Accent),
                new KeyValuePair<string, string>("--c-1", p.Warn),
                new KeyValuePair<string, string>("--c-2", p.Crit)
            };
        }
    }
}
