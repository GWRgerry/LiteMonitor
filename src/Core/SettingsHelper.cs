using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using LiteMonitor.src.Core;

namespace LiteMonitor
{
    public static class SettingsHelper
    {
        // Cache path
        private static readonly string _cachedPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
        private static readonly string _backupPath = Path.Combine(AppContext.BaseDirectory, "settings.json.bak");
        private static readonly string _tempPath = Path.Combine(AppContext.BaseDirectory, "settings.json.tmp");
        private static readonly object _ioLock = new object();
        public static string FilePath => _cachedPath;

        // Global block save lock
        public static bool GlobalBlockSave { get; set; } = false;

        public static Settings Load(bool forceReload = false)
        {
            // Note: The singleton instance management is kept in Settings.Load() facade
            // or handled by the caller. This method strictly loads from disk/creates default.
            
            Settings s;
            lock (_ioLock)
            {
                s = TryLoadFile(FilePath) ?? TryLoadFile(_backupPath) ?? new Settings();
            }

            if (s.GroupAliases == null) s.GroupAliases = new Dictionary<string, string>();

            // 存储监控崩溃护栏：崩过两次 DiskInfoToolkit 就自动关掉存储监控，
            // 避免用户每次开机都被第三方库的空引用崩掉（上游 #664/#582/#579）。
            StorageCrashGuard.Apply(s);

            // 1. Check if new install
            if (s.MonitorItems == null || s.MonitorItems.Count == 0)
            {
                s.InitDefaultItems();
                // Ensure TaskbarSortIndex has initial value
                foreach (var item in s.MonitorItems)
                {
                    if (item.TaskbarSortIndex == 0)
                        item.TaskbarSortIndex = item.SortIndex;
                }
            }
            else
            {
                // 2. Version check
                bool isLegacyConfig = s.MonitorItems.All(x => x.TaskbarSortIndex == 0);

                if (isLegacyConfig)
                {
                    s.RebuildAndMigrateSettings();
                }
                else
                {
                    s.CheckAndAppendMissingItems();
                }
            }

            // [Fix] Removed redundant SyncToLanguage call. 
            // Caller (AppActions.ApplyAllSettings) is responsible for syncing language state.
            // s.SyncToLanguage();
            
            // [Migration] 兼容老用户：如果未设置 PresetStyle (-1)，根据旧的 FontSize 推断  
            // 未来1.2.9几个版本后，将TaskbarPresetStyle 默认配置改成1即可
            if (s.TaskbarPresetStyle == -1)
            {
                // 9.0pt => 小字模式(0), 其他 => 大字模式(1)
                s.TaskbarPresetStyle = (Math.Abs(s.TaskbarFontSize - Settings.DEFAULT_TB_SIZE_REGULAR) < 0.1f) ? 0 : 1;
            }

            // [Migration] 任务栏显示位置：老配置里的 TaskbarAlignLeft=true 是历史默认值，不是用户选择。
            // 一次性改成新默认（右侧）并置位标记；之后用户在设置页选的「左侧」会被保留。
            if (!s.TaskbarAlignLeftMigrated)
            {
                s.TaskbarAlignLeft = TaskbarAlignMigration.ResolveAlignLeft(s.TaskbarAlignLeft, false);
                s.TaskbarAlignLeftMigrated = true;
            }

            s.InternAllStrings();
            
            return s;
        }

        public static void Save(this Settings settings)
        {
            if (GlobalBlockSave) return;

            try
            {
                var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                lock (_ioLock)
                {
                    AtomicWrite(json);
                }
            }
            catch
            {
                CleanupTempFile();
            }
        }

        public static void DeleteStoredSettings()
        {
            lock (_ioLock)
            {
                DeleteFileIfExists(FilePath);
                DeleteFileIfExists(_backupPath);
                DeleteFileIfExists(_tempPath);
            }
        }

        private static Settings? TryLoadFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;

                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<Settings>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch
            {
                return null;
            }
        }

        private static void AtomicWrite(string json)
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(_tempPath, json);

            if (File.Exists(FilePath))
            {
                try { File.Copy(FilePath, _backupPath, true); }
                catch { }
            }

