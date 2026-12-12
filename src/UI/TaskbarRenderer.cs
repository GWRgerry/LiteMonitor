using LiteMonitor.src.Core;
using System.Drawing.Text;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏渲染器（仅负责绘制，不再负责布局）
    /// </summary>
    public static class TaskbarRenderer
    {
        //private static readonly Settings _settings = Settings.Load();
        
        // 字体缓存 - 直接初始化，避免每次渲染都创建字体
        private static Font? _cachedFont = null;

        // 浅色主题
        private static readonly Color LABEL_LIGHT = Color.FromArgb(20, 20, 20);
        private static readonly Color SAFE_LIGHT = Color.FromArgb(0x00, 0x80, 0x40);
        private static readonly Color WARN_LIGHT = Color.FromArgb(0xB5, 0x75, 0x00);
        private static readonly Color CRIT_LIGHT = Color.FromArgb(0xC0, 0x30, 0x30);

        // 深色主题
        private static readonly Color LABEL_DARK = Color.White;
        private static readonly Color SAFE_DARK = Color.FromArgb(0x66, 0xFF, 0x99);
        private static readonly Color WARN_DARK = Color.FromArgb(0xFF, 0xD6, 0x66);
        private static readonly Color CRIT_DARK = Color.FromArgb(0xFF, 0x66, 0x66);

        // ★★★ [新增] 自定义颜色缓存 ★★★
        private static bool _useCustom = false;
        private static Color _cLabel, _cSafe, _cWarn, _cCrit;

        // 自定义模式下当前生效的「字体背景色」（透明键色），由 TaskbarBizHelper 取用。
        // 浅色/深色两套由 TaskbarCustomColors.Resolve 按系统深浅色（或预览开关）选定。
        private static string _customBg = LiteMonitor.src.Core.TaskbarCustomColors.LIGHT_BG;

        /// <summary>自定义模式下的字体背景色（#RRGGBB）。未开启自定义时返回空串。</summary>
        public static string CurrentCustomBg => _useCustom ? _customBg : "";

        // 每核心条带的渐变缓存已收口到 CpuCoreBarPainter（主面板也用它），这里不再自持一份。

        // ★★★ [新增] 极简的核心：手动刷新缓存 ★★★
        // 在 UIController 初始化或配置变更时调用它
        public static void ReloadStyle(Settings cfg)
        {     
            var s = cfg.GetStyle();

            // [Fix] UIUtils.GetFont 返回的是全局共享缓存实例，调用方不得 Dispose。
            // 原实现先释放旧字体，实际释放的是 UIUtils._fontCache 中仍被其他控件引用的对象，
            // 会导致缓存被污染，后续命中该缓存时抛 ObjectDisposedException。
            // 字体生命周期统一由 UIUtils 缓存管理，这里只做引用替换。
            _cachedFont = UIUtils.GetFont(s.Font, s.Size, s.Bold);

            // 每核心条带渐变：开关 + 颜色点（规范化后缓存，绘制时不再解析字符串）
            ReloadGradient(cfg);

            // 颜色依然允许自定义：浅色/深色两套由 TaskbarCustomColors 按系统深浅色自动取用，
            // 预览另一套时（Settings.TaskbarPreviewOtherScheme）取反。
            _useCustom = cfg.TaskbarCustomStyle;
            if (_useCustom)
            {
                // Resolve 内部已对非法色值兜底成该套默认值，这里不会抛异常，也不需要再关掉自定义。
                var set = LiteMonitor.src.Core.TaskbarCustomColors.Resolve(cfg);
                _cLabel = LiteMonitor.src.Core.TaskbarCustomColors.ParseColor(set.Label, LABEL_LIGHT);
                _cSafe = LiteMonitor.src.Core.TaskbarCustomColors.ParseColor(set.Safe, SAFE_LIGHT);
                _cWarn = LiteMonitor.src.Core.TaskbarCustomColors.ParseColor(set.Warn, WARN_LIGHT);
                _cCrit = LiteMonitor.src.Core.TaskbarCustomColors.ParseColor(set.Crit, CRIT_LIGHT);
                _customBg = set.Bg;
            }
        }

        /// <summary>
        /// 只刷新每核心条带渐变（设置页改颜色点时实时调用，避免重建字体等重活）。
        /// </summary>
        public static void ReloadGradient(Settings cfg)
        {
            if (cfg == null) return;
            CpuCoreBarPainter.ReloadGradient(cfg.CpuCoreGradientEnabled, cfg.CpuCoreGradientStops);
        }

        public static void Render(Graphics g, List<Column> cols, bool light) // <--- 新的
        {
            // [防空策略] 万一还没人调用 ReloadStyle，就自己兜底初始化一次
            if (_cachedFont == null)
            {
                // 兜底：读磁盘配置（仅第一次）
                ReloadStyle(Settings.Load());
            }
            
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 使用传入的 light 参数，避免每次都查询系统主题瓠
            //bool light = IsSystemLight();

            foreach (var col in cols)
            {
                // [新增] 每核心 CPU 占用条带：独立绘制，必须放在 Top-only 分支之前
                if (col.Top != null && col.Top.Key == CpuCoreBarGeometry.MetricKey)
                {
                    if (col.Bounds != Rectangle.Empty) DrawCpuCores(g, col.Top, col.Bounds, light);
                    continue;
                }

                // ★★★ [新增]：只有 Top 没有 Bottom 时，默认整列全高居中绘制；
                // 但用户勾了「换列」的列属于刻意留出下半格空位，必须保持上排对齐。
                if (col.Top != null && col.Bottom == null)
                {
                    if (col.TopAlignTop)
                    {
                        if (col.BoundsTop != Rectangle.Empty) DrawItem(g, col.Top, col.BoundsTop, light);
                        continue;
                    }

                    if (col.Bounds != Rectangle.Empty)
                    {
                        DrawItem(g, col.Top, col.Bounds, light);
                        continue; // 处理完这个特殊情况直接跳过本次循环
                    }
                }

                if (col.BoundsTop != Rectangle.Empty && col.Top != null)
                    DrawItem(g, col.Top, col.BoundsTop, light);

                if (col.BoundsBottom != Rectangle.Empty && col.Bottom != null)
                    DrawItem(g, col.Bottom, col.BoundsBottom, light);
            }
        }

        /// <summary>
        /// 绘制每核心 CPU 占用条带。只画负载彩条本身：不画轨道底色、不填背景（透明键区域必须镂空）。
        /// </summary>
        private static void DrawCpuCores(Graphics g, MetricItem item, Rectangle rc, bool light)
        {
            float dpi = g.DpiX / 96f;
            if (dpi <= 0f) dpi = 1f;

            // 几何、区域换算、渐变位图与配色分发全部在 CpuCoreBarPainter 里，
            // 任务栏只负责把「当前明暗 + 是否自定义色」翻译成颜色回调。
            CpuCoreBarPainter.Draw(g, item.CoreLoads, rc, dpi,
                pct => MetricUtils.GetState("CPU.Load", pct),
                state => _useCustom ? GetCustomStateColor(state) : GetStateColor(state, light));
        }

        private static void DrawItem(Graphics g, MetricItem item, Rectangle rc, bool light)
        {
            // ★★★ 优化：直接使用缓存的 ShortLabel，避免每帧生成 Key 和查询字典 ★★★
            string label = item.ShortLabel;

            // ★★★ 修复：如果 ShortLabel 被显式设为空格或空，则视为隐藏标签 ★★★
            // 适用于 IP/Dashboard 文本，直接绘制 Value (左对齐)
            bool hideLabel = (string.IsNullOrEmpty(label) || label == " ");

            // 如果不是隐藏，且为空，则回退到 Label 或 Key
            if (!hideLabel)
            {
                if (string.IsNullOrEmpty(label)) label = item.Label;
                if (string.IsNullOrEmpty(label)) label = item.Key;
            }

            string value = item.GetFormattedText(true);

            // 直接使用缓存的字体，不再 new Font
            Font font = _cachedFont!;

            Color labelColor, valueColor;

            // ★★★ [修改] 颜色选择逻辑 ★★★
            if (_useCustom)
            {
                // 自定义模式：忽略系统明暗，强制使用自定义色
                labelColor = _cLabel;
                valueColor = GetCustomStateColor(item.CachedColorState);
            }
            else
            {
                // 原有模式：先看该项有没有配自定义三色（设置页「单项覆盖」），没有就用任务栏的固定三档色。
                labelColor = light ? LABEL_LIGHT : LABEL_DARK;
                valueColor = GetStateColor(item.CachedColorState, light, item.Key);
            }

            // ★★★ 修复：如果开启了隐藏标签 (如 IP/Dashboard)，则仅绘制 Value (左对齐) ★★★
            if (hideLabel)
            {
                TextRenderer.DrawText(
                    g, value, font, rc, valueColor,
                    TextFormatFlags.Left |
                    TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding |
                    TextFormatFlags.NoClipping
                );
                return;
            }

            // Label 左对齐
            TextRenderer.DrawText(
                g, label, font, rc, labelColor,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding |
                TextFormatFlags.NoClipping
            );

            // Value 右对齐
            TextRenderer.DrawText(
                g, value, font, rc, valueColor,
                TextFormatFlags.Right |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding |
                TextFormatFlags.NoClipping
            );
        }
        // [新增] 辅助：根据状态快速获取颜色 (替代原来的 PickColor)
        // key 非空时优先用该项在设置页里配的自定义三色，空串回落到任务栏固定三档色。
        // 任务栏不读主题（它要跟任务栏本身配色），但仍要与主面板/网页端保持同一套阈值与自定义色。
        private static Color GetStateColor(int state, bool light, string? key = null)
        {
            if (!string.IsNullOrEmpty(key))
            {
                var (cN, cW, cC) = MetricUtils.ResolveColor(key);
                string custom = state == 2 ? cC : state == 1 ? cW : cN;
                if (!string.IsNullOrWhiteSpace(custom))
                {
                    var c = ThemeManager.ParseColor(custom);
                    if (c != Color.Transparent) return c;
                }
            }

            if (state == 2) return light ? CRIT_LIGHT : CRIT_DARK;
            if (state == 1) return light ? WARN_LIGHT : WARN_DARK;
            return light ? SAFE_LIGHT : SAFE_DARK;
        }

        // [新增] 辅助：自定义模式
        private static Color GetCustomStateColor(int state)
        {
            if (state == 2) return _cCrit;
            if (state == 1) return _cWarn;
            return _cSafe;
        }
    }
}
