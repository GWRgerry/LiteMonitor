using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibreHardwareMonitor.Hardware;
using LiteMonitor.src.Core;

namespace LiteMonitor.src.SystemServices
{
    public class DiskManager
    {
        // ★★★ [新增] 2. 记录每个硬盘最后一次活跃的时间 (用于判断是否深睡)
        private Dictionary<IHardware, DateTime> _diskLastActiveTime = new Dictionary<IHardware, DateTime>();
        // 磁盘智能缓存
        private IHardware? _cachedDiskHw;
        private DateTime _lastDiskScan = DateTime.MinValue;
        // ★★★ [新增] 静态缓存：避免 DriveInfo 重复创建 ★★★
        private static readonly Dictionary<string, DriveInfo> _driveInfoCache = new();

        // [多硬盘] 枚举到的全部物理盘（按枚举顺序），额外盘序号由它推导：
        // 去掉首选盘后的第 1 个就是 DISK2。只在用户勾选了额外盘时才维护。
        private readonly List<IHardware> _allDisks = new();
        // 当前配置里的首选盘名称，用于在读取时把首选盘从额外盘序列里剔除
        private string _preferredDiskName = "";

        public void ClearCache()
        {
            _diskLastActiveTime.Clear();
            _cachedDiskHw = null;
            lock (_allDisks) _allDisks.Clear();
            _preferredDiskName = "";
            // 可以选择清理 DriveInfo 缓存，也可以保留（因为它通常不变）
            _driveInfoCache.Clear();
        }

