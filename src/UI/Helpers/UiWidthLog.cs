using System;
using System.IO;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// UI 宽度诊断日志：仅在任务栏面板宽度出现异常突变（被拦截）时记录一行，用于事后定位抖动。
    /// 自我保护：单秒最多写 5 行、文件超过 200 行自动清空重写、任何异常都不外抛，绝不影响 UI。
    /// </summary>
    public static class UiWidthLog
    {
        private const string FileName = "LiteMonitor_Ui.log";
        private const int MaxLines = 200;
        private const int MaxLinesPerSecond = 5;

        private static readonly object _sync = new();
        private static readonly string _filePath = Path.Combine(AppContext.BaseDirectory, FileName);

        // 限流用的当前秒与秒内计数
        private static string _lastSecond = "";
        private static int _secondCount;

        // 已缓存的行数，-1 表示尚未统计（首次写入时再读文件）
        private static int _lineCount = -1;

        /// <summary>
        /// 追加一行诊断日志，格式为 "HH:mm:ss.fff message"。
        /// </summary>
        public static void Note(string message)
        {
            try
            {
                lock (_sync)
                {
                    DateTime now = DateTime.Now;

                    // 同一秒内最多写 5 行，超出直接丢弃
                    string second = now.ToString("HH:mm:ss");
                    if (second != _lastSecond)
                    {
                        _lastSecond = second;
                        _secondCount = 0;
                    }
                    if (_secondCount >= MaxLinesPerSecond) return;
                    _secondCount++;

                    // 单行化，避免外部传入换行破坏行数统计
                    string text = (message ?? "").Replace('\r', ' ').Replace('\n', ' ');
                    string line = now.ToString("HH:mm:ss.fff") + " " + text;

                    // 首次写入时统计一次现有行数
                    if (_lineCount < 0)
                    {
                        if (File.Exists(_filePath))
                        {
                            int n = 0;
                            using (var reader = new StreamReader(_filePath))
                            {
                                while (reader.ReadLine() != null) n++;
                            }
                            _lineCount = n;
                        }
                        else
                        {
                            _lineCount = 0;
                        }
                    }

                    if (_lineCount >= MaxLines)
                    {
                        // 超过 200 行就清空重写，只保留本次这一行
                        File.WriteAllText(_filePath, line + Environment.NewLine);
                        _lineCount = 1;
                    }
                    else
                    {
                        File.AppendAllText(_filePath, line + Environment.NewLine);
                        _lineCount++;
                    }
                }
            }
            catch
            {
                // 日志失败绝不能影响 UI，静默吞掉
            }
        }
    }
}
