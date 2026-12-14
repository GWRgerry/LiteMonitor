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
        public const int MaxSpanKeyLength = 32;            // 跨度/曲线表的分组 id 长度上限
        public const int MaxChartSeriesPerCard = 6;        // 单卡最多几条曲线

        public string Theme { get; set; } = "dark";       // dark | light | auto
        public string CardStyle { get; set; } = "classic"; // classic（圆环+数值行）| chart（左侧历史曲线 + 右侧指标行）
        /// <summary>
        /// 配色是否跟随桌面端当前主题（settings.json 的 Skin）。
        /// 为 true 时服务端把 ThemeManager.Current 的颜色下发到 sys.theme，网页端用它覆盖 --bg/--card/--c-0 等，
        /// 用户在网页里手调的颜色仍然生效（只改用户明确改过的字段），详见 WebPageContent 的 applyDesktopTheme。
        /// </summary>
        public bool FollowDesktopTheme { get; set; } = false;
        public string Accent { get; set; } = "#10b981";
        // 深色主题默认纯黑背景（#000000），卡片/边框沿用原有层次色，保证与纯黑背景仍可区分；
        // 次要文字从 #71717a 提亮到 #a1a1aa，确保在 #000000 / #141417 上满足 WCAG 正文 4.5:1。
        public string Bg { get; set; } = "#000000";
        public string Card { get; set; } = "#141417";
        public string Border { get; set; } = "#27272a";
        public string TextMain { get; set; } = "#f4f4f5";
        public string TextSub { get; set; } = "#a1a1aa";
        public int Radius { get; set; } = 16;             // 0-24
        public string Density { get; set; } = "normal";   // normal | compact
        public int Columns { get; set; } = 0;             // 0 = 自动，1-4
        public int FontScale { get; set; } = 100;         // 85-125
        public bool ShowGroupTitle { get; set; } = true;

        // ====== 卡片网格（一个屏幕放得下）======
        // AutoFit = true（默认）：按视口与卡片数自动算行列并缩放字号，尽量不出现滚动条；
        // AutoFit = false：用下面 GridCols / GridRows（0 = 该方向自动），字号仍按 FontScale。
        public bool AutoFit { get; set; } = true;
        public int GridCols { get; set; } = 0;   // 0..8；AutoFit 关闭时生效
        public int GridRows { get; set; } = 0;   // 0..8；AutoFit 关闭时生效
        // 每张卡片跨几行几列：key 为分组 id（CPU / GPU / MEM / BAT / NET / DISK …），value 形如 "2x1"。
        // 未登记的卡片按 1x1；非法值由 Normalize 丢弃。
        public Dictionary<string, string> CardSpans { get; set; } = new Dictionary<string, string>();

        // ====== 折线图（卡片内可叠多条线）======
        // 每张卡片显示哪些曲线，key 为分组 id，value 为该组允许的曲线键列表
        // （如 CPU -> ["CPU.Load","CPU.Power","CPU.Clock","CPU.Temp"]）。
        // 空 = 沿用旧行为（只画该组核心指标的负载一条线）。
        public Dictionary<string, List<string>> ChartMetrics { get; set; } = new Dictionary<string, List<string>>();
        // 历史曲线时间窗口（分钟），网页端只画 [now - ChartWindowMinutes, now] 内的点，1..120。
        public int ChartWindowMinutes { get; set; } = 5;
        // 曲线采样点上限（网页端自行累积），8..240；只作点数上限保护，不决定时间跨度。
        public int ChartPoints { get; set; } = 60;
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

        /// <summary>
        /// 旧版默认色迁移：早期版本默认背景 #09090b、次要文字 #71717a（新版默认 #000000 / #a1a1aa）。
        /// 老配置里会留着这两个旧默认值，而网页端「跟随桌面主题」只有值等于当前默认才视为「没改过」，
        /// 于是升级后背景/次要文字仍停在旧色（用户反馈「网页还是旧样子」的根因之一）。
        /// 加载时把它们当作未自定义迁移到新默认；用户手挑的其他颜色不动。
        /// </summary>
        public bool MigrateLegacyDefaults()
        {
            bool changed = false;
            if (string.Equals(Bg, "#09090b", StringComparison.OrdinalIgnoreCase)) { Bg = "#000000"; changed = true; }
            if (string.Equals(TextSub, "#71717a", StringComparison.OrdinalIgnoreCase)) { TextSub = "#a1a1aa"; changed = true; }
            return changed;
        }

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
            Bg = NormalizeColor(Bg, "#000000");
            Card = NormalizeColor(Card, "#141417");
            Border = NormalizeColor(Border, "#27272a");
            TextMain = NormalizeColor(TextMain, "#f4f4f5");
            TextSub = NormalizeColor(TextSub, "#a1a1aa");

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

            // ====== 卡片网格 ======
            // GridCols / GridRows：0 表示该方向交给网页端自动算，最多 8 列/8 行。
            GridCols = Math.Clamp(GridCols, 0, 8);
            GridRows = Math.Clamp(GridRows, 0, 8);
            CardSpans = SanitizeCardSpans(CardSpans);

            // ====== 折线图 ======
            // 每张卡片最多 6 条曲线（再多图例放不下、线也分不清）；时间窗口 1..120 分钟；点数 8..240。
            ChartMetrics = SanitizeChartMetrics(ChartMetrics);
            ChartWindowMinutes = Math.Clamp(ChartWindowMinutes, 1, 120);
            ChartPoints = Math.Clamp(ChartPoints, 8, 240);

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

        /// <summary>
        /// 校验跨度串：必须是「1..4 的单个数字 + 小写 x + 1..4 的单个数字」，如 2x1。
        /// 不用正则：本工程未启用 SYSLIB1045 抑制，新增 Regex 会多一条编译警告。
        private static bool IsValidCardSpan(string v)
        {
            if (v.Length != 3) return false;
            if (v[1] != 'x') return false;
            return v[0] >= '1' && v[0] <= '4' && v[2] >= '1' && v[2] <= '4';
        }

        /// <summary>
        /// 清洗「每卡跨度」表：key 必须非空且不超过 32 字符，value 必须是 "{1..4}x{1..4}"。
        /// 非法项直接丢弃（而不是回退成 1x1），这样用户清空某项时不必显式删除。
        /// </summary>
        private static Dictionary<string, string> SanitizeCardSpans(Dictionary<string, string>? spans)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (spans == null) return result;

            foreach (var kv in spans)
            {
                if (result.Count >= MaxListItems) break;
                string key = (kv.Key ?? "").Trim();
                if (key.Length == 0 || key.Length > MaxSpanKeyLength) continue;

                string val = (kv.Value ?? "").Trim().ToLowerInvariant();
                if (!IsValidCardSpan(val)) continue;

                result[key] = val;
            }
            return result;
        }

        /// <summary>
        /// 清洗「每卡曲线」表：每个列表最多 MaxChartSeriesPerCard 条，
        /// 曲线键非空且不超过 MaxItemKeyLength，同组内去重。
        /// </summary>
        private static Dictionary<string, List<string>> SanitizeChartMetrics(Dictionary<string, List<string>>? metrics)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (metrics == null) return result;

            foreach (var kv in metrics)
            {
                if (result.Count >= MaxListItems) break;
                string key = (kv.Key ?? "").Trim();
                if (key.Length == 0 || key.Length > MaxSpanKeyLength) continue;

                var list = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                if (kv.Value != null)
                {
                    foreach (var raw in kv.Value)
                    {
                        if (list.Count >= MaxChartSeriesPerCard) break;
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        string v = raw.Trim();
                        if (v.Length > MaxItemKeyLength) continue;
                        if (!seen.Add(v)) continue;
                        list.Add(v);
                    }
                }
                // 空列表也保留：语义是「这张卡不画曲线」，与「没配置」不同
                result[key] = list;
            }
            return result;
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
