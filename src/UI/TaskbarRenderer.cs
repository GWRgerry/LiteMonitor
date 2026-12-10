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

        // ★★★ [新增] 每核心条带的竖直渐变缓存 ★★★
        // 条带内部是纯竖直渐变（水平方向完全一致），所以按绘制区高度生成 1px 宽的色带位图，
        // 每根柱子只从底部截取自己那一段贴上去，避免逐柱创建渐变刷。
        private static bool _gradEnabled = true;
        private static GradientStop[] _gradStops = CpuCoreGradient.Parse(CpuCoreGradient.DefaultStops);
        private static Bitmap? _gradBitmap = null;
        private static int _gradBitmapHeight = 0;
        private static string _gradKey = "";      // 当前色点签名（ReloadStyle 时更新）
        private static string _gradBuiltKey = ""; // 上次生成位图时的完整键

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

            // 颜色依然允许自定义
            _useCustom = cfg.TaskbarCustomStyle;
            if (_useCustom)
            {
                try {
                    _cLabel = ColorTranslator.FromHtml(cfg.TaskbarColorLabel);
                    _cSafe = ColorTranslator.FromHtml(cfg.TaskbarColorSafe);
                    _cWarn = ColorTranslator.FromHtml(cfg.TaskbarColorWarn);
                    _cCrit = ColorTranslator.FromHtml(cfg.TaskbarColorCrit);
                } catch {
                    // 容错：如果解析失败，回退到默认
                    _useCustom = false; 
                }
            }
        }

        /// <summary>
        /// 只刷新每核心条带渐变（设置页改颜色点时实时调用，避免重建字体等重活）。
        /// </summary>
        public static void ReloadGradient(Settings cfg)
        {
            if (cfg == null) return;
            _gradEnabled = cfg.CpuCoreGradientEnabled;
            _gradStops = CpuCoreGradient.Normalize(cfg.CpuCoreGradientStops);
            _gradKey = BuildGradientSignature(_gradStops); // 颜色点变化即作废位图缓存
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
            var loads = item.CoreLoads;
            if (loads == null || loads.Length == 0) return;

            float dpi = g.DpiX / 96f;
            if (dpi <= 0f) dpi = 1f;

            // 区域换算（底部让 1px、左右内边距）统一由几何类负责，这里不能再收一次宽度
            var area = CpuCoreBarGeometry.GetDrawArea(rc, dpi);
            if (area.Width <= 0 || area.Height <= 0) return;

            var bars = CpuCoreBarGeometry.BuildForColumn(loads, rc, dpi, pct => MetricUtils.GetState("CPU.Load", pct));
            if (bars.Length == 0) return;

            // 渐变模式：整个绘制区高度＝100%，每根柱子只截取底部那一段，低负载自然偏冷色
            Bitmap? rainbow = _gradEnabled ? EnsureGradientBitmap(area.Height) : null;

            // 不画轨道底色：只保留实际负载的彩条，空载核心留空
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

                Color c = _useCustom ? GetCustomStateColor(bar.State) : GetStateColor(bar.State, light);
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

        /// <summary>色点签名：位置与颜色拼成字符串，用于判断缓存是否失效。</summary>
        private static string BuildGradientSignature(GradientStop[] stops)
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
                // 原有模式
                labelColor = light ? LABEL_LIGHT : LABEL_DARK;
                valueColor = GetStateColor(item.CachedColorState, light);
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
        private static Color GetStateColor(int state, bool light)
        {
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
