using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;
using LiteMonitor.src.Core;

namespace LiteMonitor.src.SystemServices
{
    /// <summary>
    /// 电池服务：专门处理电池状态识别、数值计算及模拟测试逻辑
    /// </summary>
    public static class BatteryService
    {
        /// <summary>
        /// 原生电池读取器：每次读取都校验电池 tag，句柄失效或读取超时后自动关句柄、重新枚举，
        /// 解决 LHM 电池句柄失效后永久返回旧值、必须重启软件才恢复的问题。
        /// </summary>
        private static readonly BatteryReader _nativeReader = new BatteryReader(new Win32BatteryTransport());

        /// <summary>诊断/测试用：直接访问原生读取器。</summary>
        public static BatteryReader NativeReader => _nativeReader;

        /// <summary>手动重置原生读取器（排查电池设备状态时使用）。</summary>
        public static void ResetNativeReader() => _nativeReader.Reset();

        /// <summary>
        /// 直接把原生读取的完整结构体交给上层（剩余容量/满充容量/可用时间等显示项使用）。
        /// 复用 TryRead 的缓存，不会额外触发一次设备读取；返回 false 表示当前无可用原生读数。
        /// </summary>
        public static bool TryReadNative(out BatteryReading reading) => _nativeReader.TryRead(out reading);

        /// <summary>
        /// 获取电池相关数值
        /// </summary>
        public static float? GetBatteryValue(string key, Dictionary<string, ISensor> sensorCache)
        {
            // 1. 模拟模式逻辑 (用于 UI 测试)
            bool simulateBattery = false; // 默认关闭，可根据需要开启
            if (simulateBattery)
            {
                return GetSimulatedValue(key);
            }

            // 2. 优先原生读取：自愈重连，不受 LHM 电池句柄失效影响
            if (_nativeReader.TryRead(out BatteryReading native))
            {
                switch (key)
                {
                    case "BAT.Percent":
                        if (native.HasPercent) return native.Percent;
                        break;
                    case "BAT.Power":
                        if (native.HasPower) return native.PowerWatts;
                        break;
                    case "BAT.Voltage":
                        if (native.HasVoltage) return native.VoltageVolts;
                        break;
                    case "BAT.Current":
                        if (native.HasCurrent) return native.CurrentAmps;
                        break;
                    default:
                        break;
                }
            }

            // 3. 真实硬件逻辑（LHM 传感器兜底）
            if (sensorCache != null && sensorCache.TryGetValue(key, out var sensor) && sensor.Value.HasValue)
            {
                float val = sensor.Value.Value;

                // 符号修正：充电时功耗/电流应为正号，放电时为负号
                if (key == "BAT.Power" || key == "BAT.Current")
                {
                    var powerStatus = MetricUtils.GetPowerStatus();

                    // [Fix] 简化且强制的符号修正逻辑
                    // 无论传感器原始值是正还是负（不同驱动标准不一），
                    // 我们只根据"是否插电"来强制赋予符号。

                    if (powerStatus.AcOnline)
                    {
                        // 插电状态 (AcOnline=true) -> 视为输入/充电 -> 正数
                        val = Math.Abs(val);
                    }
                    else
                    {
                        // 电池供电状态 (AcOnline=false) -> 视为输出/放电 -> 负数
                        // ★ 强制取负绝对值，确保一定是负数
                        val = -Math.Abs(val);
                    }
                }
                return val;
            }

            return null;
        }

        private static float? GetSimulatedValue(string key)
        {
            var now = DateTime.Now;
            int sec = now.Second;

            // 前 30 秒：模拟 [高负载放电]，后 30 秒：模拟 [快充]
            bool isCharging = sec >= 30;

            float voltage = isCharging
                ? 15.5f + ((sec - 30) * 0.05f)
                : 16.8f - (sec * 0.06f);

            float power = isCharging ? -65.0f - (sec % 5) * 4.0f : 25.0f + (sec % 3) * 5.0f;
            float current = power / voltage;
            float percent = isCharging ? (sec - 30) * (100.0f / 30.0f) : 100.0f - (sec * (100.0f / 30.0f));

            return key switch
            {
                "BAT.Percent" => Math.Clamp(percent, 0f, 100f),
                "BAT.Power" => power,
                "BAT.Voltage" => voltage,
                "BAT.Current" => current,
                _ => null
            };
        }
    }
}
