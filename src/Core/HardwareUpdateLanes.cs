using System;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// 硬件采样通道。每个通道独立刷新、完成后各自通知界面重绘，
    /// 某个硬件不响应时不会阻塞其它通道。
    /// </summary>
    public enum HardwareUpdateLane
    {
        None = 0,
        Cpu = 1,
        Gpu = 2,
        Memory = 3,
        Battery = 4,
        Network = 5,
        Storage = 6,
        Mobo = 7
    }

    /// <summary>
    /// 监控键到采样通道的唯一映射。
    /// 取值时若对应通道正在采样，直接返回上一帧有效值，
    /// 避免读到硬件库正在写入的传感器对象。
    /// </summary>
    public static class HardwareUpdateLanes
    {
        public static HardwareUpdateLane ForKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return HardwareUpdateLane.None;

            // 风扇/水泵由主板/控制器硬件树提供，不是 CPU 硬件本身。
            if (key == "CPU.Fan" || key == "CPU.Pump" || key == "CASE.Fan")
                return HardwareUpdateLane.Mobo;

            if (key.StartsWith("GPU", StringComparison.Ordinal)) return HardwareUpdateLane.Gpu;
            if (key.StartsWith("CPU", StringComparison.Ordinal)) return HardwareUpdateLane.Cpu;
            if (key.StartsWith("MEM", StringComparison.Ordinal)) return HardwareUpdateLane.Memory;
            if (key.StartsWith("BAT", StringComparison.Ordinal)) return HardwareUpdateLane.Battery;
            if (key.StartsWith("MOBO", StringComparison.Ordinal)) return HardwareUpdateLane.Mobo;
            if (key.StartsWith("NET", StringComparison.Ordinal) ||
                key.StartsWith("DATA", StringComparison.Ordinal)) return HardwareUpdateLane.Network;
            if (key.StartsWith("DISK", StringComparison.Ordinal)) return HardwareUpdateLane.Storage;

            return HardwareUpdateLane.None;
        }
    }
}