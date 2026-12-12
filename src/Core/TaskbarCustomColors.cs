using Microsoft.Win32;
using System;
using System.Drawing;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 一套任务栏自定义颜色（5 个色值，均为 "#RRGGBB" 字符串）。
    /// </summary>
    public sealed class TaskbarColorSet
    {
        public string Label = "";
        public string Safe = "";
        public string Warn = "";
        public string Crit = "";
        public string Bg = "";
    }

    /// <summary>
    /// 任务栏自定义颜色的「浅色 / 深色两套」取用逻辑（上游 #667 第 2 条）。
    ///
    /// 这里是一个自包含的纯函数工具类：只读注册表 + 解析颜色字符串，
    /// 不引用 WinForms、不做 P/Invoke，便于被 test/ 下的回归工程直接编译进去。
    ///
    /// 取用规则：
    /// 1. 默认按 Windows 系统深浅色（注册表 HKCU\...\Themes\Personalize 的 SystemUsesLightTheme）：
    ///    == 1 用浅色那套（旧字段 TaskbarColor*），否则（含读不到）用深色那套（TaskbarColor*Dark）。
    /// 2. Settings.TaskbarPreviewOtherScheme 为 true 时把结果取反，用于设置页「预览另一套」按钮，
    ///    只影响界面渲染，不落盘。
    /// </summary>
    public static class TaskbarCustomColors
    {
        // 两套的默认值：与 Settings 中对应字段的默认值保持一致。
        // 某个色值非法（不是 #RRGGBB）时用它兜底，避免 ColorTranslator.FromHtml 抛异常或画出怪色。
        public const string LIGHT_LABEL = "#141414";
        public const string LIGHT_SAFE = "#008040";
        public const string LIGHT_WARN = "#B57500";
        public const string LIGHT_CRIT = "#C03030";
        public const string LIGHT_BG = "#D2D2D2";

        public const string DARK_LABEL = "#F5F5F5";
        public const string DARK_SAFE = "#66FF99";
        public const string DARK_WARN = "#FFD666";
        public const string DARK_CRIT = "#FF6666";
        public const string DARK_BG = "#282828";

        private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        /// <summary>
        /// 判断当前该用哪一套：true = 深色那套。
        /// TaskbarPreviewOtherScheme 为 true 时把结果取反（预览「另一套」）。
        /// 未预览时按系统深浅色；注册表读不到一律按深色处理。
        /// </summary>
        public static bool UseDarkScheme(Settings? cfg)
        {
            bool dark = !IsSystemLightTheme();
            if (cfg != null && cfg.TaskbarPreviewOtherScheme) dark = !dark;
            return dark;
        }

        /// <summary>
        /// 读注册表判断 Windows 是否为浅色主题（SystemUsesLightTheme == 1）。
        /// 读不到或读失败按深色处理（返回 false）。
        /// </summary>
        public static bool IsSystemLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
                if (key != null)
                {
                    object? val = key.GetValue("SystemUsesLightTheme");
                    if (val is int i) return i == 1;
                    if (val is long l) return l == 1;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// 按当前该用的那一套解析出 5 个颜色字符串；任一颜色非法时替换成该套的默认值。
        /// cfg 为空时按「无预览 + 系统深浅色」的深色那套返回。
        /// </summary>
        public static TaskbarColorSet Resolve(Settings cfg)
        {
            bool dark = UseDarkScheme(cfg);

            string? label, safe, warn, crit, bg;
            if (dark)
            {
                label = cfg?.TaskbarColorLabelDark;
                safe = cfg?.TaskbarColorSafeDark;
                warn = cfg?.TaskbarColorWarnDark;
                crit = cfg?.TaskbarColorCritDark;
                bg = cfg?.TaskbarColorBgDark;
            }
            else
            {
                label = cfg?.TaskbarColorLabel;
                safe = cfg?.TaskbarColorSafe;
                warn = cfg?.TaskbarColorWarn;
                crit = cfg?.TaskbarColorCrit;
                bg = cfg?.TaskbarColorBg;
            }

            return new TaskbarColorSet
            {
                Label = Normalize(label, dark ? DARK_LABEL : LIGHT_LABEL),
                Safe = Normalize(safe, dark ? DARK_SAFE : LIGHT_SAFE),
                Warn = Normalize(warn, dark ? DARK_WARN : LIGHT_WARN),
                Crit = Normalize(crit, dark ? DARK_CRIT : LIGHT_CRIT),
                Bg = Normalize(bg, dark ? DARK_BG : LIGHT_BG),
            };
        }

        /// <summary>
        /// 把 "#RRGGBB" 解析成 Color；格式非法时返回 fallback（默认返回黑色）。
        /// 只接受 #RRGGBB（也接受不带 # 的 6 位十六进制），不做四舍五入之外的任何转换。
        /// </summary>
        public static Color ParseColor(string? hex, Color fallback)
        {
            if (IsValidHex(hex))
            {
                string s = hex!.Trim();
                if (s[0] == '#') s = s.Substring(1);
                try
                {
                    int r = Convert.ToInt32(s.Substring(0, 2), 16);
                    int g = Convert.ToInt32(s.Substring(2, 2), 16);
                    int b = Convert.ToInt32(s.Substring(4, 2), 16);
                    return Color.FromArgb(r, g, b);
                }
                catch { }
            }
            return fallback;
        }

        /// <summary>
        /// 判断字符串是否为合法的 #RRGGBB 颜色（可省略 #，但必须是 6 位十六进制）。
        /// </summary>
        public static bool IsValidHex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string s = hex.Trim();
            if (s.Length > 0 && s[0] == '#') s = s.Substring(1);
            if (s.Length != 6) return false;

            foreach (char c in s)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        private static string Normalize(string? value, string fallback)
        {
            string s = (value ?? "").Trim();
            if (!IsValidHex(s)) return fallback;
            // 统一成带 # 的大写形式，便于比较和显示
            if (s[0] == '#') s = s.Substring(1);
            return "#" + s.ToUpperInvariant();
        }
    }
}
