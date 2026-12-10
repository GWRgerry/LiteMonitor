using System;
using System.IO;
using System.Text;

namespace LiteMonitor
{
    /// <summary>
    /// 存储监控崩溃护栏。
    ///
    /// 背景：磁盘 SMART 数据的采集由 LibreHardwareMonitorLib 依赖的 DiskInfoToolkit 完成，
    /// 它在后台「设备变更监听」线程里直接解析 SMART 属性。该线程完全在第三方库内部，
    /// 我们既无法加 try/catch，也无法单独关闭它（LHM 的 StorageGroup 构造时订阅、
    /// Close() 才解绑）。一旦厂商固件/RAID 柜返回非常规属性，就会在
    /// SmartAttributeHandler.CheckSmartAttributeCorrect / IdentifyStorageController
    /// 里抛 NullReferenceException，进程直接退出（上游 #664、#582、#579）。
    ///
    /// 能做的兜底是「崩过一次就不再崩」：
    ///   启动时检查 LiteMonitor_Error.log，只要出现 DiskInfoToolkit 的崩溃轨迹，
    ///   就把存储监控关掉并记下「已自动降级」，避免用户每次开机都崩一遍。
    /// 用户可以在设置页手动重新打开（重新打开会清掉降级标记）。
    /// </summary>
    public static class StorageCrashGuard
    {
        /// <summary>崩溃日志里用来识别「存储监控崩溃」的特征串。</summary>
        private static readonly string[] Markers =
        {
            "DiskInfoToolkit",
            "SmartAttributeHandler",
            "IdentifyStorageController"
        };

        /// <summary>重复命中多少次才认为需要降级（1 次可能就是偶发）。</summary>
        private const int HitThreshold = 2;

        public static string GetCrashLogPath()
            => Path.Combine(AppContext.BaseDirectory, "LiteMonitor_Error.log");

        /// <summary>
        /// 在硬件监控初始化之前调用。返回 true 表示本次运行应启用存储监控。
        /// </summary>
        public static bool Apply(Settings? settings)
        {
            if (settings == null) return false;

            // 已经降级过：直接沿用，不重复扫日志。
            if (settings.StorageMonitorAutoDisabled)
            {
                settings.StorageMonitorEnabled = false;
                return false;
            }

            // 用户主动关掉的：尊重用户选择，不再自动打开。
            if (!settings.StorageMonitorEnabled)
            {
                return false;
            }

            if (!DetectRepeatedStorageCrash(out int hits))
            {
                return true;
            }

            // 命中足够多次：自动降级并把原因写清楚，避免用户以为磁盘监控「莫名其妙消失了」。
            settings.StorageMonitorEnabled = false;
            settings.StorageMonitorAutoDisabled = true;
            AppendNote(settings, hits);
            return false;
        }

        /// <summary>
        /// 扫描崩溃日志，统计存储监控相关崩溃的次数。
        /// </summary>
        public static bool DetectRepeatedStorageCrash(out int hits)
        {
            hits = 0;
            try
            {
                string path = GetCrashLogPath();
                if (!File.Exists(path)) return false;

                // 日志只追加、可能很大；只读尾部 64 KB 就够判断最近的崩溃。
                const long MaxBytes = 64 * 1024;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                long start = Math.Max(0, fs.Length - MaxBytes);
                fs.Seek(start, SeekOrigin.Begin);

                string tail;
                using (var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true))
                {
                    tail = sr.ReadToEnd();
                }

                // 每个崩溃段落只算一次：按分隔线切开，逐段判断。
                string[] blocks = tail.Split(new[] { "==================================================" }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < blocks.Length; i++)
                {
                    string block = blocks[i];
                    bool isStorageCrash = false;
                    for (int m = 0; m < Markers.Length; m++)
                    {
                        if (block.IndexOf(Markers[m], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            isStorageCrash = true;
                            break;
                        }
                    }
                    if (isStorageCrash) hits++;
                }

                return hits >= HitThreshold;
            }
            catch
            {
                // 日志读不了不该影响启动，按「没检测到」处理。
                return false;
            }
        }

        /// <summary>把降级原因追加到崩溃日志，方便用户和我们排查。</summary>
        private static void AppendNote(Settings settings, int hits)
        {
            try
            {
                string note = "==================================================\n" +
                              $"[Time]: {DateTime.Now}\n" +
                              "[Source]: StorageCrashGuard\n" +
                              "[Message]: 检测到 " + hits + " 次存储监控（DiskInfoToolkit）崩溃，已自动关闭磁盘 SMART 监控。\n" +
                              "           磁盘温度等指标将不再显示；可在「设置 → 硬件 → 磁盘」里手动重新开启。\n" +
                              "==================================================\n\n";
                File.AppendAllText(GetCrashLogPath(), note, Encoding.UTF8);
            }
            catch { }
        }
    }
}
