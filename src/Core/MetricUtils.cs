using System;
using System.Globalization;
using System.Linq;
using LiteMonitor.src.SystemServices.InfoService;

namespace LiteMonitor.src.Core
{
    public enum MetricType
    {
        Percent,    // Load, BatPercent
        Temperature,// Temp
        Memory,     // Mem, Vram
        DataSize,   // Data Total
        DataSpeed,  // Net, Disk
        Frequency,  // Clock
        Power,      // Power
        Voltage,    // Voltage
        Current,    // Current
        RPM,        // Fan, Pump
        FPS,        // FPS
        Text,       // 纯文本型指标（虚拟内存/已提交、电池剩余时间/Wh），数值由 TextMetrics 格式化
        Unknown
    }

    /// <summary>
    /// LiteMonitor 核心指标处理工具
    /// 包含：类型解析、数据格式化、阈值评估、状态管理
    /// </summary>
    public static class MetricUtils
    {
        // =========================================================
        // 1. 全局状态 (自动缓存，3秒刷新)
        // =========================================================
        private static long _lastPowerCheck = 0;// 上次刷新电源功耗时间
        private static bool _lastAc = false;// 是否接通电源
        private static bool _lastCharging = false;// 是否正在充电 (排除充满/保护)

        /// <summary>
        /// 获取当前电源状态 (Unified)
        /// AcOnline: 是否接通电源
        /// IsCharging: 是否正在充电 (排除充满/保护)
        /// </summary>
        public static (bool AcOnline, bool IsCharging) GetPowerStatus()
        {
            long now = Environment.TickCount64;
            if (now - _lastPowerCheck > 3000) // 3000ms 自动节流
            {
                _lastPowerCheck = now;
                try
                {
                    var s = System.Windows.Forms.SystemInformation.PowerStatus;
                    _lastAc = s.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
                    _lastCharging = (s.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Charging) == System.Windows.Forms.BatteryChargeStatus.Charging;
                }
                catch { }
            }
            return (_lastAc, _lastCharging);
        }
        
        // [Optimization] Cache data size units
        private static readonly string[] _dataSizes = { "KB", "MB", "GB", "TB", "PB" };

        // 状态常量：数值与 StatusColorPolicy.cs 里的 MetricStates 是同一套定义，
        // 这里引用它们而不是再写一遍 0/1/2，避免两处漂移（StatusColorPolicy 要能脱离本文件独立编译）。
        public const int STATE_SAFE = MetricStates.Safe;
        public const int STATE_WARN = MetricStates.Warn;
        public const int STATE_CRIT = MetricStates.Crit;

