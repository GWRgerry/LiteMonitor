using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 布局配置：仅保留当前代码实际用到的字段
    /// - width:            窗体宽度（最终由 Settings.PanelWidth 覆盖）
    /// - rowHeight:        行高（各监控项基准高度）
    /// - padding:          画布外边距
    /// - cornerRadius:     窗体圆角（MainForm 应用）
    /// - groupRadius:      组块圆角（UIRenderer 应用）
    /// - groupPadding:     组块内边距
    /// - groupSpacing:     组块之间的垂直间距
    /// - groupBottom:      组块额外底部留白
    /// - itemGap:          监控项之间的垂直间距
    /// - groupTitleOffset: 组标题与块体的垂直微调
    /// </summary>
    public class LayoutConfig
    {
        public int Width { get; set; } = 240;//不会被实际使用，运行时由 Settings.PanelWidth 覆盖
        public float LayoutScale { get; set; } = 1.0f;//不会被实际使用，运行时由 Settings.PanelWidth 覆盖
        public int RowHeight { get; set; } = 40;
        public int Padding { get; set; } = 12;

        public int CornerRadius { get; set; } = 12;
        public int GroupRadius { get; set; } = 10;

        public int GroupPadding { get; set; } = 8;
        public int GroupSpacing { get; set; } = 30;
        public int GroupBottom { get; set; } = 0;

        public int ItemGap { get; set; } = 6;
        public int GroupTitleOffset { get; set; } = 6;

        

        public void Scale(float s)
        {
            if (s <= 0f || Math.Abs(s - 1f) < 0.01f)
                return;

            Width = (int)(Width * s);
            RowHeight = (int)(RowHeight * s);
            Padding = (int)(Padding * s);
            CornerRadius = (int)(CornerRadius * s);
            GroupRadius = (int)(GroupRadius * s);
            GroupPadding = (int)(GroupPadding * s);
            GroupSpacing = (int)(GroupSpacing * s);
            GroupBottom = (int)(GroupBottom * s);
            GroupTitleOffset = (int)(GroupTitleOffset * s);
            ItemGap = (int)(ItemGap * s);
        }


    }

    /// <summary>
    /// 字体配置：
    /// - family       : 文本主字体
    /// - valueFamily  : 数值字段单独字体（等宽可读性更好）
    /// - title/group/item/value: 四类字号
    /// - bold         : 是否加粗（四类统一按该值生效）
    /// - scale        : DPI/喜好缩放系数（0.5~3.0）
    /// </summary>
    public class FontConfig
    {
        public string Family { get; set; } = "Microsoft YaHei UI";
        public string ValueFamily { get; set; } = "Consolas";

        public double Title { get; set; } = 11.5;
        public double Group { get; set; } = 10.5;
        public double Item { get; set; } = 10.0;
        public double Value { get; set; } = 10.5;

        public bool Bold { get; set; } = true;
        public int ItemSize { get; internal set; }
    }

    /// <summary>
    /// 阈值定义（warn/crit），渲染中用于切换颜色。
    /// </summary>
    public class ThresholdSet
    {
        public double Warn { get; set; } = 70;
        public double Crit { get; set; } = 90;
    }

    /// <summary>
    /// 各类指标的阈值配置（按当前 UIRenderer 的使用保留）。
    /// </summary>
    public class ThresholdConfig
    {
        public ThresholdSet Load { get; set; } = new() { Warn = 65, Crit = 85 };
        public ThresholdSet Temp { get; set; } = new() { Warn = 50, Crit = 70 };
        public ThresholdSet Vram { get; set; } = new() { Warn = 65, Crit = 85 };
        public ThresholdSet Mem { get; set; } = new() { Warn = 65, Crit = 85 };
        public ThresholdSet NetKBps { get; set; } = new() { Warn = 2048 * 1024, Crit = 8192 * 1024 };
    }

    /// <summary>
    /// 颜色配置：只保留实际使用的颜色键
    /// - Background / GroupBackground
    /// - TextTitle / TextGroup / TextPrimary
    /// - ValueSafe / ValueWarn / ValueCrit
    /// - BarBackground / BarLow / BarMid / BarHigh
    /// </summary>
    public class ColorConfig
    {
        public string Background { get; set; } = "#202225";

        public string TextTitle { get; set; } = "#FFFFFF";
        public string TextGroup { get; set; } = "#B0B0B0";
        public string TextPrimary { get; set; } = "#EAEAEA";

        public string ValueSafe { get; set; } = "#66FF99";
        public string ValueWarn { get; set; } = "#FFD666";
        public string ValueCrit { get; set; } = "#FF6666";

        public string BarBackground { get; set; } = "#1C1C1C";
        public string BarLow { get; set; } = "#00C853";
        public string BarMid { get; set; } = "#FFAB00";
        public string BarHigh { get; set; } = "#D50000";

        public string GroupBackground { get; set; } = "#2B2D31";
    }

    /// <summary>
    /// Theme 主对象：聚合 Layout / Font / Threshold / Color。
    /// 运行期还会构建 4 类 Font 对象供渲染使用。
    /// </summary>
    public class Theme
    {
        public string Name { get; set; } = "Default";
        public int Version { get; set; } = 3;

        public LayoutConfig Layout { get; set; } = new();
        public FontConfig Font { get; set; } = new();
        public ThresholdConfig Thresholds { get; set; } = new();
        public ColorConfig Color { get; set; } = new();

        // 运行期字体（Json 忽略）
        [JsonIgnore] public Font FontTitle = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontGroup = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontItem = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontValue = SystemFonts.CaptionFont;
        [JsonIgnore] public Font FontTaskbar = SystemFonts.CaptionFont;

        // ===== 任务栏字体(写死硬编码，用来被调用) =====
        
        /// <summary>
        /// 构建 4 类字体。bold 对四类统一生效；scale 做软限制（0.5~3.0）。
        /// </summary>
        public void BuildFonts()
        {
            try
            {
                var style = Font.Bold ? FontStyle.Bold : FontStyle.Regular;
                var newTitle = new Font(Font.Family, (float)Font.Title, style);
                var newGroup = new Font(Font.Family, (float)Font.Group, style);
                var newItem = new Font(Font.Family, (float)Font.Item, style);

                var valueFamily = string.IsNullOrWhiteSpace(Font.ValueFamily) ? Font.Family : Font.ValueFamily;
                var newValue = new Font(valueFamily, (float)Font.Value, style);

                // 先建新的、再换引用、最后才释放旧的。
                // 反过来的顺序（先 Dispose 后赋值）会让字段短暂指向已释放的字体，
                // 若渲染线程正好在这个窗口里调 Font.GetHeight，就会抛
                // 「Parameter is not valid.」（上游 issue #574）。
                var oldTitle = FontTitle;
                var oldGroup = FontGroup;
                var oldItem = FontItem;
                var oldValue = FontValue;

                FontTitle = newTitle;
                FontGroup = newGroup;
                FontItem = newItem;
                FontValue = newValue;

                DisposeIfOwned(oldTitle);
                DisposeIfOwned(oldGroup);
                DisposeIfOwned(oldItem);
                DisposeIfOwned(oldValue);
            }
            catch
            {
                FontTitle = FontGroup = FontItem = FontValue = SystemFonts.CaptionFont;
            }
        }

        /// <summary>只释放真正归我们所有的字体；系统字体是共享单例，绝不能释放。</summary>
        private static void DisposeIfOwned(Font font)
        {
            if (font == null) return;
            if (ReferencesSystemFont(font)) return;
            try { font.Dispose(); } catch { }
        }

        /// <summary>字体是否就是某个 SystemFonts 单例（按引用比较）。</summary>
        public static bool ReferencesSystemFont(Font font)
        {
            if (font == null) return false;
            if (ReferenceEquals(font, SystemFonts.CaptionFont)) return true;
            if (ReferenceEquals(font, SystemFonts.DefaultFont)) return true;
            if (ReferenceEquals(font, SystemFonts.MenuFont)) return true;
            if (ReferenceEquals(font, SystemFonts.MessageBoxFont)) return true;
            if (ReferenceEquals(font, SystemFonts.SmallCaptionFont)) return true;
            if (ReferenceEquals(font, SystemFonts.StatusFont)) return true;
            if (ReferenceEquals(font, SystemFonts.IconTitleFont)) return true;
            return font.IsSystemFont;
        }
        public void Scale(float dpiScale, float userScale)
        {
            Layout.LayoutScale = dpiScale * userScale;
            Layout.Scale(Layout.LayoutScale);

            var style = Font.Bold ? FontStyle.Bold : FontStyle.Regular;
            var valueFamily = string.IsNullOrWhiteSpace(Font.ValueFamily) ? Font.Family : Font.ValueFamily;
            float f = userScale <= 0 ? 1.0f : userScale;

            // 先把新比例的字体建出来，再切换引用，最后才释放旧字体。
            // 若按「先 Dispose 后赋值」的顺序，渲染线程可能正好在中间窗口里
            // 拿已释放的字体调 Font.GetHeight，抛「Parameter is not valid.」（上游 #574）。
            var newTitle = new Font(Font.Family, (float)Font.Title * f, style);
            var newGroup = new Font(Font.Family, (float)Font.Group * f, style);
            var newItem = new Font(Font.Family, (float)Font.Item * f, style);
            var newValue = new Font(valueFamily, (float)Font.Value * f, style);

            var oldTitle = FontTitle;
            var oldGroup = FontGroup;
            var oldItem = FontItem;
            var oldValue = FontValue;

            FontTitle = newTitle;
            FontGroup = newGroup;
            FontItem = newItem;
            FontValue = newValue;

            DisposeIfOwned(oldTitle);
            DisposeIfOwned(oldGroup);
            DisposeIfOwned(oldItem);
            DisposeIfOwned(oldValue);
        }
        public void DisposeFonts()
        {
            // 只有非系统字体才需要 Dispose；释放后必须把字段指回系统字体，
            // 否则字段继续指向已释放对象，下一次渲染就会抛
            // 「Parameter is not valid.」（Font.GetHeight，上游 #574）。
            var t = FontTitle; var g = FontGroup; var i = FontItem; var v = FontValue;

            FontTitle = SystemFonts.CaptionFont!;
            FontGroup = SystemFonts.CaptionFont!;
            FontItem = SystemFonts.CaptionFont!;
            FontValue = SystemFonts.CaptionFont!;

            DisposeIfOwned(t);
            DisposeIfOwned(g);
            DisposeIfOwned(i);
            DisposeIfOwned(v);
        }

    }


    /// <summary>
    /// 主题管理器：负责读取 JSON、反序列化、构建字体、暴露 Current。
    /// 注意：不在此处做清缓存；清缓存应在 UIController.ApplyTheme() 统一处理。
    /// </summary>
    public static class ThemeManager
    {
        public static Theme Current { get; private set; } = new Theme();
        
        // ★★★ 修改：移除 _stringPool，只保留 _colorCache ★★★
        // private static readonly Dictionary<string, string> _stringPool ... (删除)
        private static readonly Dictionary<string, Color> _colorCache = new(32);
        private static readonly object _lock = new object(); 

        public static string ThemeDir
        {
            get
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "resources/themes");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>
        /// 列出可用主题文件名（不含扩展名）
        /// </summary>
        public static IEnumerable<string> GetAvailableThemes()
        {
            try
            {
                return Directory.EnumerateFiles(ThemeDir, "*.json")
                                .Select(Path.GetFileNameWithoutExtension)
                                .OrderBy(n => n)
                                .ToArray();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>跟随系统模式下的深色兜底主题名（resources/themes 里始终存在）。</summary>
        public const string DefaultDarkSkin = "DarkFlat_Classic";

        /// <summary>
        /// 计算「当前实际应该应用哪个主题名」（上游 #667 第 3 条）。
        ///
        /// - cfg 为空：返回 Current 的主题名（找不到对应文件时退回 <see cref="DefaultDarkSkin"/>）。
        /// - SkinMode == "follow"：按 Windows 深浅色取 SkinLight / SkinDark；
        ///   该名字不在可用主题列表里时退回 cfg.Skin（用户手填了不存在的主题名也不至于打不开）。
        /// - 其余情况（含 "fixed"）：返回 cfg.Skin。
        /// </summary>
        public static string ResolveActiveSkin(Settings? cfg)
        {
            if (cfg == null)
            {
                // 没有配置时不要瞎猜：优先用已经加载着的主题名，其次才是默认深色
                string currentName = Current?.Name ?? "";
                if (!string.IsNullOrWhiteSpace(currentName) && IsThemeAvailable(currentName))
                    return currentName;
                return DefaultDarkSkin;
            }

            if (IsFollowSystem(cfg))
            {
                string wanted = SystemThemeProbe.IsLightTheme() ? cfg.SkinLight : cfg.SkinDark;
                if (!string.IsNullOrWhiteSpace(wanted) && IsThemeAvailable(wanted))
                    return wanted;

                // 跟随目标不可用：优先留在用户原来的固定主题上
                if (!string.IsNullOrWhiteSpace(cfg.Skin) && IsThemeAvailable(cfg.Skin))
                    return cfg.Skin;

                return DefaultDarkSkin;
            }

            return string.IsNullOrWhiteSpace(cfg.Skin) ? DefaultDarkSkin : cfg.Skin;
        }

        /// <summary>配置是否处于「跟随系统」模式（大小写不敏感，空值视为 fixed）。</summary>
        public static bool IsFollowSystem(Settings? cfg)
        {
            return cfg != null &&
                   string.Equals(cfg.SkinMode, "follow", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>指定主题名在 resources/themes 里是否存在（大小写不敏感）。</summary>
        public static bool IsThemeAvailable(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            foreach (var n in GetAvailableThemes())
            {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 系统深浅色是否刚刚发生变化（转调 <see cref="SystemThemeProbe.ConsumeChanged"/>）。
        /// 由 UIController 的刷新定时器低频采样，只有在 SkinMode == "follow" 时才真正切主题。
        /// </summary>
        public static bool SystemThemeChanged()
        {
            return SystemThemeProbe.ConsumeChanged();
        }

        /// <summary>
        /// 加载指定主题：读取 JSON → 反序列化 → 构建字体 → 设置 Current。
        /// </summary>
        public static Theme Load(string name)
        {
            try
            {
                var path = Path.Combine(ThemeDir, $"{name}.json");
                if (!File.Exists(path))
                    throw new FileNotFoundException("Theme json not found", path);

                var json = File.ReadAllText(path);
                var theme = JsonSerializer.Deserialize<Theme>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    IgnoreReadOnlyProperties = true,
                    AllowTrailingCommas = true
                });

                if (theme == null)
                    throw new Exception("Theme parse failed.");
                
                if (theme.Font != null)
                {
                    theme.Font.Family = UIUtils.Intern(theme.Font.Family);
                    if (!string.IsNullOrEmpty(theme.Font.ValueFamily))
                    {
                        theme.Font.ValueFamily = UIUtils.Intern(theme.Font.ValueFamily);
                    }
                }
                // 构建运行期字体
                theme.BuildFonts();

                Current = theme;
                Console.WriteLine($"[ThemeManager] Loaded theme: {theme.Name} (v{theme.Version})");

                return theme;
            }
            catch (Exception ex)
            {
                // 兜底主题，保证程序可继续运行
                Console.WriteLine($"[ThemeManager] Load error: {ex.Message}");
                var fallback = new Theme();
                fallback.BuildFonts();
                Current = fallback;
                return fallback;
            }
        }
        
        // ★★★ 修改：删除私有 Intern 方法 ★★★
        // private static string Intern(string str) ... (删除)

        public static Color ParseColor(string colorStr)
        {
            if (string.IsNullOrWhiteSpace(colorStr)) 
                return Color.Transparent;

            // ★★★ 修改：使用 UIUtils 的全局池 ★★★
            string key = UIUtils.Intern(colorStr);
            
            lock (_lock)
            {
                if (_colorCache.TryGetValue(key, out var cached))
                    return cached;
            }

            Color color;
            if (colorStr.StartsWith('#'))
            {
                ReadOnlySpan<char> hex = colorStr.AsSpan(1);
                try {
                    if (hex.Length == 6)
                    {
                        int r = Convert.ToInt32(hex.Slice(0, 2).ToString(), 16);
                        int g = Convert.ToInt32(hex.Slice(2, 2).ToString(), 16);
                        int b = Convert.ToInt32(hex.Slice(4, 2).ToString(), 16);
                        color = Color.FromArgb(r, g, b);
                    }
                    else if (hex.Length == 8)
                    {
                        int a = Convert.ToInt32(hex.Slice(0, 2).ToString(), 16);
                        int r = Convert.ToInt32(hex.Slice(2, 2).ToString(), 16);
                        int g = Convert.ToInt32(hex.Slice(4, 2).ToString(), 16);
                        int b = Convert.ToInt32(hex.Slice(6, 2).ToString(), 16);
                        color = Color.FromArgb(a, r, g, b);
                    }
                    else
                    {
                        color = Color.Transparent;
                    }
                } catch { color = Color.Transparent; }
            }
            else
            {
                color = Color.FromName(colorStr);
            }

            // 🔒 写缓存加锁
            lock (_lock)
            {
                _colorCache[key] = color;
            }
            return color;
        }

        public static void ClearCaches()
        {
            lock (_lock) // 🔒 加锁
            {
                _colorCache.Clear();
                // _stringPool.Clear(); (删除，这里不需要清理全局字符串，因为主题切换不影响硬件Key)
            }
            // ★★★ 新增：清理 UIUtils 的画刷缓存 (配合主题切换) ★★★
            UIUtils.ClearBrushCache(); 
        }
    }
}