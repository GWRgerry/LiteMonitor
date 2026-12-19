using System;
using System.Drawing;
using System.Windows.Forms;
using static LiteMonitor.src.UI.Helpers.NativeMethods;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// 原生 Win11（XAML 任务栏）策略。
    ///
    /// 为什么不能沿用原来的“挂到 Shell_TrayWnd 子窗口”做法：
    /// 原生 Win11 的任务栏内容由 XAML 合成层绘制（Windows.UI.Composition.DesktopWindowContentBridge
    /// 覆盖整条任务栏，z 序在兄弟窗口之上）。任何被 SetParent 成 Shell_TrayWnd 子窗口的普通窗口
    /// 都会被这层合成内容完全遮住 —— 窗口 Visible=true、有正确矩形，屏幕上却什么都看不到，
    /// 这正是“任务栏小窗在原生 Win11 下完全不显示，主面板却正常”的原因。
    ///
    /// 因此这里不再挂载：窗口保持顶层窗口（不 SetParent），以置顶浮层贴在任务栏上，
    /// 位置由 TaskbarBizHelper 按屏幕绝对坐标算好传进来。任务栏本身在 z 序顶端，
    /// 浮层用 HWND_TOPMOST 才不会被别的窗口盖住。
    /// </summary>
    public class TaskbarStrategyNativeWin11 : ITaskbarStrategy
    {
        private readonly Form _form;

        public TaskbarStrategyNativeWin11(Form form)
        {
            _form = form;
        }

        public bool IsReady => true;

        /// <summary>浮层模式：位置由业务层按屏幕坐标算，策略内部不做挤占。</summary>
        public bool HasInternalLayout => false;

        public void Attach(IntPtr taskbarHandle)
        {
            if (_form.IsDisposed) return;
            IntPtr hwnd = _form.Handle;
            // 关键：必须确保窗口不是任务栏的子窗口。
            // 从 Win10 式（EP 切过一次）热切到原生 Win11 时，窗口可能还挂在旧 ReBar 上，
            // 这里主动 SetParent(IntPtr.Zero) 脱离，恢复成顶层窗口才会显示在合成层之上。
            if (GetParent(hwnd) != IntPtr.Zero)
            {
                SetParent(hwnd, IntPtr.Zero);
            }

            // 顶层窗口需要这些样式：去掉 WS_CHILD，保留 WS_VISIBLE 与层叠/工具窗扩展样式。
            ApplyTopLevelWindowStyle(hwnd);
        }

        public void SetPosition(IntPtr taskbarHandle, int left, int top, int w, int h, int manualOffset, bool alignLeft)
        {
            if (_form.IsDisposed || !_form.IsHandleCreated) return;
            // left/top 已是屏幕绝对坐标（TaskbarBizHelper 算好并含 manualOffset），这里直接摆。
            // 位置 / 尺寸照常更新，但只有面板还不是置顶窗口时才用 HWND_TOPMOST 把它抬进置顶层；
            // 已经在置顶层时改用 SWP_NOZORDER。实测 SetWindowPos(已置顶窗口, HWND_TOPMOST, ...)
            // 会把它重新插到同层置顶窗口的最上面——每 Tick 都调一次就会把面板压到 Windows 任务栏
            // 自己的右键菜单（以及其它同层置顶菜单 / 浮窗）之上；自己的右键菜单同样被盖住后
            // 要到下一次重排才回到菜单下方，表现为「右键后面板消失一下」。
            // Z 序恢复改由 TaskbarZOrderGuard 在真被 shell 任务栏 / 开始菜单压住时才做。
            bool topmost = (GetWindowLong(_form.Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
            if (topmost)
            {
                SetWindowPos(_form.Handle, IntPtr.Zero, left, top, w, h,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            else
            {
                // 系统任务栏本身是置顶窗口，非置顶的浮层会被它压在下面，结果又是「看不到」。
                // 传 HWND_TOP（IntPtr.Zero）只会排到非置顶层的最上面，不够。
                SetWindowPos(_form.Handle, HWND_TOPMOST, left, top, w, h,
                    SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
        }

        /// <summary>
        /// 浮层模式的 Z 序守卫：把自己重新插到置顶层最上面。
        ///
        /// 为什么需要它：任务栏本身、开始菜单、以及任何后进入置顶层的窗口都会排在面板之上，
        /// 而面板没有任何机制在事后把自己抬回来——焦点切到任务栏时「消失一下」、
        /// 开始菜单展开时「完全不显示」都是这个机制（实测：对已置顶的窗口再次
        /// SetWindowPos(HWND_TOPMOST) 会把它重新插到置顶层最上面，不是空操作）。
        ///
        /// 只用 SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_NOOWNERZORDER：
        /// 不移动、不改变尺寸、不激活、不改 owner 的 Z 序，因此不会抢焦点也不会闪烁。
        /// </summary>
        public bool EnsureOnTop()
        {
            if (_form.IsDisposed || !_form.IsHandleCreated) return false;
            if (!IsWindow(_form.Handle)) return false;

            SetWindowPos(_form.Handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            return true;
        }

        public void Restore()
        {
            // 没有修改系统窗口，无需恢复。
        }

        /// <summary>浮层模式没有挤占状态，空实现。</summary>
        public void ResetSqueezeState()
        {
            // 浮层模式不碰任务列表，无状态可复位。
        }

        public IntPtr GetExpectedParent(IntPtr taskbarHandle)
        {
            // 期望“没有父窗口”。TaskbarWinHelper.SetPosition 用这个值和 GetParent 比对，
            // 不一致才重新 Attach；这里返回 Zero 表示浮层应该始终是顶层窗口。
            return IntPtr.Zero;
        }

        /// <summary>
        /// 把窗口改回顶层窗口样式：清掉 WS_CHILD，补上 WS_VISIBLE。
        /// WS_CHILD 残留会让 SetParent(Zero) 后的窗口在某些情况下仍不被显示。
        /// </summary>
        private static void ApplyTopLevelWindowStyle(IntPtr hWnd)
        {
            int style = GetWindowLong(hWnd, GWL_STYLE);
            style &= ~WS_CHILD;
            style |= WS_VISIBLE | WS_CLIPSIBLINGS;
            SetWindowLong(hWnd, GWL_STYLE, style);
        }
    }
}
