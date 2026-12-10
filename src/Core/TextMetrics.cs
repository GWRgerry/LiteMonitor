using System;
using System.Globalization;
using LiteMonitor.src.SystemServices;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 纯文本型监控项（虚拟内存 / 已提交、电池剩余时间、电池剩余容量）的统一入口。
    /// 这类项没有「0-100 百分比」语义，UI 走 MetricItem.TextValue 通道直接显示完整文本，
    /// 因此取值、平滑、节流与格式化全部集中在这里，各渲染层只调用 GetText。
    /// </summary>
    public static class TextMetrics
    {
        // ===== 标准键 ===== 必须与 SettingsHelper.InitDefaultItems 中登记的键完全一致
        public const string KeyMemCommitted = "MEM.Committed";
        public const string KeyMemVirtual = "MEM.Virtual";
        public const string KeyBatRemain = "BAT.Remain";
        public const string KeyBatWh = "BAT.Wh";

        /// <summary>全部文本型键。顺序即默认显示顺序（内存两项在 MEM.Load 之后，电池两项在 BAT.Current 之后）。</summary>
        public static readonly string[] Keys = { KeyMemCommitted, KeyMemVirtual, KeyBatRemain, KeyBatWh };

        /// <summary>无数据时的占位文本（与现有 DASH 项风格一致）。</summary>
        public const string EmptyText = "--";

        /// <summary>电池时间无数据时的占位文本。</summary>
        public const string EmptyDuration = "--:--:--";

        private static readonly object _gate = new object();

        /// <summary>UI tick 可能远快于 1 秒；内存与电池状态没必要更频繁地查询系统。</summary>
        private static readonly TimeSpan MinPollInterval = TimeSpan.FromMilliseconds(400);

        /// <summary>电池读取连续失败多久后判定为「无电池」，避免偶发失败时数字闪成占位符。</summary>
        private static readonly TimeSpan BatteryLostGrace = TimeSpan.FromSeconds(10);

        // 功耗滑动平均的时间常数：功耗抖动会让剩余时间跳，60 秒平滑足以压住
        private const double PowerAverageTauSeconds = 60.0;

        private static DateTime _lastPollAt = DateTime.MinValue;

        // ===== 内存快照 =====
        private static ulong _committedBytes;
        private static ulong _commitLimitBytes;
        private static ulong _virtualUsedBytes;
        private static ulong _virtualTotalBytes;
        private static string _memCommittedText = EmptyText;
        private static string _memVirtualText = EmptyText;

        // ===== 电池快照 =====
        private static bool _hasBattery;
        private static DateTime _lastBatteryOkAt = DateTime.MinValue;
        private static bool _hasRemainingWh;
        private static bool _hasFullWh;
        private static float _remainingWh;
        private static float _fullWh;
        private static bool _acOnline;
        private static bool _charging;
        private static double _avgAbsPower;      // 平滑后的功耗绝对值（W）
        private static double _remainSeconds = double.NaN;  // 锚定的剩余秒数，按真实时间递减
        private static readonly TimeSpan ReseedInterval = TimeSpan.FromSeconds(30);
        private static DateTime _remainAt = DateTime.MinValue;
        private static string _batRemainText = EmptyDuration;
        private static string _batWhText = EmptyText;

        // ===== 可用区间（剩余时间的下限）=====
        // 开关来自 Settings.BatteryRemainUsableRange；_criticalWh 缓存系统关键电量
        // 阈值（mWh→Wh），读不到时保持 null 并每轮重试一次。
        private static bool _useUsableRange;
        private static float? _criticalWh;

        /// <summary>是否为纯文本型指标（大小写不敏感）。</summary>
        public static bool IsTextMetric(string? key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < Keys.Length; i++)
            {
                if (string.Equals(Keys[i], key, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 测量宽度用的固定样本。必须与真实文本的位数完全一致，
        /// 否则任务栏面板会在数值变化时抖动（本项目已踩过这个坑）。
        /// </summary>
        public static string SampleText(string key)
        {
            if (string.Equals(key, KeyBatRemain, StringComparison.OrdinalIgnoreCase)) return "00:00:00";
            if (string.Equals(key, KeyBatWh, StringComparison.OrdinalIgnoreCase)) return "00.00 / 00.00 Wh";
            if (string.Equals(key, KeyMemCommitted, StringComparison.OrdinalIgnoreCase)) return "00.0 / 00.0 GB";
            if (string.Equals(key, KeyMemVirtual, StringComparison.OrdinalIgnoreCase)) return "00.0 / 00.0 GB";
            return "00.0";
        }

        /// <summary>取当前显示文本；无数据时返回占位符。</summary>
        public static string GetText(string key)
        {
            lock (_gate)
            {
                if (string.Equals(key, KeyMemCommitted, StringComparison.OrdinalIgnoreCase)) return _memCommittedText;
                if (string.Equals(key, KeyMemVirtual, StringComparison.OrdinalIgnoreCase)) return _memVirtualText;
                if (string.Equals(key, KeyBatRemain, StringComparison.OrdinalIgnoreCase)) return _batRemainText;
                if (string.Equals(key, KeyBatWh, StringComparison.OrdinalIgnoreCase)) return _batWhText;
                return EmptyText;
            }
        }

        /// <summary>清空缓存（切换配置、测试用）。</summary>
        public static void ResetCache()
        {
            lock (_gate)
            {
                _lastPollAt = DateTime.MinValue;
                _committedBytes = _commitLimitBytes = _virtualUsedBytes = _virtualTotalBytes = 0;
                _memCommittedText = EmptyText;
                _memVirtualText = EmptyText;
                _hasBattery = false;
                _lastBatteryOkAt = DateTime.MinValue;
                _hasRemainingWh = _hasFullWh = false;
                _remainingWh = _fullWh = 0f;
                _acOnline = _charging = false;
                _avgAbsPower = 0;
                _remainSeconds = double.NaN;
                _remainAt = DateTime.MinValue;
                _batRemainText = EmptyDuration;
                _batWhText = EmptyText;
                _criticalWh = null;
            }
        }

        /// <summary>
        /// 每个 UI tick 调用一次。内部节流（最小 400ms）并吞掉所有异常，
        /// 保证监控线程的任何硬件异常都不会冒泡到界面。
        /// </summary>
        public static void Poll(Settings? cfg)
        {
            try
            {
                lock (_gate)
                {
                    DateTime now = DateTime.Now;
                    if (_lastPollAt != DateTime.MinValue && now - _lastPollAt < MinPollInterval) return;
                    double dtSeconds = _lastPollAt == DateTime.MinValue
                        ? MinPollInterval.TotalSeconds
                        : Math.Max(0.0, (now - _lastPollAt).TotalSeconds);
                    _lastPollAt = now;

                    PollMemory();
                    PollBattery(now, dtSeconds);
                }
            }
            catch
            {
                // 硬件读取失败不影响界面：保持上一次文本
            }
        }

        private static void PollMemory()
        {
            HardwareMonitor? mon = HardwareMonitor.Instance;
            if (mon == null) return;

            MemoryStatusSnapshot snap = mon.GetMemoryStatus();
            if (!snap.IsValid) return;

            // 已提交 = 页面文件总量 - 可提交余量；提交上限 = 页面文件总量
            _committedBytes = snap.TotalPageFileBytes > snap.AvailPageFileBytes
                ? snap.TotalPageFileBytes - snap.AvailPageFileBytes : 0UL;
            _commitLimitBytes = snap.TotalPageFileBytes;

            // 虚拟内存（页面文件）容量 = 提交上限 - 物理内存总量。
            // 注意：不能用 ullTotalVirtual，那是用户态虚拟地址空间（x64 约 128 TB），不是用户理解的虚拟内存。
            ulong physicalUsed = snap.TotalPhysBytes > snap.AvailPhysBytes
                ? snap.TotalPhysBytes - snap.AvailPhysBytes : 0UL;
            _virtualTotalBytes = _commitLimitBytes > snap.TotalPhysBytes
                ? _commitLimitBytes - snap.TotalPhysBytes : 0UL;
            // 页面文件已用 = 已提交 - 物理内存已用（溢出部分才真的落到页面文件），负值归零
            _virtualUsedBytes = _committedBytes > physicalUsed
                ? _committedBytes - physicalUsed : 0UL;
            if (_virtualUsedBytes > _virtualTotalBytes) _virtualTotalBytes = _virtualUsedBytes;

            _memCommittedText = FormatCommit(_committedBytes, _commitLimitBytes);
            _memVirtualText = FormatPageFile(_virtualUsedBytes, _virtualTotalBytes);
        }

        private static void PollBattery(DateTime now, double dtSeconds)
        {
            // 开关每拍同步一次：设置页改完保存后，下一轮即生效，无需重启
            try { _useUsableRange = Settings.Load().BatteryRemainUsableRange; }
            catch { _useUsableRange = false; }

            BatteryReading reading;
            bool ok = BatteryService.TryReadNative(out reading);

            if (ok && reading.IsValid)
            {
                _hasBattery = true;
                _lastBatteryOkAt = now;

                _hasRemainingWh = reading.HasRemainingWh;
                _remainingWh = reading.RemainingWh;
                _hasFullWh = reading.HasFullWh;
                _fullWh = reading.FullWh;
                _acOnline = reading.AcOnline;
                _charging = reading.Charging;

                // 功耗做时间加权滑动平均，抑制充放电功率波动导致的剩余时间跳动
                if (reading.HasPower) UpdateAveragePower(Math.Abs((double)reading.PowerWatts), dtSeconds);
            }
            else if (_hasBattery && (now - _lastBatteryOkAt) > BatteryLostGrace)
            {
                // 超过宽限期仍读不到：认定电池已移除
                _hasBattery = false;
            }

            UpdateBatteryText(now);
        }

        private static void UpdateAveragePower(double absPower, double dtSeconds)
        {
            if (double.IsNaN(absPower) || double.IsInfinity(absPower) || absPower < 0) return;

            if (_avgAbsPower <= 0.0)
            {
                _avgAbsPower = absPower;
                return;
            }

            double alpha = Math.Min(1.0, Math.Max(0.01, dtSeconds / PowerAverageTauSeconds));
            _avgAbsPower += (absPower - _avgAbsPower) * alpha;
        }

        private static void UpdateBatteryText(DateTime now)
        {
            // ===== 剩余容量（Wh）=====
            if (_hasBattery)
                _batWhText = FormatWh(_hasRemainingWh ? _remainingWh : (float?)null,
                                      _hasFullWh ? _fullWh : (float?)null);
            else
                _batWhText = FormatWh(null, null);

            // ===== 剩余时间 =====
            if (!_hasBattery)
            {
                _batRemainText = EmptyDuration;
                return;
            }

            // 首次估算，或距上次锚定超过 30 秒（功耗会变，长时间递减必然漂移）
            bool needSeed = double.IsNaN(_remainSeconds)
                            || (now - _remainAt) > ReseedInterval
                            || (now - _remainAt) < TimeSpan.Zero;
            if (needSeed && !TrySeedRemain())
            {
                // 本轮估不出来（功耗过小等）：沿用上一轮结果，没有就占位
                if (double.IsNaN(_remainSeconds)) { _batRemainText = EmptyDuration; return; }
            }

            double projected = _remainSeconds - Math.Max(0.0, (now - _remainAt).TotalSeconds);
            if (projected < 0) projected = 0;
            _batRemainText = FormatDuration(projected);
        }

        /// <summary>用当前 (剩余容量, 平均功耗) 重新估算并锚定剩余秒数。</summary>
        private static bool TrySeedRemain()
        {
            if (!_hasBattery) return false;

            // 开关打开且本机能读到关键电量时，放电只算到「关键电量 → 满充」这段可用区间；
            // 充电仍按「还需灌入到满充」估算（下限是充满，不是关键电量），所以不改。
            // 读不到关键电量、或算不出可信值时，回落到原来的 ComputeRemainSeconds。
            double? seeded = null;
            if (_useUsableRange && !_acOnline && _hasRemainingWh && _hasFullWh)
            {
                float? crit = _criticalWh ?? BatteryUsableRange.TryGetCriticalCapacityWh();
                if (crit.HasValue)
                {
                    _criticalWh = crit;
                    seeded = BatteryUsableRange.ComputeRemainSecondsInRange(
                        _remainingWh, _fullWh, crit.Value, _avgAbsPower);
                }
            }

            if (!seeded.HasValue)
            {
                seeded = ComputeRemainSeconds(
                    _acOnline, _charging,
                    _hasRemainingWh, _remainingWh,
                    _hasFullWh, _fullWh,
                    _avgAbsPower);
            }

            if (!seeded.HasValue)
            {
                // 插电但未充电且没充满：既不放也不充，剩余时间无从推算，
                // 必须清空锚点，不能沿用上一次放电时的旧估算继续倒数。
                // 其余情况（例如功耗读数暂时过小）只是本轮估不出来，保留旧锚点即可，
                // 这样读数偶发抖动时不会把倒计时闪成占位符。
                if (_acOnline && !_charging) _remainSeconds = double.NaN;
                return false;
            }

            _remainSeconds = seeded.Value;
            _remainAt = DateTime.Now;
            return true;
        }

        /// <summary>
        /// 剩余时间推算的纯逻辑（无状态，便于回归覆盖四种供电状态）。
        /// 返回 null 表示此刻无法给出可信估算，调用方应显示占位符而不是猜一个数。
        /// - 放电：剩余容量 / 平均功耗
        /// - 充电：还需充入的容量 / 平均功耗
        /// - 插电未充电且已充满：0（真正充满才成立）
        /// - 插电未充电且未充满（如限充 80%）：null，既不放也不充，无从推算
        /// </summary>
        public static double? ComputeRemainSeconds(
            bool acOnline, bool charging,
            bool hasRemainingWh, float remainingWh,
            bool hasFullWh, float fullWh,
            double avgAbsPower)
        {
            // 插电且没在充电：只有真的充满才等于「还剩 0 秒」
            if (acOnline && !charging)
            {
                bool isFull = hasFullWh && hasRemainingWh && remainingWh >= fullWh - 0.01f;
                return isFull ? 0.0 : (double?)null;
            }

            // 放电 / 充电都要有可用的功耗，否则估出来是无穷大
            if (double.IsNaN(avgAbsPower) || double.IsInfinity(avgAbsPower) || avgAbsPower < 0.5)
                return null;

            double seconds;
            if (!acOnline)
            {
                if (!hasRemainingWh) return null;
                if (remainingWh < 0) return null;
                seconds = (double)remainingWh / avgAbsPower * 3600.0;
            }
            else
            {
                // 充电中：按「还要灌进多少 Wh」估算充满剩余时间
                if (!hasFullWh || !hasRemainingWh) return null;
                double gap = (double)fullWh - remainingWh;
                if (gap <= 0) return 0.0;
                seconds = gap / avgAbsPower * 3600.0;
            }

            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > 360000)
                return null;

            return seconds;
        }

        // ===== 状态化标题 =====
        // 「电池剩余时间」在不同供电状态下的说法不同：放电时它就是续航，
        // 充电时它是「还要多久充满」，插电不充时又无从计算。
        // 这里只提供语言键，具体文案在九份语言包里，避免把中文写死在代码里。
        public const string LangKeyRemainDischarging = "Items.BAT.Remain.Discharging";
        public const string LangKeyRemainCharging = "Items.BAT.Remain.Charging";
        public const string LangKeyRemainFull = "Items.BAT.Remain.Full";
        public const string LangKeyRemainPlugged = "Items.BAT.Remain.Plugged";

        /// <summary>
        /// 剩余时间标题对应哪个语言键（纯逻辑，便于回归覆盖四种供电状态）。
        /// 返回空串表示没有电池、沿用默认标题「电池剩余时间」。
        /// </summary>
        public static string ResolveRemainLabelKey(
            bool hasBattery, bool acOnline, bool charging,
            bool hasRemainingWh, float remainingWh,
            bool hasFullWh, float fullWh)
        {
            if (!hasBattery) return "";

            // 未插电即放电，此时剩余时间就是「电池续航」
            if (!acOnline) return LangKeyRemainDischarging;

            // 插着电且在充：剩余时间是「充满还需」
            if (charging) return LangKeyRemainCharging;

            // 插电但没在充：只有真的满了才叫「已充满」，限充（如 80%）仍算「已插电」
            bool isFull = hasFullWh && hasRemainingWh && remainingWh >= fullWh - 0.01f;
            return isFull ? LangKeyRemainFull : LangKeyRemainPlugged;
        }

        /// <summary>取当前供电状态下的剩余时间标题；无电池时返回空串。</summary>
        public static string GetRemainLabelText()
        {
            string key;
            lock (_gate)
            {
                key = ResolveRemainLabelKey(
                    _hasBattery, _acOnline, _charging,
                    _hasRemainingWh, _remainingWh,
                    _hasFullWh, _fullWh);
            }

            return string.IsNullOrEmpty(key) ? "" : LanguageManager.T(key);
        }

        /// <summary>按「时:分:秒」格式化；无数据返回 --:--:--。</summary>
        public static string FormatDuration(double? seconds)
        {
            if (!seconds.HasValue) return EmptyDuration;
            double v = seconds.Value;
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0) return EmptyDuration;
            if (v > 360000) return EmptyDuration;

            long total = (long)Math.Floor(v + 0.5);
            long h = total / 3600;
            long m = (total % 3600) / 60;
            long s = total % 60;
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", h, m, s);
        }

        /// <summary>剩余 / 满充容量，形如 45.23 / 56.00 Wh；缺项用 --。</summary>
        public static string FormatWh(float? remainingWh, float? fullWh)
        {
            string left = remainingWh.HasValue && !float.IsNaN(remainingWh.Value) && remainingWh.Value >= 0
                ? remainingWh.Value.ToString("F2", CultureInfo.InvariantCulture) : "--";
            string right = fullWh.HasValue && !float.IsNaN(fullWh.Value) && fullWh.Value > 0
                ? fullWh.Value.ToString("F2", CultureInfo.InvariantCulture) : "--";
            return left + " / " + right + " Wh";
        }

        /// <summary>已提交 / 提交上限，形如 18.4 / 32.0 GB。</summary>
        public static string FormatCommit(ulong committedBytes, ulong limitBytes)
        {
            return FormatBytesPair(committedBytes, limitBytes);
        }

        /// <summary>虚拟内存已用 / 总量，形如 2.1 / 15.9 GB。</summary>
        public static string FormatPageFile(ulong usedBytes, ulong totalBytes)
        {
            return FormatBytesPair(usedBytes, totalBytes);
        }

        /// <summary>
        /// 文本项的「已用 / 总量」比例（0.0 - 1.0），仅对具备真实容量语义的键有意义。
        /// 已提交 = 已提交 / 提交上限；虚拟内存 = 页面文件已用 / 页面文件总量。
        /// 其余文本项（电池剩余时间 / 剩余容量）没有容量比例，返回 null，调用方不画进度条。
        /// </summary>
        public static double? GetUsageRatio(string key)
        {
            lock (_gate)
            {
                if (string.Equals(key, KeyMemCommitted, StringComparison.OrdinalIgnoreCase))
                    return Ratio(_committedBytes, _commitLimitBytes);
                if (string.Equals(key, KeyMemVirtual, StringComparison.OrdinalIgnoreCase))
                    return Ratio(_virtualUsedBytes, _virtualTotalBytes);
                return null;
            }
        }

        private static double? Ratio(ulong used, ulong total)
        {
            if (total == 0) return null;
            double r = (double)used / total;
            if (double.IsNaN(r) || double.IsInfinity(r)) return null;
            if (r < 0) r = 0;
            return r > 1.0 ? 1.0 : r;
        }

        private static string FormatBytesPair(ulong usedBytes, ulong totalBytes)
        {
            if (totalBytes == 0) return EmptyText;
            double usedGb = usedBytes / 1073741824.0;
            double totalGb = totalBytes / 1073741824.0;
            return usedGb.ToString("F1", CultureInfo.InvariantCulture) + " / "
                 + totalGb.ToString("F1", CultureInfo.InvariantCulture) + " GB";
        }
    }
}
