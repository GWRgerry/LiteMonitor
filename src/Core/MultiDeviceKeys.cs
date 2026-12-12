using System;
using System.Collections.Generic;
using System.Globalization;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 多设备扩展出来的监控键及其默认排序值。
    /// </summary>
    public readonly struct ExpandedKey
    {
        public ExpandedKey(string key, int sortIndex)
        {
            Key = key;
            SortIndex = sortIndex;
        }

        /// <summary>监控项 Key，如 GPU2.Load。</summary>
        public string Key { get; }

        /// <summary>主面板默认排序值（同类设备内紧跟首选设备）。</summary>
        public int SortIndex { get; }
    }

    /// <summary>
    /// 多硬件同时显示（上游 #667 第 4 条）的键规则。
    ///
    /// 约定：首选设备沿用旧键（GPU.Load / NET.Up / DISK.Read），
    /// 第 2 台及以后的设备依次为 GPU2.* / GPU3.* …、NET2.* …、DISK2.* …
    /// （编号从 2 开始，即设备序号 1 对应 GPU2）。
    ///
    /// 这里全部是纯字符串/数值计算，不碰硬件对象，便于回归工程直接引用。
    /// </summary>
    public static class MultiDeviceKeys
    {
        /// <summary>每类设备额外生成项数的硬上限，避免多盘阵列把列表撑爆。</summary>
        public const int MaxExtraHardLimit = 8;

        /// <summary>支持多设备扩展的三类设备前缀。</summary>
        private static readonly string[] _categories = { "GPU", "NET", "DISK" };

        /// <summary>
        /// 各类基础键的默认 SortIndex（与 SettingsHelper.InitDefaultItems 的键序保持一致）。
        /// 额外设备的排序值 = 基础值 + 设备序号 * 10，从而紧跟首选设备之后，
        /// 且不会与其它类别的现有键序冲突（GPU 3xx / DISK 6xx / NET 7xx）。
        ///
        /// 注意：DISK.Temp 在默认列表里属于 HOST 组（404），但额外硬盘的温度项归入
        /// DISK 段（603），否则 DISK2 组会插到 HOST 与 BAT 之间，分组顺序看起来错位。
        /// </summary>
        private static readonly Dictionary<string, int> _baseSortIndexes = new(StringComparer.OrdinalIgnoreCase)
        {
            { "GPU.Load",  301 },
            { "GPU.Temp",  302 },
            { "GPU.Clock", 303 },
            { "GPU.Power", 304 },
            { "GPU.Fan",   305 },
            { "GPU.VRAM",  306 },
            { "DISK.Read",  601 },
            { "DISK.Write", 602 },
            { "DISK.Temp",  603 },
            { "NET.Up",   701 },
            { "NET.Down", 702 },
        };

        // 各显卡的显存总量（GB），键为设备前缀（GPU2 / GPU3 …）。
        // 首选显卡仍走 Settings.DetectedGpuVramTotalGB，这里只存额外显卡，
        // 避免「容量显示模式」下第二张卡按第一张卡的显存总量换算。
        private static readonly Dictionary<string, double> _vramTotalsGB = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object _vramLock = new object();

        /// <summary>
        /// 每类设备允许的额外设备上限（不考虑实际设备数量）。
        /// 总开关关闭时返回 0，调用点据此保持旧版行为、不产生任何额外开销。
        /// </summary>
        public static int ResolveExtraLimit(Settings? cfg)
        {
            if (cfg == null || !cfg.MultiDeviceEnabled) return 0;
            return Math.Clamp(cfg.MultiDeviceMaxExtra, 0, MaxExtraHardLimit);
        }

        /// <summary>
        /// 按「实际可用设备数」与设置里的上限求最终要生成几个额外设备项。
        /// 例：2 张显卡、上限 4 → 1（只生成 GPU2）。
        /// </summary>
        public static int ResolveExtraCount(Settings? cfg, int availableDevices)
        {
            int limit = ResolveExtraLimit(cfg);
            if (limit <= 0) return 0;

            int byDevices = availableDevices - 1;
            if (byDevices < 0) byDevices = 0;
            return Math.Clamp(Math.Min(limit, byDevices), 0, MaxExtraHardLimit);
        }

        /// <summary>
        /// 纯数值重载：不依赖 Settings，便于回归工程直接测边界。
        /// </summary>
        public static int ResolveExtraCount(bool enabled, int maxExtra, int availableDevices)
        {
            if (!enabled) return 0;

            int byConfig = Math.Clamp(maxExtra, 0, MaxExtraHardLimit);
            int byDevices = availableDevices - 1;
            if (byDevices < 0) byDevices = 0;
            return Math.Min(byConfig, byDevices);
        }

        /// <summary>
        /// 设备键前缀：deviceIndex 为 0 时返回类别本身（首选设备，如 "GPU"），
        /// 为 1 时返回 "GPU2"、2 时返回 "GPU3"（即设备序号 + 1）。
        /// 传入的 category 必须是基础类别（GPU / NET / DISK），不要带数字。
        /// </summary>
        public static string DevicePrefix(string category, int deviceIndex)
        {
            if (string.IsNullOrEmpty(category)) return "";
            if (deviceIndex <= 0) return category;
            return category + (deviceIndex + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 解析多设备键：首段匹配 ^(GPU|NET|DISK)([2-9])$ 时返回 true，
        /// category 为规范化的类别（大写），deviceIndex 为设备序号（1 表示第 2 台设备）。
        /// </summary>
        public static bool TryParseMultiDeviceKey(string? key, out string category, out int deviceIndex)
        {
            category = "";
            deviceIndex = 0;
            if (string.IsNullOrEmpty(key)) return false;

            // 先按「首段长度 + 末位字符」在原串上直接判断，命中才取子串：
            // 这个函数在采集层每 tick 会被调用很多次，而绝大多数键（CPU.Load、DISK.Read…）
            // 都在这里就被排除，避免为它们各分配一个 Substring。
            int dot = key.IndexOf('.');
            int headLength = dot > 0 ? dot : key.Length;
            if (headLength < 4) return false;

            char last = key[headLength - 1];
            if (last < '2' || last > '9') return false;

            string cat = NormalizeCategory(key.Substring(0, headLength - 1));
            if (cat.Length == 0) return false;

            category = cat;
            deviceIndex = last - '1';
            return true;
        }

        /// <summary>是否为额外设备的监控键（GPU2.Load / NET3.Down / DISK2.Temp …）。</summary>
        public static bool IsMultiDeviceKey(string? key)
            => TryParseMultiDeviceKey(key, out _, out _);

        /// <summary>
        /// 取键对应的设备序号：首选设备/普通键返回 0，GPU2 返回 1，GPU9 返回 8。
        /// </summary>
        public static int DeviceIndexOfKey(string? key)
            => TryParseMultiDeviceKey(key, out _, out int index) ? index : 0;

        /// <summary>
        /// 取键的设备类别（GPU / NET / DISK）；普通键返回空串。
        /// </summary>
        public static string CategoryOfKey(string? key)
            => TryParseMultiDeviceKey(key, out string category, out _) ? category : "";

        /// <summary>取键的最后一段（"DISK2.Temp" → "Temp"）。</summary>
        public static string LeafOfKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            int dot = key.LastIndexOf('.');
            return dot >= 0 && dot < key.Length - 1 ? key.Substring(dot + 1) : key;
        }

        /// <summary>取键的首段（"GPU2.Load" → "GPU2"）。</summary>
        public static string HeadOfKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            int dot = key.IndexOf('.');
            return dot > 0 ? key.Substring(0, dot) : key;
        }

        /// <summary>
        /// 把首选设备的键换算成指定设备的键：RebaseKey("GPU.Load", 1) → "GPU2.Load"。
        /// deviceIndex 为 0 或不是 GPU/NET/DISK 键时原样返回。
        /// </summary>
        public static string RebaseKey(string? baseKey, int deviceIndex)
        {
            if (string.IsNullOrEmpty(baseKey) || deviceIndex <= 0) return baseKey ?? "";

            int dot = baseKey.IndexOf('.');
            if (dot <= 0 || dot >= baseKey.Length - 1) return baseKey;

            string category = NormalizeCategory(baseKey.Substring(0, dot));
            if (category.Length == 0) return baseKey;

            return DevicePrefix(category, deviceIndex) + baseKey.Substring(dot);
        }

        /// <summary>
        /// 额外设备键的默认排序值 = 标准键的基础 SortIndex + 设备序号 * 10。
        /// 不认识的键返回 0（调用方应保留原 SortIndex）。
        /// </summary>
        public static int KeySortIndex(string standardKey, int deviceIndex)
        {
            if (string.IsNullOrEmpty(standardKey)) return 0;
            if (!_baseSortIndexes.TryGetValue(standardKey, out int baseIndex)) return 0;
            return baseIndex + Math.Max(0, deviceIndex) * 10;
        }

        /// <summary>
        /// 把「上限学习」用的键归一到首选设备：GPU2.Clock → GPU.Clock。
        /// 这样额外设备也能共用同一份学习上限（异构双卡会略有偏差，
        /// 但比完全拿不到上限、进度条恒满更接近真实）。
        /// 非多设备键原样返回。
        /// </summary>
        public static string NormalizeMaxKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return key ?? "";
            if (!TryParseMultiDeviceKey(key, out string category, out _)) return key;

            int dot = key.IndexOf('.');
            return dot > 0 ? category + key.Substring(dot) : category;
        }

        /// <summary>
        /// 用户是否真的勾选了某一类的额外设备项（面板或任务栏可见）。
        ///
        /// 这是「默认不增加任何采集开销」的关键：MultiDeviceEnabled 默认打开，
        /// 若只按开关判断，默认配置下就会去轮询所有额外硬盘/网卡，白白唤醒休眠盘。
        /// </summary>
        public static bool HasEnabledExtraItems(Settings? cfg, string category)
        {
            if (cfg?.MonitorItems == null || string.IsNullOrEmpty(category)) return false;

            // 总开关关闭时必须立刻返回 false：用户之前勾选过的额外项仍然留在配置里，
            // 只看可见性会让「关掉开关」后照样去轮询第二块盘/第二张卡，违背
            // 「关掉时行为与旧版完全一致」的约定。
            if (!cfg.MultiDeviceEnabled) return false;

            foreach (var item in cfg.MonitorItems)
            {
                if (item == null || string.IsNullOrEmpty(item.Key)) continue;
                if (!item.VisibleInPanel && !item.VisibleInTaskbar) continue;
                if (!TryParseMultiDeviceKey(item.Key, out string cat, out _)) continue;
                if (string.Equals(cat, category, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 某个具体的多设备键当前是否被用户勾选（面板或任务栏可见）。
        ///
        /// 非多设备键一律返回 true —— 它们不受多设备开关约束，调用方可以直接取值。
        /// 取值层用它在入口处拦住「没勾选的额外设备」：网页端是按「有没有值」决定
        /// 是否显示的，只要采集层还返回残留读数，用户勾了 DISK2 之后未勾选的 DISK3
        /// 也会跟着冒出来。
        /// </summary>
        public static bool IsDeviceItemEnabled(Settings? cfg, string? key)
        {
            // 非多设备键：不受任何约束（TryParse 的常见拒绝路径零分配）
            if (!TryParseMultiDeviceKey(key, out string category, out int deviceIndex)) return true;

            if (cfg?.MonitorItems == null) return false;
            if (!cfg.MultiDeviceEnabled) return false;

            // 同一台设备的任意一项被勾选，就算这台设备启用了（GPU2.Load 与 GPU2.Temp 共用一个序号）。
            foreach (var item in cfg.MonitorItems)
            {
                if (item == null || string.IsNullOrEmpty(item.Key)) continue;
                if (!item.VisibleInPanel && !item.VisibleInTaskbar) continue;
                if (!TryParseMultiDeviceKey(item.Key, out string cat, out int index)) continue;
                if (index == deviceIndex && string.Equals(cat, category, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 取某一类设备中用户实际勾选（面板或任务栏可见）的设备序号集合。
        ///
        /// 采集层用它来只更新被监控的那几台设备：用户勾了 DISK2 就刷新第 2 块盘，
        /// 没勾的盘一律不碰，避免把休眠中的机械盘反复唤醒。
        ///
        /// 不做缓存：缓存键无法区分「同样勾了 1 个额外项、但序号不同」的两份配置，
        /// 会读到别人的集合。开销本身可控（TryParseMultiDeviceKey 的常见拒绝路径零分配）。
        /// </summary>
        public static HashSet<int> GetEnabledDeviceIndexes(Settings? cfg, string category)
        {
            var set = new HashSet<int>();
            if (cfg?.MonitorItems == null || string.IsNullOrEmpty(category)) return set;

            // 同上：总开关关闭时不允许任何额外设备被采集
            if (!cfg.MultiDeviceEnabled) return set;

            foreach (var item in cfg.MonitorItems)
            {
                if (item == null || string.IsNullOrEmpty(item.Key)) continue;
                if (!item.VisibleInPanel && !item.VisibleInTaskbar) continue;
                if (!TryParseMultiDeviceKey(item.Key, out string cat, out int index)) continue;
                if (string.Equals(cat, category, StringComparison.OrdinalIgnoreCase)) set.Add(index);
            }
            return set;
        }

        /// <summary>
        /// 多设备启用状态的轻量签名（GPU/NET/DISK 三类是否勾选 + 上限）。
        /// 取值服务逐帧比较它来判断要不要重建传感器映射。
        /// </summary>
        public static string BuildEnabledSignature(Settings? cfg)
        {
            int limit = ResolveExtraLimit(cfg);

            // 总开关关闭时不允许额外采集：无论用户之前勾选过哪些额外项，
            // 签名都要回到「全 0」，否则关掉开关后仍会去轮询第二块盘/第二张卡。
            if (limit <= 0) return "0000";

            string g = HasEnabledExtraItems(cfg, "GPU") ? "1" : "0";
            string n = HasEnabledExtraItems(cfg, "NET") ? "1" : "0";
            string d = HasEnabledExtraItems(cfg, "DISK") ? "1" : "0";
            return g + n + d + limit.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 记录某张额外显卡的显存总量（GB），供「容量显示模式」换算用。
        /// 只对多设备键生效，首选显卡继续用 Settings.DetectedGpuVramTotalGB。
        /// </summary>
        public static void SetVramTotalGB(string? key, double totalGB)
        {
            if (string.IsNullOrEmpty(key) || !(totalGB > 0)) return;
            if (!TryParseMultiDeviceKey(key, out _, out _)) return;

            string head = HeadOfKey(key);
            if (head.Length == 0) return;

            lock (_vramLock) _vramTotalsGB[head] = totalGB;
        }

        /// <summary>取某张额外显卡记录的显存总量（GB）；没有记录时返回 false。</summary>
        public static bool TryGetVramTotalGB(string? key, out double totalGB)
        {
            totalGB = 0;
            if (string.IsNullOrEmpty(key)) return false;
            if (!TryParseMultiDeviceKey(key, out _, out _)) return false;

            string head = HeadOfKey(key);
            if (head.Length == 0) return false;

            lock (_vramLock) return _vramTotalsGB.TryGetValue(head, out totalGB) && totalGB > 0;
        }

        /// <summary>
        /// 为每个基础键生成「基础键 + 额外设备键」列表，并给出默认 SortIndex。
        ///
        /// 只有 GPU / NET / DISK 三类会展开，其它键（CPU.* / BAT.* / DATA.* …）原样返回。
        /// sortIndexOf 用于取基础键当前的 SortIndex；传 null 时用内置的默认键序表。
        /// </summary>
        public static List<ExpandedKey> ExpandKeys(IEnumerable<string>? baseKeys, int extras, Func<string, int>? sortIndexOf = null)
        {
            var result = new List<ExpandedKey>();
            if (baseKeys == null) return result;

            int count = Math.Clamp(extras, 0, MaxExtraHardLimit);

            foreach (var key in baseKeys)
            {
                if (string.IsNullOrEmpty(key)) continue;

                int baseSort = sortIndexOf != null ? sortIndexOf(key) : KeySortIndex(key, 0);
                result.Add(new ExpandedKey(key, baseSort));

                if (count <= 0) continue;

                int dot = key.IndexOf('.');
                if (dot <= 0 || dot >= key.Length - 1) continue;

                string category = NormalizeCategory(key.Substring(0, dot));
                if (category.Length == 0) continue;

                string suffix = key.Substring(dot + 1);
                for (int i = 1; i <= count; i++)
                {
                    string extraKey = DevicePrefix(category, i) + "." + suffix;
                    int extraSort = sortIndexOf != null ? baseSort + i * 10 : KeySortIndex(key, i);
                    result.Add(new ExpandedKey(extraKey, extraSort));
                }
            }

            return result;
        }

        /// <summary>把类别名规范化成大写标准形式；不认识时返回空串。</summary>
        private static string NormalizeCategory(string? category)
        {
            if (string.IsNullOrEmpty(category)) return "";
            for (int i = 0; i < _categories.Length; i++)
            {
                if (string.Equals(_categories[i], category, StringComparison.OrdinalIgnoreCase))
                    return _categories[i];
            }
            return "";
        }
    }
}
