using System;

namespace LiteMonitor.src.SystemServices
{
    /// <summary>
    /// 一次电池读取的结果。所有数值均为可选，读取不到的字段 Use HasXxx 判断。
    /// 功耗/电流符号约定与界面一致：插电（或充电）为正，放电为负。
    /// </summary>
    public readonly struct BatteryReading
    {
        public bool HasPercent { get; }
        public float Percent { get; }
        public bool HasPower { get; }
        public float PowerWatts { get; }
        public bool HasVoltage { get; }
        public float VoltageVolts { get; }
        public bool HasCurrent { get; }
        public float CurrentAmps { get; }
        public bool AcOnline { get; }
        public bool Charging { get; }
        public uint Tag { get; }

        public BatteryReading(float? percent, float? powerWatts, float? voltageVolts, float? currentAmps,
            bool acOnline, bool charging, uint tag)
        {
            HasPercent = percent.HasValue;
            Percent = percent ?? 0f;
            HasPower = powerWatts.HasValue;
            PowerWatts = powerWatts ?? 0f;
            HasVoltage = voltageVolts.HasValue;
            VoltageVolts = voltageVolts ?? 0f;
            HasCurrent = currentAmps.HasValue;
            CurrentAmps = currentAmps ?? 0f;
            AcOnline = acOnline;
            Charging = charging;
            Tag = tag;
        }

        public bool IsValid => HasPercent || HasPower || HasVoltage || HasCurrent;
    }

    /// <summary>
    /// 电池读取器：设备句柄失效、电池 tag 变化、读取超时后自动重开设备并恢复，
    /// 不依赖 LHM 的电池句柄（LHM 句柄失效后会永久轮询旧值，导致数值卡死）。
    /// 核心逻辑与 Win32 访问解耦，通过 IBatteryTransport 注入，便于自动化测试。
    /// </summary>
    public sealed class BatteryReader
    {
        /// <summary>同一轮刷新内 4 个电池指标共用一次读取结果。</summary>
        public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromMilliseconds(250);

        /// <summary>连续这么久没有成功读取，主动重开设备（自愈）。</summary>
        public static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(30);

        /// <summary>读取失败后的退避时间，避免无电池设备时反复枚举。</summary>
        public static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(2);

        private readonly object _gate = new object();
        private readonly IBatteryTransport _transport;
        private readonly Func<DateTime> _clock;

        private uint _tag;
        private BatteryDeviceInfo _info;
        private bool _hasInfo;
        private bool _hasCachedReading;
        private BatteryReading _cachedReading;
        private DateTime _cachedAt = DateTime.MinValue;
        private DateTime _lastSuccessAt = DateTime.MinValue;
        private DateTime _nextAttemptAt = DateTime.MinValue;

        public BatteryReader(IBatteryTransport transport, Func<DateTime>? clock = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _clock = clock ?? (() => DateTime.UtcNow);
        }

        /// <summary>最近一次成功读取的时间；从未成功时为 DateTime.MinValue。</summary>
        public DateTime LastSuccessAt
        {
            get { lock (_gate) return _lastSuccessAt; }
        }

        /// <summary>
        /// 尝试读取电池状态。返回 false 表示当前设备不可用（调用方可回退到其他数据源）。
        /// 内部会校验电池 tag，失败时关闭句柄、重新枚举并重试一次。
        /// </summary>
        public bool TryRead(out BatteryReading reading)
        {
            lock (_gate)
            {
                DateTime now = _clock();
                reading = default;

                if (_hasCachedReading && now - _cachedAt < DefaultCacheTtl)
                {
                    reading = _cachedReading;
                    return true;
                }

                if (now < _nextAttemptAt)
                    return false;

                // 自愈：长时间没有成功读取，先重开设备句柄再试
                if (_lastSuccessAt != DateTime.MinValue && now - _lastSuccessAt > RecoveryInterval)
                    _transport.Reset();

                if (TryReadCore(now, out reading))
                    return true;

                // 句柄失效 / 电池热插拔 / tag 失效：立即重开设备再试一次
                _transport.Reset();
                _hasInfo = false;
                if (TryReadCore(now, out reading))
                    return true;

                _nextAttemptAt = now + FailureBackoff;
                _hasCachedReading = false;
                return false;
            }
        }