        // ===========================================================
        // 更新逻辑 (原 UpdateAll 中的部分)
        // ===========================================================
        public void ProcessUpdate(IHardware hw, Settings cfg, bool isSlowScanTick, bool needDiskBgScan)
        {
            // [多硬盘] 先按枚举顺序登记物理盘。设备序号要靠「去掉首选盘后的第 N 个」推导，
            // 所以首选盘本身也必须登记进来；只在用户勾选了额外盘时才维护，默认零开销。
            RegisterDiskOrdinal(hw, cfg);

            // 1. 严格遵守首选磁盘锁定
            if (!string.IsNullOrEmpty(cfg.PreferredDisk) && 
                !hw.Name.Equals(cfg.PreferredDisk, StringComparison.OrdinalIgnoreCase))
            {
                // [多硬盘] 不是首选盘：仅当用户勾选了额外盘时才参与采集，
                // 且完全不触碰上面的首选盘逻辑，首选盘的取值路径保持原样。
                ProcessExtraDisk(hw, cfg);
                return;
            }

            // 初始化活跃时间记录
            if (!_diskLastActiveTime.ContainsKey(hw)) _diskLastActiveTime[hw] = DateTime.Now;

            // 判断是否是当前 UI 上显示的那个盘
            bool isTarget = (_cachedDiskHw != null && hw == _cachedDiskHw) ||
                            (hw.Name == cfg.LastAutoDisk) ||
                            (hw.Name == cfg.PreferredDisk);
            
            bool shouldUpdate = false;
            double idleMinutes = (DateTime.Now - _diskLastActiveTime[hw]).TotalMinutes;

            // === 🧠 智能退避核心逻辑 ===
            if (isTarget)
            {
                shouldUpdate = true;
            }
            else
            {
                // [多硬盘] 这块盘若归「额外盘」逻辑管（用户勾选了 DISK2.* 之类），
                // 就交给它按设备序号处理，避免同一块盘被两条路径各更新一次。
                // 未勾选任何额外盘时它返回 false，下面的原有退避逻辑完全不变。
                if (ProcessExtraDisk(hw, cfg)) return;

                // B. 如果是后台盘（比如你的 E 盘）：
                if (idleMinutes > 5) shouldUpdate = false; // [💤 深睡模式]
                else if (idleMinutes > 1) { if (needDiskBgScan) shouldUpdate = true; } // [❄️ 冷却模式]
                else { if (isSlowScanTick) shouldUpdate = true; } // [🔥 活跃模式]
            }

            // 执行更新
            if (shouldUpdate)
            {
                hw.Update();
                // ★★★ 检查是否有流量，如果有，重置活跃计时器 ★★★
                bool hasTraffic = false;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType == SensorType.Throughput && s.Value.HasValue && s.Value.Value > 1024) // > 1KB/s
                    {
                        hasTraffic = true;
                        break;
                    }
                }
                if (hasTraffic) _diskLastActiveTime[hw] = DateTime.Now;
            }
        }

        /// <summary>
        /// [多硬盘] 按枚举顺序登记物理盘（含首选盘），供设备序号推导使用。
        /// 只有用户勾选了额外盘时才维护，默认配置下不产生任何开销。
        /// </summary>
        private void RegisterDiskOrdinal(IHardware hw, Settings cfg)
        {
            try
            {
                if (IsVirtualDisk(hw.Name)) return;
                if (MultiDeviceKeys.GetEnabledDeviceIndexes(cfg, "DISK").Count == 0) return;

                lock (_allDisks)
                {
                    // 上限 = 硬上限 + 首选那一块
                    if (_allDisks.IndexOf(hw) < 0 && _allDisks.Count < MultiDeviceKeys.MaxExtraHardLimit + 1)
                        _allDisks.Add(hw);
                }
                // 首选盘名称：用户指定的优先；自动模式下用持久化的 LastAutoDisk
                // （它就是 GetBestValue 选中的那块盘的记忆，比 _cachedDiskHw 更早可用）。
                string preferred = !string.IsNullOrEmpty(cfg.PreferredDisk)
                    ? cfg.PreferredDisk
                    : (cfg.LastAutoDisk ?? "");

                if (!string.IsNullOrEmpty(preferred))
                {
                    // 配置里有明确的首选盘：每个 tick 无条件跟随，用户改设置后立刻生效。
                    _preferredDiskName = preferred;
                }
                else if (string.IsNullOrEmpty(_preferredDiskName) && IsSystemDisk(hw))
                {
                    // 首次启动时 LastAutoDisk 还没被 GetBestValue 写回（它由 UI 线程取值时才填），
                    // 此时若直接退回枚举顺序第一块，会和 GetBestValue 的「系统盘优先」选择不一致，
                    // 导致 DISK2 短暂指到首选盘自己。这里用同一套系统盘规则兜底。
                    // 只在尚未确定时填一次：否则后面遍历到的非系统盘会把这里填好的名字覆盖成空串。
                    _preferredDiskName = hw.Name;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiDisk] Register {hw.Name} failed: {ex.Message}");
            }
        }

        /// <summary>
        /// [多硬盘] 采集额外硬盘（DISK2 / DISK3 …）。
        ///
        /// 只在用户勾选了对应设备序号的项时才更新硬件，未勾选的盘一律不碰，
        /// 避免把休眠中的机械盘反复唤醒。任何异常都只跳过该盘，不影响首选盘。
        /// 返回 true 表示这块盘由额外盘逻辑接管（调用方不要再走自己的退避更新）。
        /// </summary>
        private bool ProcessExtraDisk(IHardware hw, Settings cfg)
        {
            try
            {
                var enabled = MultiDeviceKeys.GetEnabledDeviceIndexes(cfg, "DISK");
                if (enabled.Count == 0) return false;
                if (IsVirtualDisk(hw.Name)) return false;

                int index = ResolveDiskIndex(hw);
                if (index <= 0) return false; // 首选盘或不在序列里：交给原有逻辑

                // 用户没勾这一台：不在这里更新它，并交回调用方的原有退避逻辑（返回 false），
                // 绝不能返回 true —— 那样这块盘既不走额外采集、也不走原有慢速扫描，
                // 自动选盘模式下后台盘的读数会彻底停止刷新。
                if (!enabled.Contains(index)) return false;

                if (!_diskLastActiveTime.ContainsKey(hw)) _diskLastActiveTime[hw] = DateTime.Now;

                // [多硬盘] 用户既然勾选了这一台，就与首选盘（isTarget）保持一致：每 tick 更新。
                // 这里不能沿用「空闲 N 分钟就停更」的退避——一块盘一旦停更，之后重新有读写
                // 也永远不会再被采样，DISK2.Read / DISK2.Write 会永久停在 0，功能等于失效。
                // 「不唤醒休眠盘」的诉求由上面的 enabled 判断承担：没勾选的盘一块都不碰。
                hw.Update();

                bool hasTraffic = false;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType == SensorType.Throughput && s.Value.HasValue && s.Value.Value > 1024)
                    {
                        hasTraffic = true;
                        break;
                    }
                }
                if (hasTraffic) _diskLastActiveTime[hw] = DateTime.Now;
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiDisk] Process {hw.Name} failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// [多硬盘] 推导某块盘在「额外盘」序列里的设备序号：1 表示 DISK2。
        ///
        /// 序列 = 枚举顺序的全部物理盘，去掉首选盘（用户指定或自动选中的那块）。
        /// 首选盘本身返回 0（它走原有逻辑），没有首选盘时把第 1 块盘当首选。
        /// </summary>
        private int ResolveDiskIndex(IHardware hw)
        {
            lock (_allDisks)
            {
                if (_allDisks.Count == 0) return 0;

                // 首选盘：用户指定的名称优先，其次自动选中的盘
                IHardware? preferred = null;
                if (!string.IsNullOrEmpty(_preferredDiskName))
                {
                    preferred = _allDisks.FirstOrDefault(h => h.Name.Equals(_preferredDiskName, StringComparison.OrdinalIgnoreCase));
                }
                preferred ??= _cachedDiskHw;
                preferred ??= _allDisks[0];

                if (ReferenceEquals(hw, preferred)) return 0;

                int index = 0;
                foreach (var disk in _allDisks)
                {
                    if (ReferenceEquals(disk, preferred)) continue;
                    index++;
                    if (ReferenceEquals(disk, hw)) return index;
                }
                return 0;
            }
        }

        /// <summary>
        /// [多硬盘] 这块盘是否系统盘（与 GetBestValue 里的 isSystem 判定同源）：
        /// 盘名或它的传感器名里带系统盘符（如 "C:"）。
        /// </summary>
        private static bool IsSystemDisk(IHardware hw)
        {
            try
            {
                string sysPrefix = Path.GetPathRoot(Environment.SystemDirectory)?.Substring(0, 2) ?? "";
                if (string.IsNullOrEmpty(sysPrefix)) return false;
                if (SensorMap.Has(hw.Name, sysPrefix)) return true;
                foreach (var s in hw.Sensors)
                {
                    if (SensorMap.Has(s.Name, sysPrefix)) return true;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[MultiDisk] IsSystemDisk {hw.Name} failed: {ex.Message}");
            }
            return false;
        }

        /// <summary>额外硬盘里要排除的虚拟/逻辑设备（与网卡的虚拟网卡判定思路一致）。</summary>
        private static bool IsVirtualDisk(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            return name.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Storage Spaces", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>按设备序号在枚举顺序里找额外硬盘：1 → DISK2。</summary>
        private IHardware? FindExtraDisk(int deviceIndex)
        {
            lock (_allDisks)
            {
                if (_allDisks.Count == 0) return null;

                IHardware? preferred = null;
                if (!string.IsNullOrEmpty(_preferredDiskName))
                {
                    preferred = _allDisks.FirstOrDefault(h => h.Name.Equals(_preferredDiskName, StringComparison.OrdinalIgnoreCase));
                }
                preferred ??= _cachedDiskHw;
                preferred ??= _allDisks[0];

                int index = 0;
                foreach (var disk in _allDisks)
                {
                    if (ReferenceEquals(disk, preferred)) continue;
                    index++;
                    if (index == deviceIndex) return disk;
                }
                return null;
            }
        }

        /// <summary>
        /// [多硬盘] 读取额外硬盘的指标：DISK2.Read / DISK2.Write / DISK2.Temp …
        /// 键名末尾段与首选盘同名，因此复用同一套传感器筛选规则。
        /// </summary>
        public float? GetExtraDiskValue(string key, Settings cfg, Dictionary<string, float> lastValidMap, object syncLock)
        {
            int deviceIndex = MultiDeviceKeys.DeviceIndexOfKey(key);
            if (deviceIndex <= 0) return null;

            var hw = FindExtraDisk(deviceIndex);
            if (hw == null) return null;

            string leaf = MultiDeviceKeys.LeafOfKey(key);
            if (string.Equals(leaf, "Temp", StringComparison.OrdinalIgnoreCase))
            {
                var best = FindBestTempSensor(hw);
                return best != null ? SafeRead(best, key, lastValidMap, syncLock) : null;
            }

            foreach (var s in hw.Sensors)
            {
                if (s.SensorType != SensorType.Throughput) continue;
                if (string.Equals(leaf, "Read", StringComparison.OrdinalIgnoreCase) && SensorMap.Has(s.Name, "read"))
                    return SafeRead(s, key, lastValidMap, syncLock);
                if (string.Equals(leaf, "Write", StringComparison.OrdinalIgnoreCase) && SensorMap.Has(s.Name, "write"))
                    return SafeRead(s, key, lastValidMap, syncLock);
            }

            // 该盘没有对应传感器：返回 null，让上层不输出该项（与网页端「无值不显示」一致）
            return null;
        }

        // ===========================================================
        // 获取最佳磁盘数值 (已简化：Preferred 逻辑已移至 ValueProvider 静态缓存)
        // ===========================================================
        public float? GetBestValue(string key, Computer computer, Settings cfg, Dictionary<string, float> lastValidMap, object syncLock)
        {
            // 1. 运行时缓存 (针对自动选择模式)
            if (_cachedDiskHw != null)
            {
                // ★★★ 【修复 2】存活检查：防止持有僵尸对象的引用 ★★★
                if (!computer.Hardware.Contains(_cachedDiskHw))
                {
                    _cachedDiskHw = null;
                }
                else
                {
                    float? cachedVal = ReadDiskSensor(_cachedDiskHw, key, lastValidMap, syncLock);
                    // 有读写活动或冷却期内，直接返回
                    // ★★★ [新增] 温度支持 ★★★
                    if ((cachedVal.HasValue && cachedVal.Value > 0.1f) || key.Contains("Temp") || (DateTime.Now - _lastDiskScan).TotalSeconds < 10)
                        return cachedVal;
                }
            }
            // === [核心修复] 逻辑分区处理：使用缓存的 DriveInfo ===
            // key 格式如: DISK.C.Used
            var parts = key.Split('.');
            if (parts.Length >= 3 && parts[1].Length == 1 && char.IsLetter(parts[1][0]))
            {
                string driveLetter = parts[1]; // "C"
                string type = parts[2];        // "Used"
                string root = driveLetter + ":\\";

                DriveInfo di;
                // ★★★ 优先查缓存 ★★★
                if (!_driveInfoCache.TryGetValue(root, out di))
                {
                    try 
                    { 
                        di = new DriveInfo(root); 
                        _driveInfoCache[root] = di; // 存入缓存
                    } 
                    catch { return null; }
                }

                if (type == "Used") 
                {
                    try 
                    { 
                        // IsReady 不会产生 Volume 字符串垃圾
                        if (di.IsReady) return (100f - (float)((double)di.TotalFreeSpace / di.TotalSize * 100.0));
                    } 
                    catch { return 0f; }
                }
            }
            // ★★★ [新增] B. 尝试启动时缓存 (Settings 记忆) ★★★
            if (_cachedDiskHw == null && !string.IsNullOrEmpty(cfg.LastAutoDisk))
            {
                var savedHw = computer.Hardware.FirstOrDefault(h => h.Name == cfg.LastAutoDisk);
                if (savedHw != null)
                {
                    _cachedDiskHw = savedHw;
                    _lastDiskScan = DateTime.Now;
                    return ReadDiskSensor(savedHw, key, lastValidMap, syncLock);
                }
            }

            // C. 全盘扫描
            string sysPrefix = "";
            try { sysPrefix = Path.GetPathRoot(Environment.SystemDirectory)?.Substring(0, 2) ?? ""; } catch { }

            IHardware? bestHw = null;
            double bestScore = double.MinValue;
            ISensor? bestTarget = null;

            foreach (var hw in computer.Hardware.Where(h => h.HardwareType == HardwareType.Storage))
            {
                bool isSystem = !string.IsNullOrEmpty(sysPrefix) && (SensorMap.Has(hw.Name, sysPrefix) || hw.Sensors.Any(s => SensorMap.Has(s.Name, sysPrefix)));
                ISensor? read = null, write = null;
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Throughput) continue;
                    if (SensorMap.Has(s.Name, "read")) read ??= s;
                    if (SensorMap.Has(s.Name, "write")) write ??= s;
                }
                if (read == null && write == null) continue;

                double score = (read?.Value ?? 0) + (write?.Value ?? 0);
                if (isSystem) score += 1e9; // 系统盘优先

                if (score > bestScore)
                {
                    bestScore = score;
                    bestHw = hw;
                    bestTarget = (key == "DISK.Read") ? read : write;
                }
            }

            // D. 更新缓存
            if (bestHw != null)
            {
                _cachedDiskHw = bestHw;
                _lastDiskScan = DateTime.Now;
                
                // ★★★ [新增] 记住这次的选择 ★★★
                if (cfg.LastAutoDisk != bestHw.Name)
                {
                    cfg.LastAutoDisk = bestHw.Name;
                }
            }

            if (bestTarget?.Value is float v && !float.IsNaN(v))
            {
                lock (syncLock) lastValidMap[key] = v;
                return v;
            }
            
            // ★★★ [新增] 温度支持补漏 ★★★
            if (key == "DISK.Temp" && bestHw != null) return ReadDiskSensor(bestHw, key, lastValidMap, syncLock);

            lock (syncLock) { if (lastValidMap.TryGetValue(key, out var last)) return last; }
            return null;
        }

        public static ISensor? FindBestTempSensor(IHardware hw)
        {
            ISensor? best = null;
            foreach (var s in hw.Sensors)
            {
                if (s.SensorType == SensorType.Temperature)
                {
                    // 排除干扰项
                    if (s.Name.IndexOf("warning", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        s.Name.IndexOf("critical", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    if (s.Name == "Temperature") return s;
                    if (best == null) best = s;
                }
            }
            return best;
        }

        private float? ReadDiskSensor(IHardware hw, string key, Dictionary<string, float> lastValidMap, object syncLock)
        {
            // ★★★ [新增] 温度支持 ★★★
            if (key == "DISK.Temp")
            {
                var best = FindBestTempSensor(hw);
                if (best != null) return SafeRead(best, key, lastValidMap, syncLock);
                return null;
            }

            foreach (var s in hw.Sensors)
            {
                if (s.SensorType != SensorType.Throughput) continue;
                if (key == "DISK.Read" && SensorMap.Has(s.Name, "read")) return SafeRead(s, key, lastValidMap, syncLock);
                if (key == "DISK.Write" && SensorMap.Has(s.Name, "write")) return SafeRead(s, key, lastValidMap, syncLock);
            }
            return SafeRead(null, key, lastValidMap, syncLock);
        }

        private float? SafeRead(ISensor? s, string key, Dictionary<string, float> lastValidMap, object syncLock)
        {
            if (s?.Value is float v && !float.IsNaN(v))
            {
                lock (syncLock) lastValidMap[key] = v;
                return v;
            }
            lock (syncLock) { if (lastValidMap.TryGetValue(key, out var last)) return last; }
            return null;
        }
    }
}