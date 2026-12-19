using System;
using System.Diagnostics;
using System.Text;
using System.Windows.Forms;
using static LiteMonitor.src.UI.Helpers.NativeMethods;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// 任务栏面板的「窗口层」守卫，处理两个与 Z 序 / 窗口可用状态有关的用户反馈：
    ///
    /// 一、面板被上层窗口压住后不再自己露出来（「焦点放到任务栏上时消失一下，
    ///     弹出开始菜单时完全不显示」）。
    ///     任务栏本身、开始菜单以及任何后进入置顶层的窗口都会排在面板上面。面板原来只在
    ///     TaskbarForm.Tick 里经 UpdatePlacement → SetPosition 顺带置顶一次（默认 1 秒一次），
    ///     所以表现为「消失一下」；开始菜单长时间展开时更是一直被压住。
    ///     实测：对已经置顶的窗口再次 SetWindowPos(HWND_TOPMOST) 会把它重新插到置顶层最上面，
    ///     且不会激活它、不影响其它窗口，因此这里在前台窗口变化时立刻补一次置顶，
    ///     并在 Tick 里做低频兜底；兜底前先判断「是不是真被压住」，没人压着就不动 Z 序。
    ///
    /// 二、设置页 ShowDialog 期间面板被模态循环禁用（「打开设置页后左右键没动作，只响提示音」）。
    ///     实测：模态循环会把同一线程上所有顶层窗口 EnableWindow(FALSE)（面板没有 owner 也一样），
    ///     被禁用的窗口收到点击只会发系统提示音，消息根本进不了 WndProc。这里在面板被禁用时
    ///     立刻把它重新启用：只启用自己、不激活任何窗口，设置页仍然是唯一的模态窗口。
    ///
    /// 两种处理都遵守「不抢焦点」：所有 SetWindowPos 都带 SWP_NOACTIVATE，
    /// 恢复启用只调 EnableWindow，从不调用 SetForegroundWindow / Activate。
    /// </summary>
    public sealed class TaskbarZOrderGuard : IDisposable
    {
        private readonly Form _form;
        private readonly TaskbarWinHelper _winHelper;
        private readonly Action? _onForegroundSettled;

        // 本进程 PID：用来忽略「压住面板的其实是自家窗口」的情况。
        // 面板的右键菜单（ToolStripDropDown）、悬浮提示窗、主面板都是本进程的顶层窗口，
        // 它们在 Z 序上排在面板上方是正常的，绝不能被判成"被压住"而把面板反过来盖上去。
        private readonly uint _ownPid;

        // WinEvent 回调必须由托管对象持有引用：委托一旦被 GC 回收，钩子会静默失效
        //（不抛异常，也再收不到事件），调试时极难发现。
        private readonly WinEventDelegate _foregroundCallback;
        private IntPtr _hForegroundHook = IntPtr.Zero;
        private bool _hookInstallTried;

        // 两次重排之间至少间隔这么久：前台窗口连续切换时只处理最后一次，
        // 避免 SetWindowPos 把上层窗口的重绘一起带起来。
        private const int MinReassertIntervalMs = 250;
        private int _lastReassertTick;

        // 前台事件可能连着来，用它保证同一时刻最多只有一个待处理的重排。
        private bool _reassertPending;

        // 最多向上查这么多个窗口：面板正上方常堆着 explorer 的隐藏置顶助手窗
        //（tooltips_class32 / ForegroundStaging / IME）与自家隐藏 tooltip，真正会盖住面板的
        // 任务栏往往排在它们后面。
        private const int MaxZOrderScan = 32;

        // 前台窗口变化后补查一次 Z 序的延迟：Explorer 通常先切前台、稍后（几十毫秒）才把
        // 任务栏 / 开始菜单抬到置顶层，立刻查那一次容易扑空，于是表现为「切到任务栏后
        // 消失一下，下一 Tick 才回来」。
        private const int ForegroundRecheckDelayMs = 300;
        private readonly System.Windows.Forms.Timer _recheckTimer;

        private bool _disposed;

        public TaskbarZOrderGuard(Form form, TaskbarWinHelper winHelper, Action? onForegroundSettled = null)
        {
            _form = form;
            _winHelper = winHelper;
            _onForegroundSettled = onForegroundSettled;
            _foregroundCallback = OnForegroundChanged;

            _recheckTimer = new System.Windows.Forms.Timer { Interval = ForegroundRecheckDelayMs };
            _recheckTimer.Tick += OnRecheckTimerTick;

            try { _ownPid = (uint)Process.GetCurrentProcess().Id; }
            catch { _ownPid = 0; }
        }

        /// <summary>
        /// 安装「前台窗口变化」监听。必须等窗口句柄创建之后再装，因此由 TaskbarForm.Tick
        /// 每轮开头调用一次；内部只装一次，重复调用是安全的。
        /// </summary>
        public void EnsureHookInstalled()
        {
            if (_disposed || _hookInstallTried) return;
            if (!_form.IsHandleCreated || _form.IsDisposed) return;

            _hookInstallTried = true;
            try
            {
                _hForegroundHook = SetWinEventHook(
                    EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero, _foregroundCallback, 0, 0, WINEVENT_OUTOFCONTEXT);
            }
            catch
            {
                // 钩子装不上（极少见）就只靠 Tick 里的低频兜底，不影响其它功能。
                _hForegroundHook = IntPtr.Zero;
            }
        }

        /// <summary>
        /// 前台窗口变化（切换程序、点任务栏、开始菜单展开/收起都会触发）。
        /// 回调发生在消息派发途中，这里只投递一个异步动作，把真正的 SetWindowPos
        /// 挪到本轮消息处理完之后再做，避免在别人的窗口过程里重排 Z 序。
        /// </summary>
        private void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (_disposed || _reassertPending) return;
            _reassertPending = true;

            try
            {
                if (_form.IsHandleCreated && !_form.IsDisposed)
                {
                    _form.BeginInvoke(new Action(() =>
                    {
                        _reassertPending = false;
                        EnsureVisible();
                        NotifyForegroundSettled();
                    }));
                    // 立刻那一次之外再排一次延迟补查（见 ForegroundRecheckDelayMs 注释）；
                    // 已经在计时中就不重置，避免前台事件连发时把补查一直往后推。
                    if (!_recheckTimer.Enabled) _recheckTimer.Start();
                    return;
                }
            }
            catch
            {
                // 句柄正在销毁时 BeginInvoke 会抛 InvalidOperationException，忽略即可
            }

            _reassertPending = false;
        }

        /// <summary>
        /// 重新把面板置顶，让它重新可见。不移动、不缩放、不激活、不改 owner 的 Z 序，
        /// 因此不会抢焦点也不会闪。返回 true 表示本次确实调用了重排。
        /// </summary>
        /// <param name="force">true 表示跳过「是否被压住」的判断，无条件重排一次。</param>
        public bool EnsureVisible(bool force = false)
        {
            if (_disposed) return false;

            // [唤醒冷静期] 冷静期（硬/软/慢速）里不做任何跨进程 Z 序调用：SetWindowPos 到
            // explorer 的窗口上会让它等我们的窗口过程返回（AppHangXProcB1）。
            // force 例外——那正是唤醒恢复流程本身（RunResumeRecovery 第 9 步）要的那一次。
            if (!force && PowerResumeMonitor.IsInCooldown) return false;

            if (!_form.IsHandleCreated || _form.IsDisposed) return false;

            IntPtr hwnd = _form.Handle;
            if (!IsWindow(hwnd)) return false;
            if (!IsWindowVisible(hwnd)) return false; // 面板自己就不显示（用户隐藏），别抢着置顶

            int now = Environment.TickCount;

            // 慢速期把兜底重排从 250ms 降到 1000ms：explorer 刚缓过来，别再拿 SetWindowPos 去敲它。
            // now 仍用 int（Environment.TickCount）+ unchecked 差值，保持原有回绕安全的写法。
            int minInterval = PowerResumeMonitor.IsSlowMode ? 1000 : MinReassertIntervalMs;
            if (!force && unchecked(now - _lastReassertTick) < minInterval) return false;

            // 没人压着就不动 Z 序：无谓的重排会让上层窗口跟着重绘一次。
            if (!force && !IsLikelyCovered(hwnd)) return false;

            _lastReassertTick = now;
            return _winHelper.EnsureOnTop();
        }

        /// <summary>
        /// 面板被别的窗口（典型是设置页 ShowDialog 的模态循环）禁用后，把自己重新启用。
        /// 返回 true 表示确实做过一次恢复。
        /// </summary>
        public bool EnsureEnabled()
        {
            if (_disposed) return false;
            if (!_form.IsHandleCreated || _form.IsDisposed) return false;

            IntPtr hwnd = _form.Handle;
            if (!IsWindow(hwnd)) return false;
            if (IsWindowEnabled(hwnd)) return false; // 一直是可用的，什么都不做

            // 必须用 Win32 的 IsWindowEnabled 判断：Control.Enabled 读的是 WinForms 自己的状态，
            // 模态禁用期间它仍然返回 true（实测），靠它发现不了窗口已被系统禁用。
            EnableWindow(hwnd, true);
            return true;
        }

        private void OnRecheckTimerTick(object? sender, EventArgs e)
        {
            _recheckTimer.Stop();
            if (_disposed) return;
            try { EnsureVisible(); NotifyForegroundSettled(); } catch { }
        }

        /// <summary>前台变化后让业务层重新落位（开始菜单开合会改变任务栏 band）。</summary>
        private void NotifyForegroundSettled()
        {
            try { _onForegroundSettled?.Invoke(); } catch { }
        }

        /// <summary>
        /// 判断面板是否真被「会盖住它的 shell 窗口」压住。
        ///
        /// 挤占式（WS_CHILD）保持原来的单兄弟判断：面板只是 ReBar 的子窗口，
        /// 紧邻的那个兄弟（任务列表等）可见且相交就算被压住。
        ///
        /// 顶层浮层则必须沿 GW_HWNDPREV 走整条链：实测面板正上方紧邻的窗口几乎从来不是
        /// 真正盖住它的任务栏——explorer 在置顶层堆了十几个隐藏的助手窗
        ///（tooltips_class32 / ForegroundStaging / IME），自家的隐藏 tooltip 也夹在中间。
        /// 旧实现只查紧邻一个，遇到不可见或自家窗口就返回 false，守卫因此形同虚设，
        /// 只能等下一 Tick 的 SetPosition 把面板抬回来。
        /// 这里跳过不可见 / 最小化 / 本 PID 窗口；面板是置顶窗时一遇到非置顶窗口就停
        ///（置顶层整体在不置顶层之上）；只有「可见、置顶、与面板相交、且属于 shell
        /// 任务栏 / 开始菜单宿主」的窗口才算遮挡——右键菜单（#32768）与别的置顶浮层
        /// 一律视为「合法在上面」，不把面板抬到它们之上。
        /// </summary>
        private bool IsLikelyCovered(IntPtr hwnd)
        {
            if (!GetWindowRect(hwnd, out RECT self)) return false;

            bool selfChild = (GetWindowLong(hwnd, GWL_STYLE) & WS_CHILD) != 0;
            bool selfTopmost = (GetWindowLong(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

            IntPtr above = GetWindow(hwnd, GW_HWNDPREV);
            if (above == IntPtr.Zero) return false;    // 已经排在最上层

            if (selfChild)
            {
                if (!IsWindowVisible(above)) return false; // 不可见的窗口不挡视线
                if (IsIconic(above)) return false;         // 最小化的窗口不占 Z 序
                if (IsOwnWindow(above)) return false;      // 自家窗口压在面板上面是正常状态
                if (!GetWindowRect(above, out RECT sibling)) return false;
                return Intersects(self, sibling);
            }

            for (int i = 0; i < MaxZOrderScan && above != IntPtr.Zero; i++)
            {
                IntPtr next = GetWindow(above, GW_HWNDPREV);

                if (IsWindowVisible(above) && !IsIconic(above) && !IsOwnWindow(above))
                {
                    bool aboveTopmost = (GetWindowLong(above, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
                    // 面板是置顶窗、上面的这个不是：Windows 保证置顶层整体排在不置顶层之上，
                    // 再往上只会是不置顶窗口，面板其实没被遮住。
                    if (selfTopmost && !aboveTopmost) return false;

                    if (aboveTopmost && IsShellCoverSource(above)
                        && GetWindowRect(above, out RECT cover) && Intersects(self, cover))
                        return true;
                }

                above = next;
            }
            return false;
        }

        private bool IsOwnWindow(IntPtr h)
        {
            if (_ownPid == 0) return false;
            try
            {
                GetWindowThreadProcessId(h, out uint pid);
                return pid == _ownPid;
            }
            catch { return false; }
        }

        /// <summary>
        /// 只有 shell 自己的任务栏 / 开始菜单宿主窗口才值得把面板抬上去；
        /// 右键菜单（#32768）、工具提示、第三方置顶浮窗都不在其中。
        /// </summary>
        private static bool IsShellCoverSource(IntPtr h)
        {
            var sb = new StringBuilder(64);
            if (GetClassName(h, sb, sb.Capacity) <= 0) return false;
            string cls = sb.ToString();
            return cls == "Shell_TrayWnd"
                || cls == "Shell_SecondaryTrayWnd"
                || cls == "Windows.UI.Core.CoreWindow"      // 开始菜单 / 搜索 / ShellExperienceHost
                || cls == "XamlExplorerHostIslandWindow"    // Win11 XAML 浮出宿主
                || cls == "MultitaskingViewFrame";          // 任务视图
        }

        private static bool Intersects(RECT a, RECT b)
        {
            return a.left < b.right && b.left < a.right
                && a.top < b.bottom && b.top < a.bottom;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try { _recheckTimer.Stop(); _recheckTimer.Dispose(); } catch { }

            if (_hForegroundHook != IntPtr.Zero)
            {
                try { UnhookWinEvent(_hForegroundHook); } catch { }
                _hForegroundHook = IntPtr.Zero;
            }
        }
    }
}
