using System;
using System.Runtime.InteropServices;

namespace LiteMonitor
{
    /// <summary>
    /// 电池「可用区间」：下限取系统关键电量阈值，上限取满充容量。
    /// 用于把剩余时间从「倒数到 0 Wh（真正关机）」改成「倒数到关键电量」。
    ///
    /// 数据来源：CallNtPowerInformation(PowerInformationLevel=5 = SystemBatteryState)。
    /// 该结构里的 DefaultAlert2 是「关键电量」阈值（mWh），DefaultAlert1 是「低电量」阈值，
    /// 与电源选项里「关键电池电量水平」对应；读不到时返回 null，调用方退回旧算法。
    /// </summary>
    public static class BatteryUsableRange
    {
        /// <summary>系统电池状态（POWER_INFORMATION_LEVEL 5）。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_BATTERY_STATE
        {
            public byte AcOnLine;
            public byte BatteryPresent;
            public byte Charging;
            public byte Discharging;
            public byte Spare1_0;
            public byte Spare1_1;
            public byte Spare1_2;
            public uint MaxCapacity;
            public uint RemainingCapacity;
            public uint Rate;
            public uint EstimationTime;
            public uint DefaultAlert1; // 低电量阈值 mWh
            public uint DefaultAlert2; // 关键电量阈值 mWh
        }

        private const int SystemBatteryStateLevel = 5;

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern uint CallNtPowerInformation(
            int informationLevel, IntPtr inputBuffer, uint inputBufferSize,
            IntPtr outputBuffer, uint outputBufferSize);

        /// <summary>
        /// 读取系统关键电量阈值（mWh）。返回 null 表示本机读不到或数值不可信。
        /// </summary>
        public static float? TryGetCriticalCapacityWh()
        {
            try
            {
                int size = Marshal.SizeOf(typeof(SYSTEM_BATTERY_STATE));
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    uint rc = CallNtPowerInformation(
                        SystemBatteryStateLevel, IntPtr.Zero, 0, buf, (uint)size);
                    if (rc != 0) return null;

                    var st = (SYSTEM_BATTERY_STATE)Marshal.PtrToStructure(
                        buf, typeof(SYSTEM_BATTERY_STATE))!;

                    if (st.BatteryPresent == 0) return null;

                    // 阈值必须小于满充容量，否则「可用区间」不成立（有的机器不给这个值）
                    uint crit = st.DefaultAlert2;
                    if (crit == 0 || crit == uint.MaxValue) return null;
                    if (st.MaxCapacity != 0 && crit >= st.MaxCapacity) return null;

                    return crit / 1000f;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 按「可用区间」重算剩余时间：把剩余容量先减去关键电量下限，再除以平均功耗。
        /// fullWh 是满充容量（上限 = 100%），criticalWh 是关键电量下限。
        /// 返回 null 表示此刻无法可信估算，调用方应显示占位符并沿用旧逻辑。
        /// </summary>
        public static double? ComputeRemainSecondsInRange(
            float remainingWh, float fullWh, float criticalWh, double avgAbsPower)
        {
            if (double.IsNaN(avgAbsPower) || double.IsInfinity(avgAbsPower) || avgAbsPower < 0.5)
                return null;

            // 下限必须落在 [0, 满充) 之内，否则区间没有意义
            if (criticalWh < 0f) criticalWh = 0f;
            if (fullWh > 0f && criticalWh >= fullWh) return null;

            double usable = (double)remainingWh - criticalWh;
            // 已经掉到关键电量以下：可用区间用尽
            if (usable <= 0.0) return 0.0;

            double seconds = usable / avgAbsPower * 3600.0;
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > 360000)
                return null;

            return seconds;
        }
    }
}
