using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LiteMonitor.src.SystemServices
{
    /// <summary>
    /// 电池相关常量（Windows 电源管理 IOCTL 定义）。
    /// </summary>
    public static class BatteryConstants
    {
        public const uint UnknownCapacity = 0xFFFFFFFF;
        public const uint UnknownVoltage = 0xFFFFFFFF;
        public const int UnknownRate = unchecked((int)0x80000000);

        public const uint PowerStateOnline = 0x1;
        public const uint PowerStateDischarging = 0x2;
        public const uint PowerStateCharging = 0x4;
        public const uint PowerStateCritical = 0x8;
    }

    /// <summary>
    /// 电池静态信息（来自 IOCTL_BATTERY_QUERY_INFORMATION）。
    /// </summary>
    public readonly struct BatteryDeviceInfo
    {
        public uint DesignedCapacityMWh { get; }
        public uint FullChargedCapacityMWh { get; }
        public string Chemistry { get; }

        public BatteryDeviceInfo(uint designedCapacityMWh, uint fullChargedCapacityMWh, string? chemistry)
        {
            DesignedCapacityMWh = designedCapacityMWh;
            FullChargedCapacityMWh = fullChargedCapacityMWh;
            Chemistry = chemistry ?? string.Empty;
        }

        /// <summary>
        /// 解析 BATTERY_INFORMATION 输出缓冲区。
        /// 实测不同 ACPI 驱动返回的布局并不一致：一部分驱动带 Reserved[4]（Chemistry@12、Designed@16、Full@20），
        /// 另一部分不带（Chemistry@8、Designed@12、Full@16，返回 36 字节）。
        /// 这里按“化学字符串位置 + 容量合理性”自动识别，避免套用文档结构导致数值错位。
        /// </summary>
        public static BatteryDeviceInfo ParseInformation(byte[]? buffer, int length)
        {
            if (buffer == null || length < 24 || buffer.Length < length)
                return default;

            bool compact = length < 40 || LooksLikeChemistry(buffer, 8) || !LooksLikeChemistry(buffer, 12);
            var candidate = TryLayout(buffer, length, compact);
            if (!IsSane(candidate))
            {
                var alternative = TryLayout(buffer, length, !compact);
                if (IsSane(alternative)) return alternative;
            }
            return candidate;
        }

        private static BatteryDeviceInfo TryLayout(byte[] buffer, int length, bool compact)
        {
            int chemistryOffset = compact ? 8 : 12;
            int designedOffset = compact ? 12 : 16;
            int fullOffset = compact ? 16 : 20;
            if (fullOffset + 4 > length)
                return default;

            uint designed = BitConverter.ToUInt32(buffer, designedOffset);
            uint full = BitConverter.ToUInt32(buffer, fullOffset);
            return new BatteryDeviceInfo(designed, full, ReadChemistry(buffer, chemistryOffset, length));
        }

        private static bool IsSane(BatteryDeviceInfo info)
        {
            const uint maxCapacity = 5_000_000; // mWh，覆盖常见笔记本电池
            return info.DesignedCapacityMWh > 0
                && info.FullChargedCapacityMWh > 0
                && info.DesignedCapacityMWh <= maxCapacity
                && info.FullChargedCapacityMWh <= maxCapacity
                && info.FullChargedCapacityMWh <= info.DesignedCapacityMWh * 2 + 1000;
        }

        private static bool LooksLikeChemistry(byte[] buffer, int offset)
        {
            if (offset + 4 > buffer.Length) return false;
            for (int i = 0; i < 4; i++)
            {
                byte c = buffer[offset + i];
                if (c < 0x20 || c > 0x7E) return false;
            }
            return true;
        }

        private static string ReadChemistry(byte[] buffer, int offset, int length)
        {
            if (offset + 4 > length) return string.Empty;
            var chars = new char[4];
            for (int i = 0; i < 4; i++)
            {
                byte c = buffer[offset + i];
                if (c == 0) break;
                chars[i] = (char)c;
            }
            return new string(chars).Trim();
        }
    }

    /// <summary>
    /// 电池实时状态（来自 IOCTL_BATTERY_QUERY_STATUS）。
    /// </summary>
    public readonly struct BatteryDeviceStatus
    {
        public uint PowerState { get; }
        public uint RemainingCapacityMWh { get; }
        public uint VoltageMillivolts { get; }
        public int RateMilliwatts { get; }

        public BatteryDeviceStatus(uint powerState, uint remainingCapacityMWh, uint voltageMillivolts, int rateMilliwatts)
        {
            PowerState = powerState;
            RemainingCapacityMWh = remainingCapacityMWh;
            VoltageMillivolts = voltageMillivolts;
            RateMilliwatts = rateMilliwatts;
        }

        public bool IsCapacityUnknown => RemainingCapacityMWh == BatteryConstants.UnknownCapacity;
        public bool IsVoltageUnknown => VoltageMillivolts == BatteryConstants.UnknownVoltage;
        public bool IsRateUnknown => RateMilliwatts == BatteryConstants.UnknownRate;
    }

    /// <summary>
    /// 电池设备访问抽象，便于在无电池设备的环境（CI）中做自动化测试。
    /// </summary>
    public interface IBatteryTransport
    {
        bool TryQueryTag(out uint tag);
        bool TryQueryInformation(uint tag, out BatteryDeviceInfo info);
        bool TryQueryStatus(uint tag, out BatteryDeviceStatus status);

        /// <summary>关闭当前设备句柄，下次查询时重新枚举并打开。</summary>
        void Reset();
    }

    /// <summary>
    /// Win32 电池设备访问：SetupDi 枚举电池设备，IOCTL 读取 tag / 信息 / 状态。
    /// 句柄失效（睡眠唤醒、驱动重枚举、电池热插拔）时由上层 Reset 关闭并重开。
    /// </summary>
    public sealed class Win32BatteryTransport : IBatteryTransport
    {
        private const string BatteryInterfaceGuid = "72631E54-78A4-11D0-BCF7-00AA00B7B32A";

        private const uint DigcfPresent = 0x00000002;
        private const uint DigcfDeviceInterface = 0x00000010;
        private const uint GenericRead = 0x80000000;
        private const uint GenericWrite = 0x40000000;
        private const uint FileShareRead = 0x00000001;
        private const uint FileShareWrite = 0x00000002;
        private const uint OpenExisting = 3;
        private const uint FileAttributeNormal = 0x00000080;

        private const uint IoctlBatteryQueryTag = 0x294040;
        private const uint IoctlBatteryQueryInformation = 0x294044;
        private const uint IoctlBatteryQueryStatus = 0x29404C;
        private const int BatteryInformationLevel = 0;

        private readonly object _sync = new object();
        private SafeFileHandle? _handle;

        public bool TryQueryTag(out uint tag)
        {
            lock (_sync)
            {
                tag = 0;
                if (!EnsureOpen()) return false;
                if (!QueryTag(_handle!, out tag))
                {
                    CloseHandle();
                    return false;
                }
                return tag != 0;
            }
        }

        public bool TryQueryInformation(uint tag, out BatteryDeviceInfo info)
        {
            lock (_sync)
            {
                info = default;
                if (!EnsureOpen()) return false;

                var input = new byte[12];
                BitConverter.GetBytes(tag).CopyTo(input, 0);
                BitConverter.GetBytes(BatteryInformationLevel).CopyTo(input, 4);
                BitConverter.GetBytes(0).CopyTo(input, 8);

                var output = new byte[64];
                if (!DeviceIoControl(_handle!, IoctlBatteryQueryInformation, input, input.Length, output, output.Length, out int returned, IntPtr.Zero))
                {
                    CloseHandle();
                    return false;
                }

                info = BatteryDeviceInfo.ParseInformation(output, returned);
                return info.DesignedCapacityMWh > 0 || info.FullChargedCapacityMWh > 0;
            }
        }

        public bool TryQueryStatus(uint tag, out BatteryDeviceStatus status)
        {
            lock (_sync)
            {
                status = default;
                if (!EnsureOpen()) return false;

                // BATTERY_WAIT_STATUS: Tag, Timeout, PowerState, LowCapacity, HighCapacity
                var input = new byte[20];
                BitConverter.GetBytes(tag).CopyTo(input, 0);
                BitConverter.GetBytes(0).CopyTo(input, 4);
                BitConverter.GetBytes(0u).CopyTo(input, 8);
                BitConverter.GetBytes(0u).CopyTo(input, 12);
                BitConverter.GetBytes(0u).CopyTo(input, 16);

                // BATTERY_STATUS: PowerState, Capacity, Voltage, Rate
                var output = new byte[16];
                if (!DeviceIoControl(_handle!, IoctlBatteryQueryStatus, input, input.Length, output, output.Length, out int returned, IntPtr.Zero))
                {
                    CloseHandle();
                    return false;
                }
                if (returned < 16)
                    return false;

                status = new BatteryDeviceStatus(
                    BitConverter.ToUInt32(output, 0),
                    BitConverter.ToUInt32(output, 4),
                    BitConverter.ToUInt32(output, 8),
                    BitConverter.ToInt32(output, 12));
                return true;
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                CloseHandle();
            }
        }

        private bool EnsureOpen()
        {
            if (_handle != null && !_handle.IsInvalid && !_handle.IsClosed)
                return true;

            CloseHandle();

            var interfaceGuid = new Guid(BatteryInterfaceGuid);
            IntPtr deviceInfoSet = SetupDiGetClassDevs(ref interfaceGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == new IntPtr(-1))
                return false;

            try
            {
                for (uint index = 0; ; index++)
                {
                    var interfaceData = new SpDeviceInterfaceData
                    {
                        cbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
                    };

                    if (!SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref interfaceGuid, index, ref interfaceData))
                        break;

                    if (!TryOpenInterface(deviceInfoSet, ref interfaceData))
                        continue;

                    return true;
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }

            return false;
        }

        private bool TryOpenInterface(IntPtr deviceInfoSet, ref SpDeviceInterfaceData interfaceData)
        {
            SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
            if (requiredSize == 0)
                return false;

            IntPtr detail = Marshal.AllocHGlobal((int)requiredSize);
            try
            {
                // SP_DEVICE_INTERFACE_DETAIL_DATA.cbSize：x64 为 8，x86 为 6
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, detail, requiredSize, out _, IntPtr.Zero))
                    return false;

                string? path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                if (string.IsNullOrWhiteSpace(path))
                    return false;

                SafeFileHandle handle = CreateFile(path, GenericRead | GenericWrite,
                    FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, FileAttributeNormal, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    handle.Dispose();
                    return false;
                }

                if (QueryTag(handle, out uint tag) && tag != 0)
                {
                    _handle = handle;
                    return true;
                }

                handle.Dispose();
                return false;
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
            }
        }

        private void CloseHandle()
        {
            _handle?.Dispose();
            _handle = null;
        }

        private static bool QueryTag(SafeFileHandle handle, out uint tag)
        {
            tag = 0;
            var input = new byte[4]; // Timeout = 0
            var output = new byte[4];
            if (!DeviceIoControl(handle, IoctlBatteryQueryTag, input, input.Length, output, output.Length, out int returned, IntPtr.Zero))
                return false;
            if (returned < 4)
                return false;

            tag = BitConverter.ToUInt32(output, 0);
            return true;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpDeviceInterfaceData
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
            ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
            IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
            IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode,
            byte[]? inBuffer, int inBufferSize, byte[]? outBuffer, int outBufferSize, out int bytesReturned, IntPtr overlapped);
    }
}