        /// <summary>手动重置：关闭句柄并清空缓存，下次读取重新枚举设备。</summary>
        public void Reset()
        {
            lock (_gate)
            {
                _transport.Reset();
                _hasInfo = false;
                _hasCachedReading = false;
                _lastSuccessAt = DateTime.MinValue;
                _nextAttemptAt = DateTime.MinValue;
            }
        }

        private bool TryReadCore(DateTime now, out BatteryReading reading)
        {
            reading = default;

            if (!_transport.TryQueryTag(out uint tag) || tag == 0)
                return false;

            if (!_hasInfo || tag != _tag)
            {
                if (!_transport.TryQueryInformation(tag, out BatteryDeviceInfo info))
                    return false;

                if (info.FullChargedCapacityMWh == 0 && info.DesignedCapacityMWh == 0)
                    return false;

                _tag = tag;
                _info = info;
                _hasInfo = true;
            }

            if (!_transport.TryQueryStatus(tag, out BatteryDeviceStatus status))
                return false;

            BatteryReading result = BuildReading(status, _info, tag);
            if (!result.IsValid)
                return false;

            _cachedReading = result;
            _cachedAt = now;
            _hasCachedReading = true;
            _lastSuccessAt = now;
            reading = result;
            return true;
        }

        /// <summary>
        /// 由设备状态构造读数（纯函数，便于测试）。插电/充电时功耗为正，放电时为负。
        /// </summary>
        public static BatteryReading BuildReading(BatteryDeviceStatus status, BatteryDeviceInfo info, uint tag)
        {
            bool online = (status.PowerState & BatteryConstants.PowerStateOnline) != 0;
            bool charging = (status.PowerState & BatteryConstants.PowerStateCharging) != 0;
            bool discharging = (status.PowerState & BatteryConstants.PowerStateDischarging) != 0;

            // 有些机器会同时置位 Online 与 Discharging，以放电状态为准
            if (discharging && !charging)
                online = false;

            float? percent = CalculatePercent(status.RemainingCapacityMWh, info.FullChargedCapacityMWh);
            float? voltage = status.IsVoltageUnknown || status.VoltageMillivolts == 0
                ? null
                : status.VoltageMillivolts / 1000f;
            float? power = status.IsRateUnknown ? null : CalculatePowerWatts(status.RateMilliwatts, online);
            float? current = power.HasValue && voltage.HasValue && voltage.Value > 0
                ? power.Value / voltage.Value
                : (float?)null;

            return new BatteryReading(percent, power, voltage, current, online, charging, tag);
        }

        /// <summary>电量百分比 = 剩余容量 / 满电容量，裁剪到 0-100；容量未知返回 null。</summary>
        public static float? CalculatePercent(uint remainingCapacityMWh, uint fullChargedCapacityMWh)
        {
            if (fullChargedCapacityMWh == 0 || fullChargedCapacityMWh == BatteryConstants.UnknownCapacity)
                return null;
            if (remainingCapacityMWh == BatteryConstants.UnknownCapacity)
                return null;

            float percent = remainingCapacityMWh * 100f / fullChargedCapacityMWh;
            if (float.IsNaN(percent) || float.IsInfinity(percent))
                return null;
            return Math.Clamp(percent, 0f, 100f);
        }

        /// <summary>
        /// 由驱动上报的 mW 速率换算功耗（W）。驱动符号不可靠，统一按是否插电决定正负，
        /// 与 BatteryService 原有约定保持一致。
        /// </summary>
        public static float CalculatePowerWatts(int rateMilliwatts, bool acOnline)
        {
            float watts = rateMilliwatts / 1000f;
            return acOnline ? Math.Abs(watts) : -Math.Abs(watts);
        }
    }
}
