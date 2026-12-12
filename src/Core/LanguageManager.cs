using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace LiteMonitor.src.Core
{
    public static class LanguageManager
    {
        public static string CurrentLang { get; private set; } = "zh";
        private static Dictionary<string, string> _texts = new();

        // ★★★ 1. 新增：用户自定义覆盖字典 ★★★
        private static Dictionary<string, string> _overrides = new();

        private static string LangDir
        {
            get
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "resources/lang");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static void Load(string langCode)
        {
            // [优化] 如果请求的语言与当前已加载语言一致，且字典不为空，则跳过加载
            // 使用 OrdinalIgnoreCase 忽略大小写差异 (如 "zh" vs "ZH")
            if (string.Equals(CurrentLang, langCode, StringComparison.OrdinalIgnoreCase) && _texts.Count > 0)
            {
                return;
            }

            try
            {
                var path = Path.Combine(LangDir, $"{langCode}.json");
                if (!File.Exists(path))
                {
                    Console.WriteLine($"[LanguageManager] Missing lang file: {langCode}.json");
                    return;
                }
                var json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);
                _texts = Flatten(doc.RootElement);
                CurrentLang = langCode;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[LanguageManager] Load failed: {ex.Message}");
            }
        }

        // ★★★ 2. 新增：注入/清除覆盖的方法 ★★★
        public static void SetOverride(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (string.IsNullOrEmpty(value))
            {
                if (_overrides.ContainsKey(key)) _overrides.Remove(key);
            }
            else
            {
                _overrides[key] = value;
            }
        }

        public static void ClearOverrides() => _overrides.Clear();

        // [新增] 获取原始翻译值（这是基础逻辑）
        public static string GetOriginal(string key)
        {
            // 1. 查原始字典
            if (_texts.TryGetValue(key, out var val)) return val;

            // 2. [多设备] 额外显卡/网卡/硬盘（GPU2..GPU5 / NET2..NET5 / DISK2..DISK5）没有单独的
            //    语言包条目，这里按「把首选设备文案里的类别名换成带编号的名字」自动派生，
            //    9 份语言包因此不用为每台额外设备各写一遍（如 GPU使用率 → GPU2使用率）。
            if (TryDeriveMultiDeviceText(key, out string derived)) return derived;

            // 3. 没找到则回退到 Key 的后缀
            int dot = key.IndexOf('.');
            return dot >= 0 ? key[(dot + 1)..] : key;
        }

        /// <summary>
        /// [多设备] 从首选设备的文案派生额外设备的文案。
        ///
        /// 只处理 Items./Short.（形如 Items.GPU2.Load、Short.NET3.Down）与 Groups.（形如 Groups.DISK2）
        /// 两类键；类别只认 GPU/NET/DISK（额外设备只支持这三类），编号必须 ≥2。
        /// 首选设备的文案里若出现类别名（GPU使用率）就就地替换成 GPU2使用率；
        /// 若不含类别名（中文的「显存占用」）则在前面补上编号，避免与首选设备同名。
        /// </summary>
        private static bool TryDeriveMultiDeviceText(string key, out string derived)
        {
            derived = "";

            // Groups.GPU2 → 首选分组标题里把类别词换成带编号的词（🎮GPU → 🎮GPU2、🌐网络 → 🌐网络2）
            if (key.StartsWith("Groups.", StringComparison.OrdinalIgnoreCase))
            {
                string group = key.Substring("Groups.".Length);
                if (!TryParseDeviceToken(group, out string cat, out int index)) return false;
                if (!_texts.TryGetValue("Groups." + cat, out string? groupText) || string.IsNullOrEmpty(groupText)) return false;

                derived = RenameCategoryWord(groupText, cat, index);
                return true;
            }

            // Items.GPU2.Load / Short.NET3.Down
            int firstDot = key.IndexOf('.');
            if (firstDot <= 0) return false;
            string section = key.Substring(0, firstDot);
            bool isItems = string.Equals(section, "Items", StringComparison.OrdinalIgnoreCase);
            bool isShort = string.Equals(section, "Short", StringComparison.OrdinalIgnoreCase);
            if (!isItems && !isShort) return false;

            int secondDot = key.IndexOf('.', firstDot + 1);
            if (secondDot < 0) return false;

            string token = key.Substring(firstDot + 1, secondDot - firstDot - 1);
            if (!TryParseDeviceToken(token, out string category, out int idx)) return false;

            string leaf = key.Substring(secondDot + 1);
            if (!_texts.TryGetValue(section + "." + category + "." + leaf, out string? baseText) || string.IsNullOrEmpty(baseText)) return false;

            // 完整标签：文案里已有类别词（GPU使用率 / 磁盘温度）就地插编号；没有（上传 / 显存占用）
            // 就补上带编号的类别词（网络2上传 / GPU2显存占用），避免与首选设备同名。
            // 短标签（任务栏那几列）极短，只在本身已含类别词时插编号，否则保持原样
            // （额外设备按设计不出现在任务栏，这里只求不把列撑宽）。
            derived = isItems
                ? RenameCategoryWord(baseText, category, idx, insertWhenMissing: true)
                : RenameCategoryWord(baseText, category, idx, insertWhenMissing: false);
            return true;
        }

        /// <summary>[多设备] 把 token 解析成「类别 + 编号」，编号必须 ≥2。</summary>
        private static bool TryParseDeviceToken(string token, out string category, out int index)
        {
            category = "";
            index = 0;
            if (string.IsNullOrEmpty(token)) return false;

            foreach (string cat in MultiDeviceCategories)
            {
                if (token.Length <= cat.Length) continue;
                if (!token.StartsWith(cat, StringComparison.OrdinalIgnoreCase)) continue;

                string digits = token.Substring(cat.Length);
                if (digits.Length > 2 || !int.TryParse(digits, out int n) || n < 2) continue;

                category = cat;
                index = n;
                return true;
            }
            return false;
        }

        /// <summary>[多设备] 支持额外设备的类别（与 MultiDeviceKeys 的类别前缀一致）。</summary>
        private static readonly string[] MultiDeviceCategories = { "GPU", "NET", "DISK" };

        /// <summary>
        /// [多设备] 把文案里的类别词加上编号：GPU使用率 → GPU2使用率、磁盘温度 → 磁盘2温度。
        ///
        /// 类别词用当前语言里该分组的名字（去掉 emoji 前缀），这样中文得到「磁盘2」、
        /// 英文得到「Disk2」，而不会把英文的 "GPU Usage" 拼成 "网络2 Usage"。
        /// 文案里找不到类别词时：insertWhenMissing 为真就在最前面补上带编号的类别词
        /// （中文「显存占用」→ GPU2显存占用、「上传」→ 网络2上传），为假则原样返回。
        /// </summary>
        private static string RenameCategoryWord(string text, string category, int index, bool insertWhenMissing = false)
        {
            if (string.IsNullOrEmpty(text)) return insertWhenMissing ? CategoryWord(category) + index : text;

            string word = CategoryWord(category);
            int at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);

            // 优先按本地化分组词匹配（磁盘 / Disk）；中英混排时也可能只出现英文类别名（GPU）
            if (at < 0 && !string.Equals(word, category, StringComparison.OrdinalIgnoreCase))
                at = text.IndexOf(category, StringComparison.OrdinalIgnoreCase);

            if (at >= 0)
            {
                int len = text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0 ? word.Length : category.Length;
                int tail = at + len;

                // 吃掉紧跟的小写字母：俄语等语言里类别词有词尾变化（Диска 是「磁盘」的属格），
                // 直接插编号会得到 "Диск3а"。中文/日文是 Lo，char.IsLower 为 false，不会被误吃。
                while (tail < text.Length && char.IsLower(text[tail])) tail++;

                return text[..(at + len)] + index + text[tail..];
            }

            if (!insertWhenMissing) return text;

            // 前缀补类别词时，两个拉丁/西里尔单词直接拼接会读不出来（GPU2VRAM Use），补一个空格
            bool needSpace = text.Length > 0 && IsWesternLetter(word[^1]) && IsWesternLetter(text[0]);
            return word + index + (needSpace ? " " : "") + text;
        }

        /// <summary>
        /// [多设备] 当前语言下某个类别的叫法：取 Groups.XXX 去掉 emoji 与空白的文字部分，
        /// 缺失时退回类别缩写（GPU / NET / DISK）。NET 在中文里是「网络」、DISK 是「磁盘」。
        /// </summary>
        /// <summary>[多设备] 拉丁或西里尔字母（中文/日文假名不算，它们与字母之间不需要空格）。</summary>
        private static bool IsWesternLetter(char ch)
            => char.IsLetter(ch) && !(ch >= 0x3000 && ch <= 0x9FFF) && !(ch >= 0xAC00 && ch <= 0xD7AF);

        private static string CategoryWord(string category)
        {
            if (_texts.TryGetValue("Groups." + category, out string? groupText) && !string.IsNullOrEmpty(groupText))
            {
                // 分组名形如 "🎮GPU" / "🌐网络" / "💽Disk"：emoji 后面可能没有空格，
                // 因此从后往前收集「文字字符」，跳过 emoji、符号与空白。
                var chars = new System.Text.StringBuilder();
                for (int i = groupText.Length - 1; i >= 0; i--)
                {
                    char ch = groupText[i];
                    bool isWordChar = char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || char.IsWhiteSpace(ch);
                    if (!isWordChar) break;
                    chars.Insert(0, ch);
                }
                string word = chars.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(word)) return word;
            }
            return category;
        }
        public static string T(string key)         
        {
            // 1. 优先检查用户自定义覆盖
            if (_overrides.TryGetValue(key, out var overrideVal)) return UIUtils.Intern(overrideVal);

            // 2. 没有覆盖，就直接复用基础逻辑并驻留结果
            return UIUtils.Intern(GetOriginal(key));
        }

        // ★★★ 优化: Intern 驻留 Key 字符串，防止 Items.CPU.XXX 重复 ★★★
        private static Dictionary<string, string> Flatten(JsonElement element, string prefix = "")
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in element.EnumerateObject())
            {
                // 同样驻留 Key
                string fullKey = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var kv in Flatten(prop.Value, fullKey))
                        dict[kv.Key] = kv.Value;
                }
                else
                {
                    dict[UIUtils.Intern(fullKey)] = prop.Value.GetString() ?? "";
                }
            }
            return dict;
        }
    }
}