using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 网页端自定义配置：外观、显示项与整页模板。
    /// 全部字段默认值等于旧版网页的外观，保证未配置时行为不变。
    /// </summary>
    public class WebUiConfig
    {
        public const int MaxCustomCssLength = 16384;      // 16 KB
        public const int MaxCustomHtmlLength = 262144;    // 256 KB
        public const int MaxListItems = 300;
        public const int MaxItemKeyLength = 64;
        public const int MaxRequestBodyBytes = 640 * 1024; // 覆盖 256 KB 模板 + JSON 转义余量

        public string Theme { get; set; } = "dark";       // dark | light | auto
        public string CardStyle { get; set; } = "classic"; // classic（圆环+数值行）| chart（左侧历史曲线 + 右侧指标行）
        /// <summary>
        /// 配色是否跟随桌面端当前主题（settings.json 的 Skin）。
        /// 为 true 时服务端把 ThemeManager.Current 的颜色下发到 sys.theme，网页端用它覆盖 --bg/--card/--c-0 等，
        /// 用户在网页里手调的颜色仍然生效（只改用户明确改过的字段），详见 WebPageContent 的 applyDesktopTheme。
        /// </summary>
        public bool FollowDesktopTheme { get; set; } = false;
        public string Accent { get; set; } = "#10b981";
        public string Bg { get; set; } = "#09090b";
        public string Card { get; set; } = "#141417";
        public string Border { get; set; } = "#27272a";
        public string TextMain { get; set; } = "#f4f4f5";
        public string TextSub { get; set; } = "#71717a";
        public int Radius { get; set; } = 16;             // 0-24
        public string Density { get; set; } = "normal";   // normal | compact
        public int Columns { get; set; } = 0;             // 0 = 自动，1-4
        public int FontScale { get; set; } = 100;         // 85-125
        public bool ShowGroupTitle { get; set; } = true;
        public List<string> HiddenItems { get; set; } = new List<string>();
        public List<string> ItemOrder { get; set; } = new List<string>();
        public string CustomCss { get; set; } = "";
        public string CustomHtml { get; set; } = "";

        /// <summary>网页 API 使用的 JSON 选项：camelCase，便于前端直接使用。</summary>
        public static JsonSerializerOptions ApiJsonOptions { get; } = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        private static readonly Regex ColorRegex = new Regex("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

        public static WebUiConfig CreateDefault() => new WebUiConfig();

        public WebUiConfig DeepClone()
        {
            try
            {
                var json = JsonSerializer.Serialize(this, ApiJsonOptions);
                return JsonSerializer.Deserialize<WebUiConfig>(json, ApiJsonOptions) ?? CreateDefault();
            }
            catch
            {
                return CreateDefault();
            }
        }

        /// <summary>
        /// 校正外部输入：非法枚举/颜色回退默认值，数值裁剪到允许范围；
        /// 只有体积超限这种无法安全修正的输入才返回 false。
        /// </summary>
        public bool Normalize(out string error)
        {
            error = "";

            // theme：dark / light / auto（auto = 跟随桌面端主题，等价于打开 FollowDesktopTheme）
            Theme = NormalizeEnum(Theme, "auto", "light", "dark");
            CardStyle = NormalizeEnum(CardStyle, "classic", "chart");
            Density = string.Equals(Density, "compact", StringComparison.OrdinalIgnoreCase) ? "compact" : "normal";

            Accent = NormalizeColor(Accent, "#10b981");
            Bg = NormalizeColor(Bg, "#09090b");
            Card = NormalizeColor(Card, "#141417");
            Border = NormalizeColor(Border, "#27272a");
            TextMain = NormalizeColor(TextMain, "#f4f4f5");
            TextSub = NormalizeColor(TextSub, "#71717a");

            Radius = Math.Clamp(Radius, 0, 24);
            Columns = Math.Clamp(Columns, 0, 4);
            FontScale = Math.Clamp(FontScale, 85, 125);

            CustomCss ??= "";
            CustomHtml ??= "";

            if (CustomCss.Length > MaxCustomCssLength)
            {
                error = $"customCss 超过 {MaxCustomCssLength} 字符上限";
                return false;
            }
            if (CustomHtml.Length > MaxCustomHtmlLength)
            {
                error = $"customHtml 超过 {MaxCustomHtmlLength} 字符上限";
                return false;
            }

            HiddenItems = SanitizeKeys(HiddenItems);
            ItemOrder = SanitizeKeys(ItemOrder);
            return true;
        }

        /// <summary>把枚举串规整到允许集合（忽略大小写），不在集合里就用 fallback。</summary>
        private static string NormalizeEnum(string? value, params string[] allowed)
        {
            if (string.IsNullOrWhiteSpace(value)) return allowed[0];
            string v = value.Trim();
            for (int i = 0; i < allowed.Length; i++)
            {
                if (string.Equals(v, allowed[i], StringComparison.OrdinalIgnoreCase)) return allowed[i];
            }
            // 注意：allowed[0] 是 fallback（classic / auto），不是「第一项」；
            // 调用方约定把 fallback 放在最前面。
            return allowed[0];
        }

        private static string NormalizeColor(string? value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            string v = value.Trim();
            return ColorRegex.IsMatch(v) ? v.ToLowerInvariant() : fallback;
        }

        private static List<string> SanitizeKeys(List<string>? keys)
        {
            var result = new List<string>();
            if (keys == null) return result;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (result.Count >= MaxListItems) break;
                if (string.IsNullOrWhiteSpace(key)) continue;

                string v = key.Trim();
                if (v.Length > MaxItemKeyLength) continue;
                if (!seen.Add(v)) continue;
                result.Add(v);
            }
            return result;
        }
    }
}
