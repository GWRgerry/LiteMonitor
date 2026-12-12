using Microsoft.Win32;
using System;

namespace LiteMonitor.src.Core
{
    /// <summary>
    /// Windows 系统深浅色探测（上游 #667 第 3 条「主题跟随系统」）。
    ///
    /// 只依赖 .NET（注册表），不引用 WinForms、不碰任何 UI 类型，
    /// 这样 Core 层（ThemeManager）和设置页都能安全调用。
    ///
    /// 判定依据：HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize
    /// 的 SystemUsesLightTheme（1 = 浅色，0 = 深色）；读不到或读失败一律按深色处理，
    /// 与 TaskbarCustomColors.IsSystemLightTheme() 的约定保持一致。
    /// </summary>
    public static class SystemThemeProbe
    {
        private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        private static readonly object _lock = new object();

        /// <summary>上一次采样到的值（仅在 _hasSample 为 true 时有效）。</summary>
        private static bool _lastLight;

        /// <summary>是否已采样过。没采过样时不报变化，避免启动第一次检查就误切一次主题。</summary>
        private static bool _hasSample;

        /// <summary>
        /// 读注册表判断 Windows 当前是否为浅色主题（SystemUsesLightTheme == 1）。
        /// 读不到或读失败按深色处理（返回 false）。
        /// </summary>
        public static bool IsLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
                if (key != null)
                {
                    object? val = key.GetValue("SystemUsesLightTheme");
                    // REG_DWORD 正常读出来是 int，个别环境（32/64 位混用）可能是 long
                    if (val is int i) return i == 1;
                    if (val is long l) return l == 1;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// 采样一次系统深浅色，返回「自上次调用以来是否变化」。
        /// 第一次调用只建立基线、恒返回 false。
        /// </summary>
        public static bool ConsumeChanged()
        {
            bool light = IsLightTheme();

            lock (_lock)
            {
                if (!_hasSample)
                {
                    _hasSample = true;
                    _lastLight = light;
                    return false;
                }

                if (_lastLight == light) return false;

                _lastLight = light;
                return true;
            }
        }
    }
}