        // =========================================================
        // 2. 类型解析 (原 MetricHelper)
        // =========================================================
        public static MetricType GetType(string key)
        {
            if (string.IsNullOrEmpty(key)) return MetricType.Unknown;

            // 纯文本型指标优先判定：它们的键名含 MEM / 有 BAT 前缀，必须先于下面所有规则
            if (TextMetrics.IsTextMetric(key)) return MetricType.Text;
            
            if (key.Equals("FPS", StringComparison.OrdinalIgnoreCase)) return MetricType.FPS;
            if (key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase))
            {
                if (key.IndexOf("Percent", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Percent;
                if (key.IndexOf("Voltage", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Voltage;
                if (key.IndexOf("Current", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Current;
                if (key.IndexOf("Power", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Power;
                return MetricType.Percent;
            }
            if (key.IndexOf("MEM", StringComparison.OrdinalIgnoreCase) >= 0 || 
                key.IndexOf("VRAM", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Memory;

            if (key.IndexOf("LOAD", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Percent;
            if (key.IndexOf("TEMP", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Temperature;
            if (key.IndexOf("CLOCK", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Frequency;
            if (key.IndexOf("POWER", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Power;
            if (key.IndexOf("VOLTAGE", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.Voltage;
            if (key.IndexOf("FAN", StringComparison.OrdinalIgnoreCase) >= 0 || 
                key.IndexOf("PUMP", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.RPM;
            if (key.StartsWith("NET", StringComparison.OrdinalIgnoreCase) || 
                key.StartsWith("DISK", StringComparison.OrdinalIgnoreCase)) return MetricType.DataSpeed;
            if (key.IndexOf("DATA", StringComparison.OrdinalIgnoreCase) >= 0) return MetricType.DataSize;
            
            return MetricType.Unknown;
        }

        // =========================================================
        // 3. 格式化逻辑 (原 Formatter)
        // =========================================================

        /// <summary>
        /// 获取纯数值字符串 (已处理缩放、舍入、紧凑模式)
        /// </summary>
        public static string GetValueStr(string key, float? value, bool compact = false, string? userFormat = null)
        {
            float v = value ?? 0.0f;
            var type = GetType(key);

            // 1. 内存特殊处理 (容量 vs 百分比)
            if (type == MetricType.Memory)
            {
                 var cfg = Settings.Load();
                 if (cfg.MemoryDisplayMode == 1 && !IsPercentUnitOverride(userFormat)) // 容量模式
                 {
                     double totalGB = (key.IndexOf("MEM", StringComparison.OrdinalIgnoreCase) >= 0) 
                        ? Settings.DetectedRamTotalGB 
                        : ResolveVramTotalGB(key);

                     if (totalGB > 0)
                     {
                         // 转换为字节 -> 格式化 -> 取数值部分
                         // [Refactor] 使用自适应格式化 (-1)，确保 100GB 时不显示 .0
                         return FormatDataSizeParts((v / 100.0) * totalGB * 1073741824.0, -1).val;
                     }
                 }
            }

            // 2. 数据量/速度 (自动单位缩放)
            if (type == MetricType.DataSpeed || type == MetricType.DataSize)
            {
                //return FormatDataSizeParts(v, compact ? -1 : 1).val;
                return FormatDataSizeParts(v,-1 ).val;
            }

            // 4. 标准模式 (Panel)
            if (type == MetricType.FPS || type == MetricType.RPM) return $"{v:0}";
            if (type == MetricType.Frequency) return $"{v/1000f:F1}"; // 频率保持 F1，通常 GHz 需要一位小数

            // [新增] 电池项精度：电压 / 电流 / 功耗统一到 3 位小数。
            // 驱动原始精度是 1 mV、1 mWh，自适应格式只给 1~2 位会丢掉有效信息
            // （11.861 V、0.352 A、16.123 W）；固定小数位同时让列宽更稳定。
            // 剩余容量 BAT.Wh 由 TextMetrics.FormatWh 固定 2 位小数，不经过这里。
            if (key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase))
            {
                if (type == MetricType.Voltage || type == MetricType.Current || type == MetricType.Power)
                    return v.ToString("F3", CultureInfo.InvariantCulture);
            }
            
            // 内存百分比、负载、温度、功耗等

            return FormatValueAdaptive(v, -1);
        }

        /// <summary>
        /// 显存总量（GB）：首选显卡用全局记录值，额外显卡（GPU2.VRAM …）用它自己的记录值。
        /// 拿不到时回退全局值，避免第二张卡因为没有记录而显示 0 GB。
        /// </summary>
        private static double ResolveVramTotalGB(string key)
        {
            if (MultiDeviceKeys.TryGetVramTotalGB(key, out double perDevice) && perDevice > 0)
                return perDevice;
            return Settings.DetectedGpuVramTotalGB;
        }

        private static bool IsPercentUnitOverride(string? userFormat)
        {
            if (string.IsNullOrWhiteSpace(userFormat)) return false;
            return !userFormat.Contains("{u}", StringComparison.OrdinalIgnoreCase) &&
                   userFormat.Contains("%", StringComparison.Ordinal);
        }

        /// <summary>
        /// 内部通用的数值格式化逻辑 (自适应小数点)
        /// </summary>
        private static string FormatValueAdaptive(double val, int decimals)
        {
            if (decimals >= 0)
            {
                // 固定小数位模式
                string format = "0." + new string('0', decimals);
                if (decimals == 0) format = "0";
                
                // [Fix] 即使是固定模式，如果数值 >= 99.95，也遵循用户习惯显示为整数
                // 除非 decimals > 1 (通常是电压/电流等需要高精度的场合)
                if (val >= 99.95 && decimals <= 1) return val.ToString("0");
                
                return val.ToString(format);
            }

            // 自适应模式 (decimals < 0)
            if (val < 9.995) return val.ToString("0.00");   // 0.00 - 9.99
            if (val < 99.95) return val.ToString("0.0");   // 10.0 - 99.9
            return val.ToString("0");                      // 100+
        }

        public enum UnitContext
        {
            Panel,          // 主界面 (完整, 带空格)
            Taskbar,        // 任务栏 (紧凑, 无空格)
            SettingsPanel,  // 设置界面 - 主界面预览 (带占位符)
            SettingsTaskbar // 设置界面 - 任务栏预览 (带占位符)
        }

        /// <summary>
        /// 获取单位字符串 (处理上下文、动态单位)
        /// </summary>
        public static string GetUnitStr(string key, float? value, UnitContext context)
        {
            var type = GetType(key);

            // 0. 纯文本型指标：文本已自带完整单位（GB / Wh / 时分秒），不再追加
            //    例外：BAT.Wh 在设置页「单位」列（仅 SettingsPanel / SettingsTaskbar 上下文）
            //    需要显示 Wh；主面板/任务栏/网页仍直接用 TextMetrics 的完整文本，不追加单位，
            //    避免出现两个 Wh。
            if (type == MetricType.Text)
            {
                if ((context == UnitContext.SettingsPanel || context == UnitContext.SettingsTaskbar)
                    && string.Equals(key, TextMetrics.KeyBatWh, StringComparison.OrdinalIgnoreCase))
                    return "Wh";
                return "";
            }
            
            // 1. 内存 (GB vs %)
            if (type == MetricType.Memory) 
            {
                if (Settings.Load().MemoryDisplayMode != 1) return "%";
                if (context == UnitContext.SettingsPanel || context == UnitContext.SettingsTaskbar) return "{u}";

                double totalGB = (key.IndexOf("MEM", StringComparison.OrdinalIgnoreCase) >= 0) ? Settings.DetectedRamTotalGB : ResolveVramTotalGB(key);
                
                return (totalGB > 0 && value.HasValue) 
                    ? FormatDataSizeParts((value.Value / 100.0) * totalGB * 1073741824.0, -1).unit 
                    : "GB";
            }
            

            // 2. 数据 (动态单位)
            if (type == MetricType.DataSpeed || type == MetricType.DataSize)
            {
                // Settings 模式下，返回 {u} 占位符，提示用户这是动态单位
                // 仅 SettingsPanel 和 SettingsTaskbar 返回占位符
                if (context == UnitContext.SettingsPanel || context == UnitContext.SettingsTaskbar)
                {
                    if (type == MetricType.DataSpeed)
                        return context == UnitContext.SettingsTaskbar ? "{u}" : "{u}/s";
                    return "{u}";
                }

                // 需要根据数值重新计算单位 (FormatDataSizeParts 开销很小)
                // UnitContext.Taskbar 对应紧凑模式 -> 整数 (0)
                // UnitContext.Panel 对应主界面 -> 自适应 (-1)
                int decimals = (context == UnitContext.Taskbar) ? 0 : -1;
                string u = FormatDataSizeParts(value ?? 0, decimals).unit;
                
                if (type == MetricType.DataSpeed)
                    return context == UnitContext.Taskbar ? u : u + "/s";
                
                return u;
            }
            // ★★★ [2] 新增：如果是插件项，去 InfoService 查默认单位 ★★★
            if (key.StartsWith("DASH.", StringComparison.OrdinalIgnoreCase))
            {
                 // 尝试获取刚才 SyncService 注入的单位
                 string u = InfoService.Instance.GetValue(key + ".Unit");
                 if (!string.IsNullOrEmpty(u)) return u;
            }

            // 3. 电池充电后缀
            // [Fix] 仅在真正充电时显示闪电图标 (AcOnline + IsCharging)
            // 充满电插着电源时 (AcOnline=true, IsCharging=false) 不应显示闪电
            var pStatus = GetPowerStatus();
            string suffix = (
                key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase) 
                && pStatus.AcOnline 
                && pStatus.IsCharging // <--- 新增条件
                && context != UnitContext.SettingsPanel 
                && context != UnitContext.SettingsTaskbar) ? "⚡" : "";

            // 4. 标准单位表
            return type switch
            {
                MetricType.Percent     => "%" + suffix,
                MetricType.Temperature => "°C",
                MetricType.Frequency   => "GHz",
                MetricType.Power       => "W" + suffix,
                MetricType.Voltage     => "V" + suffix,
                MetricType.Current     => "A" + suffix,
                // Taskbar 和 SettingsTaskbar 使用简写
                MetricType.FPS         => (context == UnitContext.Taskbar || context == UnitContext.SettingsTaskbar) ? "F" : " FPS",
                MetricType.RPM         => (context == UnitContext.Taskbar || context == UnitContext.SettingsTaskbar) ? "R" : " RPM",
                _ => ""
            };
        }

        public static string GetSampleValueStr(string key)
        {
            var type = GetType(key);
            //if (type == MetricType.Memory && Settings.Load().MemoryDisplayMode == 1) return "99.9";
            
            return type switch
            {
                MetricType.Frequency => "9.9",// GHz
                // MetricType.Voltage => "1.25",// V
                MetricType.RPM => "9999", // RPM
                MetricType.DataSpeed => "9.9.",// MB
                MetricType.DataSize => "9.9.",// MB
                MetricType.Text => TextMetrics.SampleText(key),
                // 电池电压/电流按 3 位小数显示，测宽样本也要更宽，避免列宽抖动
                MetricType.Voltage or MetricType.Current or MetricType.Power when key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase) => "99.999",
                _ => "99.9"
            };
        }

        public static string GetDisplayUnit(string key, string calculatedUnit, string? userFormat)
        {
           if (string.IsNullOrEmpty(userFormat))
            {
                if (string.IsNullOrEmpty(userFormat) && userFormat != null) return ""; // Empty = Hide
                // [Optimization] GetUnitStr already returns the correct unit (e.g., "MB" or "MB/s") based on context.
                // We don't need to append "/s" here anymore.
                return calculatedUnit;
            }
            return userFormat.Contains("{u}") ? userFormat.Replace("{u}", calculatedUnit) : userFormat;
        }
        // [Refactor] 统一数据大小格式化逻辑
        
        /// <summary>
        /// 将字节数转换为带单位的友好显示，返回数值字符串与单位字符串。
        /// </summary>
        public static (string val, string unit) FormatDataSizeParts(double bytes, int decimals = -1)
        {
            // [Optimization] Use cached array
            // string[] sizes = { "KB", "MB", "GB", "TB", "PB" };

            // 将字节转换为 KB 作为基准
            double len = bytes / 1024.0;

            // 逐级放大单位，直到数值小于 1000 或到达最大单位
            // [Optimize] 使用 1000 而不是 1024 作为阈值，避免出现 "1023 KB" 这种较长的字符串，提前转换为 "0.99 MB"
            int order = 0;
            while (len >= 1000 && order < _dataSizes.Length - 1)
            {
                order++;
                len /= 1024.0;
            }

            // 返回格式化后的数值与对应单位
            return (FormatValueAdaptive(len, decimals), _dataSizes[order]);
        }

        public static string FormatDataSize(double bytes, string suffix = "", int decimals = -1)
        {
            var (val, unit) = FormatDataSizeParts(bytes, decimals);
            return $"{val}{unit}{suffix}";
        }



        // =========================================================
        // 4. 评估逻辑 (原 MetricEvaluator)
        // =========================================================
        /// <summary>
        /// 判定某个监控项的显示状态（0 正常 / 1 警告 / 2 严重）。
        ///
        /// 【唯一入口】桌面主面板（MetricItem）、任务栏（TaskbarRenderer）、
        /// 网页端（LiteWebServer）都调用这一个方法，因此三端着色天然一致，
        /// 不要在任意一端再写一套阈值判断。
        ///
        /// 所有阈值都来自 Settings.Thresholds（类别默认）叠加
        /// Settings.StatusColorOverrides（单项覆盖），由 <see cref="ResolveRange"/> 合并，
        /// 判定本身交给纯函数 <see cref="StatusColorPolicy.EvaluateRule"/>。
        /// 代码里不再允许出现写死的 80/90/60/20。
        /// </summary>
        public static int GetState(string key, double value)
        {
            if (double.IsNaN(value)) return STATE_SAFE;
            if (key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase) && value < 0) return STATE_SAFE;

            var type = GetType(key);

            // 纯文本项（电池剩余时间/容量、已提交内存…）没有阈值语义，始终正常色
            if (type == MetricType.Text) return STATE_SAFE;

            // 电池电压：唯一一个「绝对值 + 反向」的项。
            // 电压高低不能用「相对学习上限的百分比」衡量（充满 12.6V 是 100%，
            // 掉到 11.5V 只有 91% 却已经该充电了），所以这里直接用原始伏数，
            // reverse=true：低于 Warn 黄、低于 Crit 红。
            if (type == MetricType.Voltage && IsBatteryKey(key))
            {
                return StatusColorPolicy.EvaluateRule(ResolveRange(key), value, true);
            }

            // 自适应指标（频率/功耗/转速/CPU与GPU电压/电流）：
            // 数值本身没有固定上限，判定用的是「相对学习上限的百分比」。
            // 默认阈值见 ThresholdsSet.Freq/Power/Rpm/Voltage/Current。
            if (type is MetricType.Frequency or MetricType.Power or MetricType.RPM or MetricType.Voltage or MetricType.Current)
            {
                double checkPercent = GetAdaptivePercentage(key, value) * 100.0;
                return StatusColorPolicy.EvaluateRule(ResolveRange(key), checkPercent, false);
            }

            // FPS 反向判定：帧率越高越好，低于阈值才报警（阈值见 Thresholds.Fps）
            if (type == MetricType.FPS)
            {
                return StatusColorPolicy.EvaluateRule(ResolveRange(key), value, true);
            }

            double checkValue = value;
            if (type is MetricType.DataSpeed or MetricType.DataSize)
            {
                checkValue = value / 1048576.0; // To MB
            }

            // 电池电量反向：低于阈值才报警（阈值见 Thresholds.BatPercent）
            if (key.Equals("BAT.Percent", StringComparison.OrdinalIgnoreCase))
            {
                return StatusColorPolicy.EvaluateRule(ResolveRange(key), checkValue, true);
            }

            return StatusColorPolicy.EvaluateRule(ResolveRange(key), checkValue, false);
        }

        /// <summary>是否为电池相关键（BAT.*）。用于把 BAT.Voltage 从「百分比电压」分支里摘出来。</summary>
        private static bool IsBatteryKey(string key)
            => !string.IsNullOrEmpty(key) && key.StartsWith("BAT", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 取某个监控项「当前生效」的阈值规则：类别默认（ThresholdsSet）叠加单项覆盖
        /// （Settings.StatusColorOverrides），覆盖里为 null 的字段回落到类别默认。
        /// 这是阈值读取的唯一入口，GetThresholds 只是它的一层兼容外壳。
        /// </summary>
        public static ValueRange ResolveRange(string key)
        {
            var cfg = Settings.Load();
            var th = cfg.Thresholds ?? new ThresholdsSet();

            var baseRange = GetCategoryRange(key, th);
            var ov = FindOverride(cfg, key);

            return StatusColorPolicy.Merge(baseRange, ov);
        }

        /// <summary>
        /// 取某个监控项实际的类别默认规则（不含单项覆盖）。按 MetricType 分发。
        /// </summary>
        public static ValueRange GetCategoryRange(string key, ThresholdsSet th)
        {
            if (th == null) th = new ThresholdsSet();
            var type = GetType(key);

            switch (type)
            {
                case MetricType.Temperature:
                    return th.Temp;

                case MetricType.DataSpeed:
                    if (key.StartsWith("NET", StringComparison.OrdinalIgnoreCase))
                        return HasUpMarker(key) ? th.NetUpMB : th.NetDownMB;
                    return th.DiskIOMB;

                case MetricType.DataSize:
                    return HasUpMarker(key) ? th.DataUpMB : th.DataDownMB;

                case MetricType.FPS:
                    return th.Fps;

                case MetricType.Frequency:
                    return th.Freq;

                case MetricType.Power:
                    return th.Power;

                case MetricType.RPM:
                    return th.Rpm;

                case MetricType.Voltage:
                    // 电池电压与 CPU/GPU 电压语义完全不同（绝对值 vs 相对上限），必须分开
                    return IsBatteryKey(key) ? th.BatVoltage : th.Voltage;

                case MetricType.Current:
                    return th.Current;

                case MetricType.Percent:
                    return key.Equals("BAT.Percent", StringComparison.OrdinalIgnoreCase) ? th.BatPercent : th.Load;

                default:
                    return th.Load;
            }
        }

        /// <summary>key 里是否带 UP 标记（NET.Up / DATA.DayUp / CPU.Upload 之类）。</summary>
        private static bool HasUpMarker(string key)
            => key.IndexOf("UP", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// 在 StatusColorOverrides 里查某个 key 的覆盖项。
        /// 先按原样精确命中（正常路径，零额外开销），未命中且配置里确有覆盖项时
        /// 再做一次忽略大小写的兜底（手改 settings.json 写错大小写时不至于静默失效）。
        /// </summary>
        private static StatusColorRule? FindOverride(Settings cfg, string key)
        {
            var dict = cfg.StatusColorOverrides;
            if (dict == null || dict.Count == 0 || string.IsNullOrEmpty(key)) return null;

            if (dict.TryGetValue(key, out var exact)) return exact;

            foreach (var kv in dict)
            {
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            }
            return null;
        }

        /// <summary>
        /// 取某个监控项「当前生效」的三色（正常 / 警告 / 严重），返回 hex 字符串。
        ///
        /// 空串表示「用主题色」：Core 层刻意不读 ThemeManager（保持 Core 不依赖 UI 主题），
        /// 由调用方在拿到空串时回落到 ValueSafe / ValueWarn / ValueCrit。
        /// </summary>
        public static (string normal, string warn, string crit) ResolveColor(string key)
        {
            var cfg = Settings.Load();
            var ov = FindOverride(cfg, key);
            if (ov == null) return ("", "", "");

            return (ov.NormalColor ?? "", ov.WarnColor ?? "", ov.CritColor ?? "");
        }

        /// <summary>
        /// 兼容旧签名：返回 (警告阈值, 严重阈值)。已转调 <see cref="ResolveRange"/>，
        /// 因此同样会带上单项覆盖。新代码请直接用 ResolveRange / GetState。
        /// </summary>
        public static (double warn, double crit) GetThresholds(string key)
        {
            var r = ResolveRange(key);
            return (r.Warn, r.Crit);
        }

        /// <summary>
        /// 计算进度条显示值 (0.0 - 1.0)
        /// 包含自适应最大值逻辑和最小视觉宽度修正 (5%)
        /// </summary>
        public static double GetProgressValue(string key, double value)
        {
            // 1. 获取基础百分比 (自适应或归一化)
            // [Refactor] Inlined GetUnifiedPercent logic
            var type = GetType(key);
            double rawPct;
            
            if (type is MetricType.Frequency or MetricType.Power or MetricType.RPM or MetricType.FPS or MetricType.Voltage or MetricType.Current)
                rawPct = GetAdaptivePercentage(key, value);
            else if (type == MetricType.Text)
                rawPct = 0.0;   // 纯文本项不画进度条
            else
                rawPct = value / 100.0;

            // 2. 负值处理 (充电状态) - 统一返回 1.0 (满条)，颜色由状态决定
            if (rawPct < 0) rawPct = Math.Abs(rawPct);

            // 3. 归一化到 [0.0, 1.0]。
            // 注意：这里不再使用 Math.Max(0.05, ...) 的「视觉下限」。
            // 5% 下限会把 0 值抬成 5%，让「0 占用 / 0 功率」看起来仍有负载，
            // 与真实读数矛盾；需要不画条的指标由 BarVisibilityShouldDraw 统一过滤。
            if (double.IsNaN(rawPct) || double.IsInfinity(rawPct)) return 0.0;
            return Math.Min(1.0, Math.Max(0.0, rawPct));
        }

        public static double GetAdaptivePercentage(string key, double val)
        {
            var cfg = Settings.Load();
            float max = 1.0f;

            if (key == "CPU.Clock") max = cfg.RecordedMaxCpuClock;
            else if (key == "CPU.Power") max = cfg.RecordedMaxCpuPower;
            else if (key == "GPU.Clock") max = cfg.RecordedMaxGpuClock;
            else if (key == "GPU.Power") max = cfg.RecordedMaxGpuPower;
            else if (key == "CPU.Fan") max = cfg.RecordedMaxCpuFan;
            else if (key == "CPU.Pump") max = cfg.RecordedMaxCpuPump;
            else if (key == "CASE.Fan") max = cfg.RecordedMaxChassisFan;
            else if (key == "GPU.Fan") max = cfg.RecordedMaxGpuFan;
            else if (key == "FPS") max = cfg.RecordedMaxFps;
            else if (key == "CPU.Voltage") max = cfg.RecordedMaxCpuVoltage;
            else if (key == "BAT.Power") max = cfg.RecordedMaxBatPower;
            else if (key == "BAT.Voltage") max = cfg.RecordedMaxBatVoltage;
            else if (key == "BAT.Current") max = cfg.RecordedMaxBatCurrent;
            else if (MultiDeviceKeys.IsMultiDeviceKey(key))
            {
                // [多设备] GPU2.Clock / GPU2.Power / GPU2.Fan / NET2.* / DISK2.* …
                // 这些键目前共用首选设备学习到的上限（异构双卡会略有偏差，
                // 但总比 max=1 被截成满条好）。取不到上限时仍返回 0、不画条。
                max = GetMultiDeviceMax(cfg, key);
            }

            // 上限缺失（旧配置里为 0，或被用户清空）时不画条：原来兜底成 1 会让
            // 11.9V 的电压直接算成 1190% 再截成满条，看起来像真的。
            // 正常上限都在 1 以上（电压 1.6V、电流 5A…），不会误伤。
            if (max <= 0f) return 0.0;
            double pct = val / max;
            return pct > 1.0 ? 1.0 : pct;
        }
        
        /// <summary>
        /// [多设备] 取额外设备键对应的上限：GPU2.Clock → RecordedMaxGpuClock、
        /// GPU2.Fan → RecordedMaxGpuFan、CPU 之外的其它键返回 0（不画条）。
        /// </summary>
        private static float GetMultiDeviceMax(Settings cfg, string key)
        {
            string leaf = MultiDeviceKeys.LeafOfKey(key);
            string category = MultiDeviceKeys.CategoryOfKey(key);

            if (string.Equals(category, "GPU", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(leaf, "Clock", StringComparison.OrdinalIgnoreCase)) return cfg.RecordedMaxGpuClock;
                if (string.Equals(leaf, "Power", StringComparison.OrdinalIgnoreCase)) return cfg.RecordedMaxGpuPower;
                if (string.Equals(leaf, "Fan", StringComparison.OrdinalIgnoreCase)) return cfg.RecordedMaxGpuFan;
                if (string.Equals(leaf, "Voltage", StringComparison.OrdinalIgnoreCase)) return cfg.RecordedMaxCpuVoltage;
            }

            // NET / DISK 的速率类指标没有天然上限，不画条（返回 0）
            return 0f;
        }

        // =========================================================
        // 5. 基础转换
        // =========================================================
        public static int ParseInt(string s) => int.TryParse(new string(s?.Where(c => char.IsDigit(c) || c == '-').ToArray()), out int v) ? v : 0;
        public static double ParseDouble(string s) => double.TryParse(new string(s?.Where(c => char.IsDigit(c) || c == '.' || c == '-').ToArray()), out double v) ? v : 0;
        public static string ToStr(double v, string format = "F1") => v.ToString(format);
    }
}