            File.Move(_tempPath, FilePath, true);
        }

        private static void CleanupTempFile()
        {
            try
            {
                if (File.Exists(_tempPath)) File.Delete(_tempPath);
            }
            catch { }
        }

        private static void DeleteFileIfExists(string path)
        {
            if (File.Exists(path)) File.Delete(path);
        }

        public static void InitDefaultItems(this Settings settings)
        {
            settings.MonitorItems = new List<MonitorItemConfig>
            {
                // [1xx] Dashboard Items
                // [Taskbar] DASH items should appear at the END by default (SortIndex > 800)
                new MonitorItemConfig { Key = "DASH.HOST", SortIndex = 101, TaskbarSortIndex = 1100, VisibleInPanel = false, TaskbarLabel = " " },
                new MonitorItemConfig { Key = "DASH.Time", SortIndex = 102, TaskbarSortIndex = 1200, VisibleInPanel = false, TaskbarLabel = " " },
                new MonitorItemConfig { Key = "DASH.Uptime", SortIndex = 103, TaskbarSortIndex = 1300, VisibleInPanel = true, TaskbarLabel = " " },
                new MonitorItemConfig { Key = "DASH.IP",   SortIndex = 104, TaskbarSortIndex = 1400, VisibleInPanel = false, TaskbarLabel = " " },
               
                // [2xx] CPU
                new MonitorItemConfig { Key = "CPU.Load",  SortIndex = 201, VisibleInPanel = true, VisibleInTaskbar = true },
                new MonitorItemConfig { Key = "CPU.Temp",  SortIndex = 202, VisibleInPanel = true, VisibleInTaskbar = true },
                new MonitorItemConfig { Key = "CPU.Clock", SortIndex = 203, VisibleInPanel = false },
                new MonitorItemConfig { Key = "CPU.Power", SortIndex = 204, VisibleInPanel = false },
                // [New] CPU Voltage
                new MonitorItemConfig { Key = "CPU.Voltage", SortIndex = 205, VisibleInPanel = false },
                new MonitorItemConfig { Key = "CPU.Fan",   SortIndex = 206, VisibleInPanel = false },
                new MonitorItemConfig { Key = "CPU.Pump",  SortIndex = 207, VisibleInPanel = false },

                // [3xx] GPU
                new MonitorItemConfig { Key = "GPU.Load",  SortIndex = 301, VisibleInPanel = true, VisibleInTaskbar = true },
                new MonitorItemConfig { Key = "GPU.Temp",  SortIndex = 302, VisibleInPanel = true },
                new MonitorItemConfig { Key = "GPU.Clock", SortIndex = 303, VisibleInPanel = false },
                new MonitorItemConfig { Key = "GPU.Power", SortIndex = 304, VisibleInPanel = false },
                new MonitorItemConfig { Key = "GPU.Fan",   SortIndex = 305, VisibleInPanel = false },
                new MonitorItemConfig { Key = "GPU.VRAM",  SortIndex = 306, VisibleInPanel = true },

                // [4xx] HOST (MEM, FPS, MOBO, DISK Temp, CASE Fan)
                new MonitorItemConfig { Key = "MEM.Load",  SortIndex = 401, VisibleInPanel = true, VisibleInTaskbar = true },
                // [新增] 纯文本型内存项：已提交 / 虚拟内存，默认在面板显示、任务栏隐藏（文本较宽）
                new MonitorItemConfig { Key = TextMetrics.KeyMemCommitted, SortIndex = 406, VisibleInPanel = true, VisibleInTaskbar = false },
                new MonitorItemConfig { Key = TextMetrics.KeyMemVirtual,   SortIndex = 407, VisibleInPanel = true, VisibleInTaskbar = false },
                new MonitorItemConfig { Key = "FPS",       SortIndex = 402, VisibleInPanel = false },
                new MonitorItemConfig { Key = "MOBO.Temp", SortIndex = 403, VisibleInPanel = false },
                new MonitorItemConfig { Key = "DISK.Temp", SortIndex = 404, VisibleInPanel = false },
                new MonitorItemConfig { Key = "CASE.Fan",  SortIndex = 405, VisibleInPanel = false },
                
                // [5xx] BATTERY (New Group)
                new MonitorItemConfig { Key = "BAT.Percent", SortIndex = 501, VisibleInPanel = false, VisibleInTaskbar = false },
                new MonitorItemConfig { Key = "BAT.Power",   SortIndex = 502, VisibleInPanel = false },
                new MonitorItemConfig { Key = "BAT.Voltage", SortIndex = 503, VisibleInPanel = false },
                new MonitorItemConfig { Key = "BAT.Current", SortIndex = 504, VisibleInPanel = false },
                // [新增] 电池文本项：剩余可用时间 / 剩余容量，默认隐藏，勾选设置页开关后出现在面板
                new MonitorItemConfig { Key = TextMetrics.KeyBatRemain, SortIndex = 505, VisibleInPanel = false, VisibleInTaskbar = false },
                new MonitorItemConfig { Key = TextMetrics.KeyBatWh,     SortIndex = 506, VisibleInPanel = false, VisibleInTaskbar = false },

                // [6xx] DISK IO
                new MonitorItemConfig { Key = "DISK.Read", SortIndex = 601, VisibleInPanel = true },
                new MonitorItemConfig { Key = "DISK.Write",SortIndex = 602, VisibleInPanel = true },

                // [7xx] NET
                new MonitorItemConfig { Key = "NET.Up",    SortIndex = 701, VisibleInPanel = true, VisibleInTaskbar = true },
                new MonitorItemConfig { Key = "NET.Down",  SortIndex = 702, VisibleInPanel = true, VisibleInTaskbar = true },

                // [8xx] DATA
                new MonitorItemConfig { Key = "DATA.DayUp",  SortIndex = 801, VisibleInPanel = true },
                new MonitorItemConfig { Key = "DATA.DayDown",SortIndex = 802, VisibleInPanel = true },
            };

            // [多设备] 第 2 台及以后的显卡/网卡/硬盘：预登记 4 台（GPU2..GPU5 / NET2..NET5 / DISK2..DISK5），
            // 全部默认隐藏（面板与任务栏都不显示），用户需要时在设置页勾选。
            // 这些键必须进 GetStandardKeys() 白名单，否则 InternAllStrings 会把它们当孤儿删掉。
            //
            // 插入位置紧跟各自的同类项：CheckAndAppendMissingItems 会用「前一个邻居」做锚点，
            // 若统一追加到队尾，老用户升级后 GPU2 组会被插到 DATA.* 之后。
            InsertMultiDeviceItems(settings.MonitorItems, "GPU.VRAM");
            InsertMultiDeviceItems(settings.MonitorItems, "DISK.Write");
            InsertMultiDeviceItems(settings.MonitorItems, "NET.Down");
        }

        /// <summary>
        /// [多设备] 把某一类额外设备的预登记项插入到锚点键之后。
        /// </summary>
        private static void InsertMultiDeviceItems(List<MonitorItemConfig> items, string anchorKey)
        {
            int anchor = items.FindIndex(x => x.Key.Equals(anchorKey, StringComparison.OrdinalIgnoreCase));
            if (anchor < 0) return;

            string category = anchorKey.Substring(0, anchorKey.IndexOf('.'));
            var block = BuildMultiDeviceItems(category);
            if (block.Count == 0) return;

            items.InsertRange(anchor + 1, block);
        }

        /// <summary>
        /// [多设备] 生成某一类设备（GPU / NET / DISK）第 2..5 台的默认监控项。
        ///
        /// 默认全部隐藏：VisibleInPanel=false、VisibleInTaskbar=false。
        /// 任务栏一律不显示这类项（只在主面板与网页端显示）。
        /// 排序值紧跟各自的首选设备（基础 SortIndex + 设备序号 * 10）。
        /// </summary>
        private static List<MonitorItemConfig> BuildMultiDeviceItems(string category)
        {
            // 每类预登记的设备台数（第 2 台到第 5 台），与 MultiDeviceMaxExtra 默认值 4 对齐
            const int presetExtras = 4;

            // 各类设备要预登记的键（与首选设备的键一一对应）
            string[] baseKeys;
            switch (category)
            {
                case "GPU": baseKeys = new[] { "GPU.Load", "GPU.Temp", "GPU.Clock", "GPU.Power", "GPU.Fan", "GPU.VRAM" }; break;
                case "NET": baseKeys = new[] { "NET.Up", "NET.Down" }; break;
                case "DISK": baseKeys = new[] { "DISK.Read", "DISK.Write", "DISK.Temp" }; break;
                default: return new List<MonitorItemConfig>();
            }

            var list = new List<MonitorItemConfig>(presetExtras * baseKeys.Length);

            for (int i = 1; i <= presetExtras; i++)
            {
                string prefix = MultiDeviceKeys.DevicePrefix(category, i);
                foreach (var baseKey in baseKeys)
                {
                    int dot = baseKey.IndexOf('.');
                    if (dot <= 0) continue;

                    string suffix = baseKey.Substring(dot + 1);
                    int sortIndex = MultiDeviceKeys.KeySortIndex(baseKey, i);

                    list.Add(new MonitorItemConfig
                    {
                        Key = prefix + "." + suffix,
                        SortIndex = sortIndex,
                        // 默认隐藏是验收点：面板与任务栏都不显示
                        VisibleInPanel = false,
                        VisibleInTaskbar = false,
                        // 该项不参与任务栏，序号与面板保持一致即可
                        TaskbarSortIndex = sortIndex,
                    });
                }
            }

            return list;
        }
        // [Sync] 同步到语言设置
        // 作用：将配置中的组别名和监控项标签同步到语言管理器
        // 注意：这会清除所有当前的语言覆盖
        public static void SyncToLanguage(this Settings settings)
        {
            LanguageManager.ClearOverrides();
            if (settings.GroupAliases != null)
            {
                foreach (var kv in settings.GroupAliases)
                    LanguageManager.SetOverride(UIUtils.Intern("Groups." + kv.Key), kv.Value);
            }
            if (settings.MonitorItems != null)
            {
                foreach (var item in settings.MonitorItems)
                {
                    if (!string.IsNullOrEmpty(item.UserLabel))
                        LanguageManager.SetOverride(UIUtils.Intern("Items." + item.Key), item.UserLabel);
                    if (!string.IsNullOrEmpty(item.TaskbarLabel))
                        LanguageManager.SetOverride(UIUtils.Intern("Short." + item.Key), item.TaskbarLabel);
                }
            }
        }

        // Cache for standard keys to avoid repeated allocations
        private static readonly Lazy<HashSet<string>> _standardKeys = new Lazy<HashSet<string>>(() => 
        {
            var s = new Settings();
            s.InitDefaultItems();
            return new HashSet<string>(s.MonitorItems.Select(x => x.Key), StringComparer.OrdinalIgnoreCase);
        });

        public static HashSet<string> GetStandardKeys() => _standardKeys.Value;

        public static void InternAllStrings(this Settings settings)
        {
            if (settings.MonitorItems != null)
            {
                // [Cleanup] Remove Orphaned Items
                // Optimization: Use StandardKeys whitelist to avoid heavy allocations
                var whitelist = GetStandardKeys();
                var keysToRemove = new List<MonitorItemConfig>();

                foreach (var item in settings.MonitorItems)
                {
                    if (item == null) continue;
                    
                    item.Key = UIUtils.Intern(item.Key);
                    
                    // 1. Is it a standard item?
                    if (whitelist.Contains(item.Key)) continue;

                    // 2. Is it a valid Plugin item? 
                    // [Safety] 只要是 DASH. 开头，一律保留，防止误删用户自定义的简单插件
                    if (item.Key.StartsWith("DASH.", StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // 保留所有 DASH.*
                    }
                    keysToRemove.Add(item);
                }
                
                foreach (var orphan in keysToRemove)
                {
                    settings.MonitorItems.Remove(orphan);
                }
            }

            settings.PreferredDisk = UIUtils.Intern(settings.PreferredDisk);
            settings.LastAutoDisk = UIUtils.Intern(settings.LastAutoDisk);
            settings.PreferredNetwork = UIUtils.Intern(settings.PreferredNetwork);
            settings.LastAutoNetwork = UIUtils.Intern(settings.LastAutoNetwork);
            settings.PreferredGpu = UIUtils.Intern(settings.PreferredGpu);
            
            settings.PreferredCpuFan = UIUtils.Intern(settings.PreferredCpuFan);
            settings.PreferredCpuPump = UIUtils.Intern(settings.PreferredCpuPump);
            settings.PreferredCaseFan = UIUtils.Intern(settings.PreferredCaseFan);
            settings.PreferredMoboTemp = UIUtils.Intern(settings.PreferredMoboTemp);
            
            settings.TaskbarFontFamily = UIUtils.Intern(settings.TaskbarFontFamily);
        }

        public static void RebuildAndMigrateSettings(this Settings settings)
        {
            // 1. 获取最新版本的标准清单 (确保包含新版本增加的监控项)
            var temp = new Settings();
            temp.InitDefaultItems();
            var migratedList = temp.MonitorItems;

            // 2. 遍历新标准清单，回填用户的个性化设置
            // 同时构建标准键集合，用于后续过滤
            var standardKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            
            foreach (var newItem in migratedList)
            {
                standardKeys.Add(newItem.Key);

                var oldItem = settings.MonitorItems.FirstOrDefault(x => x.Key.Equals(newItem.Key, StringComparison.OrdinalIgnoreCase));
                if (oldItem != null)
                {
                    newItem.VisibleInPanel = oldItem.VisibleInPanel;
                    newItem.VisibleInTaskbar = oldItem.VisibleInTaskbar;
                    newItem.UserLabel = oldItem.UserLabel;
                    newItem.TaskbarLabel = oldItem.TaskbarLabel;
                    newItem.UnitPanel = oldItem.UnitPanel;
                    newItem.UnitTaskbar = oldItem.UnitTaskbar;
                }
                // 数据修复：老版本没有 TaskbarSortIndex，默认初始化
                if (newItem.TaskbarSortIndex == 0) newItem.TaskbarSortIndex = newItem.SortIndex;
            }

            // 3. [Fix] 找回插件项：追加 DASH 开头且不在标准列表中的配置
            // 必须过滤掉 DASH.HOST/DASH.Time 等标准项，否则会重复！
            migratedList.AddRange(settings.MonitorItems
                .Where(x => x.Key.StartsWith("DASH.", StringComparison.OrdinalIgnoreCase) && !standardKeys.Contains(x.Key))
                .Select(x => { 
                    if (x.TaskbarSortIndex == 0) x.TaskbarSortIndex = x.SortIndex; 
                    return x; 
                }));

            settings.MonitorItems = migratedList;
        }

        public static void CheckAndAppendMissingItems(this Settings settings)
        {
            var temp = new Settings();
            temp.InitDefaultItems();
            var defaultList = temp.MonitorItems;
            
            // 找出缺失项 (保持 DefaultList 的相对顺序)
            var newItems = defaultList
                .Where(std => !settings.MonitorItems.Any(usr => usr.Key.Equals(std.Key, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (newItems.Count == 0) return;

            bool listChanged = false;

            foreach (var newItem in newItems)
            {
                // [智能锚点逻辑]
                // 不使用硬编码的 SortIndex，而是寻找该项在 DefaultList 中的"前一个邻居" (Anchor)
                // 如果用户把邻居移到了别处，新项会紧随其后。
                
                MonitorItemConfig? anchor = null;
                int myDefIdx = defaultList.FindIndex(x => x.Key == newItem.Key);
                
                // 往前回溯寻找最近的有效锚点
                for (int k = myDefIdx - 1; k >= 0; k--)
                {
                    var prevKey = defaultList[k].Key;
                    var existing = settings.MonitorItems.FirstOrDefault(x => x.Key.Equals(prevKey, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        anchor = existing;
                        break;
                    }
                }

                // === A. Panel SortIndex ===
                int targetIndex;
                if (anchor != null)
                {
                    targetIndex = anchor.SortIndex + 1;
                }
                else
                {
                    // 没锚点 (说明是队首)，插在当前最小值前面
                    int min = settings.MonitorItems.Count > 0 ? settings.MonitorItems.Min(x => x.SortIndex) : 0;
                    targetIndex = min - 1;
                }

                // 挤开后续项
                foreach (var item in settings.MonitorItems.Where(x => x.SortIndex >= targetIndex))
                    item.SortIndex++;
                
                newItem.SortIndex = targetIndex;

                // === B. Taskbar SortIndex ===
                int targetTbIndex;
                if (anchor != null)
                {
                    targetTbIndex = anchor.TaskbarSortIndex + 1;
                }
                else
                {
                    // [Fix] 没锚点 (如 DASH 这种排在队首的) 或锚点未开启任务栏
                    // 策略：看该项在 Default 中的原始意图。
                    // 如果 Default 中 TaskbarSortIndex 很大 (>1000)，说明意图是放后面 -> 插在 Max + 1
                    // 如果 Default 中 TaskbarSortIndex 很小 (<1000)，说明意图是放前面 -> 插在 Min - 1
                    
                    var validItems = settings.MonitorItems.Where(x => x.TaskbarSortIndex != 0).ToList();
                    
                    if (newItem.TaskbarSortIndex > 1000)
                    {
                        // 意图：放后面
                        int max = validItems.Count > 0 ? validItems.Max(x => x.TaskbarSortIndex) : 0;
                        targetTbIndex = max + 1;
                    }
                    else
                    {
                        // 意图：放前面
                        int min = validItems.Count > 0 ? validItems.Min(x => x.TaskbarSortIndex) : 1;
                        targetTbIndex = min - 1;
                        if (targetTbIndex == 0) targetTbIndex = -1; // 避开 0
                    }
                }

                foreach (var item in settings.MonitorItems.Where(x => x.TaskbarSortIndex >= targetTbIndex))
                    item.TaskbarSortIndex++;

                newItem.TaskbarSortIndex = targetTbIndex;

                settings.MonitorItems.Add(newItem);
                listChanged = true;
            }

            if (listChanged)
            {
                settings.MonitorItems = settings.MonitorItems.OrderBy(x => x.SortIndex).ToList();
            }
        }

        public static Settings.TBStyle GetStyle(this Settings settings)
        {
            // 如果开启了自定义布局，完全使用自定义参数
            if (settings.TaskbarCustomLayout) return new Settings.TBStyle {
                Font = settings.TaskbarFontFamily, Size = settings.TaskbarFontSize, Bold = settings.TaskbarFontBold,
                Gap = settings.TaskbarItemSpacing, Inner = settings.TaskbarInnerSpacing, VOff = settings.TaskbarVerticalPadding
            };

            // 如果未开启自定义布局，使用标准布局参数
            bool isSmall = settings.TaskbarPresetStyle == 0; // 0 = Regular/Small, 1 = Bold/Big

            return new Settings.TBStyle {
                Font = Settings.DEFAULT_TB_FONT, 
                Size = isSmall ? Settings.DEFAULT_TB_SIZE_REGULAR : Settings.DEFAULT_TB_SIZE_BOLD,
                Bold = !isSmall,
                Gap = Settings.DEFAULT_TB_GAP, 
                Inner = isSmall ? Settings.DEFAULT_TB_INNER_REGULAR : Settings.DEFAULT_TB_INNER_BOLD, 
                VOff = Settings.DEFAULT_TB_VOFF 
            };
        }

        /// <summary>
        /// 设置页的电池开关被点击后，把开关状态回写到两个电池文本项的可见性。
        /// 只在用户主动勾选/取消时调用；配置加载时不要调用（改用 SyncBatteryTextSwitchesFromItems），
        /// 以免覆盖用户在「显示项」页手动设置的可见性。
        /// </summary>
        public static void SyncBatteryTextVisibility(this Settings settings)
        {
            if (settings?.MonitorItems == null) return;
            Apply(settings, TextMetrics.KeyBatRemain, settings.BatteryShowRemain);
            Apply(settings, TextMetrics.KeyBatWh, settings.BatteryShowWh);

            static void Apply(Settings s, string key, bool visible)
            {
                var item = s.MonitorItems.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (item == null) return;
                item.VisibleInPanel = visible;
                // 文本较宽，任务栏默认不显示；如需任务栏显示走设置页的显示项排序
                if (!visible) item.VisibleInTaskbar = false;
            }
        }

        /// <summary>
        /// 配置加载后调用：以 MonitorItems 的可见性为准反推两个开关，保证设置页开关与实际显示一致。
        /// 「显示项」页是可见性的唯一权威来源，开关只是它的快捷入口。
        /// </summary>
        public static void SyncBatteryTextSwitchesFromItems(this Settings settings)
        {
            if (settings?.MonitorItems == null) return;
            settings.BatteryShowRemain = IsVisible(settings, TextMetrics.KeyBatRemain);
            settings.BatteryShowWh = IsVisible(settings, TextMetrics.KeyBatWh);

            static bool IsVisible(Settings s, string key)
            {
                var item = s.MonitorItems.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                return item != null && (item.VisibleInPanel || item.VisibleInTaskbar);
            }
        }

        public static bool IsAnyEnabled(this Settings settings, string keyPrefix)
        {
            return settings.MonitorItems.Any(x => x.Key.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase) && (x.VisibleInPanel || x.VisibleInTaskbar));
        }

        /// <summary>
        /// 上限学习总开关。false 时 UpdateMaxRecord 直接返回，不再按实测峰值上调任何上限。
        /// </summary>
        public static bool IsMaxLearningEnabled(this Settings settings)
        {
            return settings != null && settings.MaxLearnEnabled;
        }

        /// <summary>
        /// 该上限键是否被用户锁定（锁定后不参与自动学习）。
        /// </summary>
        public static bool IsMaxLocked(this Settings settings, string key)
        {
            if (settings?.LockedMaxKeys == null || string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < settings.LockedMaxKeys.Count; i++)
            {
                if (string.Equals(settings.LockedMaxKeys[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 设置/取消某个上限键的锁定状态；返回值表示调用后是否处于锁定。
        /// </summary>
        public static bool SetMaxLocked(this Settings settings, string key, bool locked)
        {
            if (settings == null || string.IsNullOrEmpty(key)) return false;
            settings.LockedMaxKeys ??= new List<string>();

            int idx = -1;
            for (int i = 0; i < settings.LockedMaxKeys.Count; i++)
            {
                if (string.Equals(settings.LockedMaxKeys[i], key, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            }

            if (locked)
            {
                if (idx < 0) settings.LockedMaxKeys.Add(key);
            }
            else if (idx >= 0)
            {
                settings.LockedMaxKeys.RemoveAt(idx);
            }
            return locked;
        }

        public static void UpdateMaxRecord(this Settings settings, string key, float val)
        {
            // 总开关关闭或该项已被锁定：不学习，只用手动填写/历史值
            if (!settings.IsMaxLearningEnabled()) return;
            if (settings.IsMaxLocked(key)) return;

            // [多设备] GPU2.Clock / NET2.Up / DISK2.Temp … 归一到首选设备的键，
            // 否则额外设备的实测峰值永远学不到，进度条会因为 max 缺失恒为 0。
            string maxKey = MultiDeviceKeys.NormalizeMaxKey(key);
            if (!string.Equals(maxKey, key, StringComparison.OrdinalIgnoreCase))
            {
                if (settings.IsMaxLocked(maxKey)) return;
                key = maxKey;
            }

            bool changed = false;
            if (val <= 0 || float.IsNaN(val) || float.IsInfinity(val)) return;
            
            if (key.Contains("Clock") && val > 10000) return; 
            if (key.Contains("Power") && val > 1000) return;
            if ((key.Contains("Fan") || key.Contains("Pump")) && val > 10000) return;
            if (key.Contains("Voltage") && val > 100) return;
            if (key.Contains("Current") && val > 100) return;

            if (key == "CPU.Power" && val > settings.RecordedMaxCpuPower) { settings.RecordedMaxCpuPower = val; changed = true; }
            else if (key == "CPU.Clock" && val > settings.RecordedMaxCpuClock) { settings.RecordedMaxCpuClock = val; changed = true; }
            else if (key == "GPU.Power" && val > settings.RecordedMaxGpuPower) { settings.RecordedMaxGpuPower = val; changed = true; }
            else if (key == "GPU.Clock" && val > settings.RecordedMaxGpuClock) { settings.RecordedMaxGpuClock = val; changed = true; }
            
            else if (key == "CPU.Fan" && val > settings.RecordedMaxCpuFan) { settings.RecordedMaxCpuFan = val; changed = true; }
            else if (key == "CPU.Pump" && val > settings.RecordedMaxCpuPump) { settings.RecordedMaxCpuPump = val; changed = true; }
            else if (key == "GPU.Fan" && val > settings.RecordedMaxGpuFan) { settings.RecordedMaxGpuFan = val; changed = true; }
            else if (key == "CASE.Fan" && val > settings.RecordedMaxChassisFan) { settings.RecordedMaxChassisFan = val; changed = true; }

            // 电压/电流/电池功率原本写死在 MetricUtils 里，现在也纳入学习与手动上限
            else if (key == "CPU.Voltage" && val > settings.RecordedMaxCpuVoltage) { settings.RecordedMaxCpuVoltage = val; changed = true; }
            else if (key == "BAT.Power" && val > settings.RecordedMaxBatPower) { settings.RecordedMaxBatPower = val; changed = true; }
            else if (key == "BAT.Voltage" && val > settings.RecordedMaxBatVoltage) { settings.RecordedMaxBatVoltage = val; changed = true; }
            else if (key == "BAT.Current" && val > settings.RecordedMaxBatCurrent) { settings.RecordedMaxBatCurrent = val; changed = true; }

            if (changed && (DateTime.Now - settings.LastAutoSaveTime).TotalSeconds > 30)
            {
                settings.Save();
                settings.LastAutoSaveTime = DateTime.Now;
            }
        }
    }
}
