using Microsoft.Win32;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using static LiteMonitor.src.UI.Helpers.NativeMethods;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// 任务栏集成策略接口
    /// 定义了不同系统版本下任务栏挂载和布局的统一行为
    /// </summary>
    public interface ITaskbarStrategy
    {
        /// <summary>
        /// 是否准备就绪
        /// </summary>
        bool IsReady { get; }

        /// <summary>
        /// 挂载到任务栏
        /// </summary>
        void Attach(IntPtr taskbarHandle);

        /// <summary>
        /// 设置位置和大小
        /// </summary>
        void SetPosition(IntPtr taskbarHandle, int left, int top, int w, int h, int manualOffset, bool alignLeft);

        /// <summary>
        /// 恢复任务栏原始布局（如果做过修改）
        /// </summary>
        void Restore();

        /// <summary>
        /// 获取期望的父窗口句柄（用于检测是否脱离）
        /// </summary>
        IntPtr GetExpectedParent(IntPtr taskbarHandle);

        /// <summary>
        /// 是否拥有内部布局逻辑（如 Win10 挤占模式）
        /// </summary>
        bool HasInternalLayout { get; }

        /// <summary>
        /// 重新插入 Z 序，让面板重新可见但绝不激活、不抢焦点。
        /// 由 TaskbarZOrderGuard 在「前台窗口变化 / 模态解除 / 定时兜底」时调用。
        /// 返回 true 表示本次确实动了窗口（调用方可据此判断是否发生了重排）。
        /// </summary>
        bool EnsureOnTop();

        /// <summary>
        /// 复位挤占状态基准（睡眠唤醒 / 句柄重建后由 RunResumeRecovery 调用）。
        /// 只有 Win10 式挤占布局有状态可复位，浮层策略为空实现。
        /// 只清基准、不重建窗口、不做任何跨进程调用。
        /// </summary>
        void ResetSqueezeState();
    }

    internal static class NativeMethods
    {
        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const int WS_CHILD = 0x40000000;
        public const int WS_VISIBLE = 0x10000000;
        public const int WS_CLIPSIBLINGS = 0x04000000;
        public const int WS_EX_LAYERED = 0x80000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const uint LWA_COLORKEY = 0x00000001;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const uint SWP_NOOWNERZORDER = 0x0200;
        public static readonly IntPtr HWND_TOPMOST = (IntPtr)(-1);
        /// <summary>Z 序插入点：置顶子窗口的兄弟顺序最上层（子窗口没有 topmost 概念，只能靠它重排）。</summary>
        public static readonly IntPtr HWND_TOP = (IntPtr)(0);
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        // ---- WinEvent：任务栏面板的 Z 序守卫用（前台窗口变化时重新置顶）----
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        /// <summary>WinEvent 回调。必须由调用方持有引用，否则委托被 GC 后回调会静默失效。</summary>
        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int left, top, right, bottom; }

        [DllImport("user32.dll")] public static extern IntPtr FindWindow(string cls, string? name);
        [DllImport("user32.dll")] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? name);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int idx);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int idx, int value);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT pt);
        [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Auto)] public static extern IntPtr GetParent(IntPtr hWnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
        [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        // ---- Z 序守卫 / 模态禁用自愈用 ----
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool IsWindowEnabled(IntPtr hWnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool EnableWindow(IntPtr hWnd, bool bEnable);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        /// <summary>读取窗口所在 window band（Win8.1+；普通应用只能读，不能改）。</summary>
        [DllImport("user32.dll")] public static extern bool GetWindowBand(IntPtr hWnd, out uint pdwBand);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool UnhookWinEvent(IntPtr hWinEventHook);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        public const uint GW_CHILD = 5;
        public const uint GW_HWNDNEXT = 2;
        public const uint GW_HWNDPREV = 3;

        /// <summary>
        /// 按类名逐层查找子窗口（广度优先，默认最多 3 层）。
        ///
        /// 为什么不用 FindWindowEx：ExplorerPatcher / StartAllBack 改造过的任务栏里，
        /// Shell_TrayWnd → ReBarWindow32 → MSTaskSwWClass 这条链上的子窗口，
        /// FindWindowEx 跨进程匹配类名会失败（实测返回 0），但 GetWindow + GetClassName 能正常枚举到。
        /// 任务栏策略判定与 Win10 挤占布局都依赖这个查找，因此统一走这里。
        /// </summary>
        public static IntPtr FindChildByClass(IntPtr parent, string className, int maxDepth = 3)
        {
            if (parent == IntPtr.Zero || string.IsNullOrEmpty(className) || maxDepth <= 0) return IntPtr.Zero;

            IntPtr child = GetWindow(parent, GW_CHILD);
            while (child != IntPtr.Zero)
            {
                var sb = new System.Text.StringBuilder(256);
                GetClassName(child, sb, sb.Capacity);
                if (string.Equals(sb.ToString(), className, StringComparison.Ordinal))
                    return child;

                // 深度优先：先在这个子窗口的子树里找，再处理同层下一个兄弟。
                IntPtr deeper = FindChildByClass(child, className, maxDepth - 1);
                if (deeper != IntPtr.Zero) return deeper;

                child = GetWindow(child, GW_HWNDNEXT);
            }
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// 任务栏窗口底层助手 (Windows Helper) - Facade
    /// 职责：作为统一入口，根据系统版本委托给具体的策略 (Strategy) 处理挂载和布局
    /// </summary>
    public class TaskbarWinHelper
    {
        private readonly Form _form;
        private readonly ITaskbarStrategy _strategy;

        // ★★★ 性能优化缓存 ★★★
        private Rectangle _lastWindowRect = Rectangle.Empty;
        private Rectangle _cachedResult = Rectangle.Empty;
        private bool _isCacheValid = false;

        // [Optimization] 静态缓存任务栏布局类型（EP 设置优先，窗口结构兜底）
        private static readonly TaskbarLayoutKind _layoutKind = DetectLayoutKind();

        // 是否使用 Win10 式「挤占任务列表」布局。供 BizHelper 判断是否需要自己算右侧偏移。
        public static bool UseLegacySqueezeLayout => _layoutKind == TaskbarLayoutKind.LegacySqueeze;

        // 是否为原生 Win11（XAML 合成）任务栏：这种任务栏不能挂子窗口，只能做置顶浮层。
        public static bool IsNativeWin11 => _layoutKind == TaskbarLayoutKind.NativeWin11;

        public bool UsesInternalLayout => _strategy.HasInternalLayout;
        
        public TaskbarWinHelper(Form form)
        {
            _form = form;
            // 策略工厂模式：按真实任务栏类型选择。
            // LegacySqueeze（Win10 式 / EP 改造过的 Win11）→ 挂到 ReBar 下挤占任务列表；
            // NativeWin11（原生 XAML 任务栏）→ 不能挂子窗口（会被合成层遮住），走置顶浮层。
            if (_layoutKind == TaskbarLayoutKind.LegacySqueeze)
            {
                _strategy = new TaskbarStrategyWin10(form);
            }
            else
            {
                _strategy = new TaskbarStrategyNativeWin11(form);
            }
        }

        /// <summary>
        /// 探测当前任务栏属于哪种布局。
        ///
        /// 判定顺序（重要，改动过两次）：
        /// 1. 先看 ExplorerPatcher 是否装了、OldTaskbar 是多少——EP 改造过的 Win11 里窗口树
        ///    与原生 Win11 完全一样（都有 ReBarWindow32 + MSTaskSwWClass，实测），
        ///    靠窗口结构根本分不开，必须读 EP 的配置。
        ///    OldTaskbar=1 是 Win10 式（挤占可用），0/2 都是 Win11 合成层（不能挂子窗口）。
        /// 2. EP 没装才退回窗口结构：有 ReBar + 任务列表 → 老式结构（Win10）。
        /// 3. 结构也没有才按 build 号兜底。
        /// </summary>
        private static TaskbarLayoutKind DetectLayoutKind()
        {
            int build = Environment.OSVersion.Version.Build;
            bool hasReBarWithTaskList = false;
            try
            {
                IntPtr hTray = FindWindow("Shell_TrayWnd", null);
                if (hTray != IntPtr.Zero)
                {
                    // 用 GetWindow 逐层查找而不是 FindWindowEx：ExplorerPatcher 改造过的任务栏里
                    // FindWindowEx 匹配这些类名会返回 0（实测），导致误判成 Win11 结构。
                    IntPtr hReBar = FindChildByClass(hTray, "ReBarWindow32");
                    if (hReBar == IntPtr.Zero)
                        hReBar = FindChildByClass(hTray, "WorkerW");

                    if (hReBar != IntPtr.Zero)
                    {
                        IntPtr hList = FindChildByClass(hReBar, "MSTaskSwWClass");
                        if (hList == IntPtr.Zero)
                            hList = FindChildByClass(hReBar, "MSTaskListWClass");

                        hasReBarWithTaskList = hList != IntPtr.Zero;
                    }
                }
            }
            catch
            {
                // 探测异常时按「没有老式结构」继续，绝不因为探测失败而崩溃
            }

            // ExplorerPatcher 配置优先：它对任务栏结构的改造无法从窗口树上看出来
            bool epInstalled;
            int? epOldTaskbar;
            try
            {
                var ep = TaskbarShellDetector.ReadExplorerPatcherSetting();
                epInstalled = ep.installed;
                epOldTaskbar = ep.oldTaskbar;
            }
            catch
            {
                epInstalled = false;
                epOldTaskbar = null;
            }

            return TaskbarShellDetector.ResolveLayoutKind(hasReBarWithTaskList, build, epInstalled, epOldTaskbar);
        }

        // =================================================================
        // 样式与图层
        // =================================================================
        public void ApplyLayeredStyle(Color transparentKey, bool clickThrough)
        {
            _form.BackColor = transparentKey;
            
            if (_form.IsHandleCreated)
            {
                uint colorKey = (uint)(transparentKey.R | (transparentKey.G << 8) | (transparentKey.B << 16));
                SetLayeredWindowAttributes(_form.Handle, colorKey, 0, LWA_COLORKEY);
            }

            int exStyle = GetWindowLong(_form.Handle, GWL_EXSTYLE);
            if (clickThrough) exStyle |= WS_EX_TRANSPARENT; 
            else exStyle &= ~WS_EX_TRANSPARENT; 
            SetWindowLong(_form.Handle, GWL_EXSTYLE, exStyle);
            
            _form.Invalidate();
        }

        public bool IsSystemLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key != null)
                {
                    object? val = key.GetValue("SystemUsesLightTheme");
                    if (val is int i) return i == 1;
                }
            }
            catch { }
            return false;
        }

        // =================================================================
        // 挂载逻辑 (委托给策略)
        // =================================================================
        public void AttachToTaskbar(IntPtr taskbarHandle)
        {
            _strategy.Attach(taskbarHandle);
        }

        /// <summary>
        /// 把面板重新插回可见的 Z 序位置（不移动、不缩放、不激活、不抢焦点）。
        /// 由 TaskbarZOrderGuard 在前台窗口变化或检测到遮挡时调用，
        /// 具体怎么做由策略决定：顶层浮层重插 HWND_TOPMOST，挤占式重排 ReBar 内兄弟顺序。
        /// </summary>
        public bool EnsureOnTop()
        {
            try
            {
                return _strategy.EnsureOnTop();
            }
            catch
            {
                // Z 序调整失败绝不能影响主循环（窗口可能正在销毁）
                return false;
            }
        }

        public void SetPosition(IntPtr taskbarHandle, int left, int top, int w, int h, int manualOffset = 0, bool alignLeft = true)
        {
            // 检查父窗口是否正确，防止脱离
            IntPtr currentParent = GetParent(_form.Handle);
            IntPtr expectedParent = _strategy.GetExpectedParent(taskbarHandle);

            if (currentParent != expectedParent)
            {
                AttachToTaskbar(taskbarHandle);
            }

            _strategy.SetPosition(taskbarHandle, left, top, w, h, manualOffset, alignLeft);
        }

        public void RestoreTaskbar()
        {
            _strategy.Restore();
        }

        /// <summary>复位挤占状态基准（唤醒恢复流程第 3 步调用）。</summary>
        public void ResetSqueezeState()
        {
            _strategy.ResetSqueezeState();
        }

        // =================================================================
        // 句柄与信息获取 (通用逻辑)
        // =================================================================
        public (IntPtr hTaskbar, IntPtr hTray) FindHandles(string targetDevice)
        {
            Screen target = Screen.PrimaryScreen;
            if (!string.IsNullOrEmpty(targetDevice))
            {
                target = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == targetDevice) ?? Screen.PrimaryScreen;
            }

            if (target.Primary)
            {
                IntPtr hTaskbar = FindWindow("Shell_TrayWnd", null);
                IntPtr hTray = FindWindowEx(hTaskbar, IntPtr.Zero, "TrayNotifyWnd", null);
                return (hTaskbar, hTray);
            }
            else
            {
                IntPtr hTaskbar = FindSecondaryTaskbar(target);
                return (hTaskbar, IntPtr.Zero);
            }
        }

        private IntPtr FindSecondaryTaskbar(Screen screen)
        {
            IntPtr hWnd = IntPtr.Zero;
            while ((hWnd = FindWindowEx(IntPtr.Zero, hWnd, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                GetWindowRect(hWnd, out RECT rect);
                Rectangle r = Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);
                if (screen.Bounds.Contains(r.Location) || screen.Bounds.IntersectsWith(r))
                    return hWnd;
            }
            return FindWindow("Shell_TrayWnd", null);
        }

        public Rectangle GetTaskbarRect(IntPtr hTaskbar, string targetDevice)
        {
            if (hTaskbar == IntPtr.Zero) return Rectangle.Empty;

            // 1. 获取物理矩形
            if (!GetWindowRect(hTaskbar, out RECT r)) return Rectangle.Empty;
            var rectPhys = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);

            // 缓存检查
            if (_isCacheValid && rectPhys == _lastWindowRect) return _cachedResult;

            Rectangle finalRect = rectPhys;

            // =========================================================================
            // [SIMPLIFIED FIX] 极简稳定方案：基于 WorkingArea 和 强制高度修正 (DPI适配版)
            // =========================================================================
            try
            {
                Screen screen = null;
                if (!string.IsNullOrEmpty(targetDevice)) 
                    screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == targetDevice);
                if (screen == null) 
                    screen = Screen.FromHandle(hTaskbar);

                if (screen != null)
                {
                    Rectangle workArea = screen.WorkingArea;
                    Rectangle screenBounds = screen.Bounds;
                    int reservedBottom = screenBounds.Bottom - workArea.Bottom;

                    // 场景 A: 锚定模式
                    if (reservedBottom > 2) 
                    {
                        finalRect = new Rectangle(rectPhys.Left, workArea.Bottom, rectPhys.Width, reservedBottom);
                    }
                    // 场景 B: 悬浮模式
                    else
                    {
                        if (_layoutKind == TaskbarLayoutKind.NativeWin11)
                        {
                            // [Fix] 增加对垂直任务栏的判断，防止误判
                            // StartAllBack 等软件可能启用垂直任务栏，此时不应应用底部水平任务栏的高度修正
                            bool isVertical = rectPhys.Height > rectPhys.Width;

                            if (!isVertical)
                            {
                                int dpi = GetTaskbarDpi();
                                int standardHeight = (int)Math.Round(48.0 * dpi / 96.0);

                                if (rectPhys.Height > (standardHeight * 0.8))
                                {
                                    finalRect = new Rectangle(
                                        rectPhys.Left, 
                                        rectPhys.Bottom - standardHeight, 
                                        rectPhys.Width, 
                                        standardHeight);
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            _lastWindowRect = rectPhys;
            _cachedResult = finalRect;
            _isCacheValid = true;

            return _cachedResult;
        }

        public bool GetWindowRectWrapper(IntPtr hWnd, out Rectangle rect)
        {
            if (GetWindowRect(hWnd, out RECT r))
            {
                rect = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
                return true;
            }
            rect = Rectangle.Empty;
            return false;
        }

        public static bool IsCenterAligned()
        {
            // Win10 式任务栏（含 ExplorerPatcher/StartAllBack 改造过的 Win11）本质是左对齐，
            // 没有「居中」这个概念，读 TaskbarAl 会拿到误导性的值。
            if (_layoutKind == TaskbarLayoutKind.LegacySqueeze) return false;
            if (Environment.OSVersion.Version.Major < 10 || Environment.OSVersion.Version.Build < 22000) 
                return false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                return ((int)(key?.GetValue("TaskbarAl", 1) ?? 1)) == 1;
            }
            catch { return false; }
        }

        public static int GetTaskbarDpi()
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            if (taskbar != IntPtr.Zero)
            {
                try { return (int)GetDpiForWindow(taskbar); } catch { }
            }
            return 96;
        }

        public static int GetWidgetsWidth()
        {
            int dpi = GetTaskbarDpi();
            // 小组件只存在于 Win11 合成式任务栏；老式挤占布局（Win10 / EP 旧任务栏）没有
            if (_layoutKind == TaskbarLayoutKind.NativeWin11)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string pkg = Path.Combine(local, "Packages");
                bool hasWidgetPkg = false;
                try { hasWidgetPkg = Directory.GetDirectories(pkg, "MicrosoftWindows.Client.WebExperience*").Any(); } catch {}
                
                if (!hasWidgetPkg) return 0;

                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                if (key == null) return 0;

                object? val = key.GetValue("TaskbarDa");
                if (val is int i && i != 0) return 150 * dpi / 96;
            }
            return 0;
        }

        public static void ActivateWindow(IntPtr handle) => SetForegroundWindow(handle);

        public static bool IsWindow(IntPtr hWnd) => NativeMethods.IsWindow(hWnd);

        public static void ApplyChildWindowStyle(IntPtr hWnd)
        {
            int style = GetWindowLong(hWnd, GWL_STYLE);
            style &= (int)~0x80000000; 
            style |= WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS;
            SetWindowLong(hWnd, GWL_STYLE, style);
        }
    }
}
