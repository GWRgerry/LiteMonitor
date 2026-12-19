using System;
using System.Drawing;
using System.Windows.Forms;
using static LiteMonitor.src.UI.Helpers.NativeMethods;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// Win10 任务栏策略
    /// 机制：通过调整 MSTaskSwWClass (任务列表) 的位置来腾出空间 (挤占式)
    /// 特点：挂载到 ReBarWindow32，需要精确控制兄弟窗口位置
    /// </summary>
    public class TaskbarStrategyWin10 : ITaskbarStrategy
    {
        private readonly Form _form;
        
        // 关键句柄
        private IntPtr _hReBar = IntPtr.Zero;
        private IntPtr _hMin = IntPtr.Zero; // MSTaskSwWClass
        private IntPtr _initializedTaskbar = IntPtr.Zero;
        
        // 状态记录 (用于布局计算和恢复)
        private int _lastSqueezedWidth = -1;
        private int _lastUsedWidth = 0;
        private int _lastSqueezedHeight = -1;
        private int _lastUsedHeight = 0;
        private bool _lastAlignLeft = true;
        private bool _lastVertical = false;

        // 优化配置
        private const int GAP_TOLERANCE = 1; // 容忍 1px 的误差，防止反复重绘造成的闪烁
        public bool IsReady =>
            _hReBar != IntPtr.Zero && _hMin != IntPtr.Zero &&
            IsWindow(_hReBar) && IsWindow(_hMin);

        public bool HasInternalLayout => true;

        public TaskbarStrategyWin10(Form form)
        {
            _form = form;
        }

        public void Attach(IntPtr taskbarHandle)
        {
            if (taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle)) return;
            EnsureHandles(taskbarHandle);

            IntPtr targetParent = taskbarHandle;
            // Win10下，为了与系统图标平级且正确遮挡，我们将父窗口设为 ReBarWindow32
            if (IsReady)
            {
                targetParent = _hReBar;
            }

            SetParent(_form.Handle, targetParent);
            TaskbarWinHelper.ApplyChildWindowStyle(_form.Handle);
        }

        public IntPtr GetExpectedParent(IntPtr taskbarHandle)
        {
            if (taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle)) return IntPtr.Zero;
            EnsureHandles(taskbarHandle);
            if (IsReady) return _hReBar;
            return taskbarHandle; // 如果初始化失败，回退到 Taskbar
        }

        public void SetPosition(IntPtr taskbarHandle, int left, int top, int w, int h, int manualOffset, bool alignLeft)
        {
            if (taskbarHandle == IntPtr.Zero || !IsWindow(taskbarHandle)) return;
            // 句柄可能被 Explorer 销毁重建：任务栏或内部的 ReBar/任务列表失效时先重新查找。
            EnsureHandles(taskbarHandle);

            if (TryAdjustLayout(w, h, manualOffset, alignLeft, out int win10X, out int win10Y))
            {
                SetWindowPos(_form.Handle, IntPtr.Zero, win10X, win10Y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
            }
            else
            {
                // 如果调整失败（例如找不到句柄），回退到简单定位
                // 注意：这里也应该应用 manualOffset，但通常 TaskbarBizHelper 对于非 internal layout 已经计算了
                SetWindowPos(_form.Handle, IntPtr.Zero, left, top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
            }
        }

        /// <summary>
        /// 挤占模式的 Z 序守卫：把面板插到 ReBarWindow32 内兄弟窗口的最上面。
        ///
        /// 这里不能传 HWND_TOPMOST：面板是 WS_CHILD 子窗口，置顶层概念对它无效，
        /// 它的显示顺序完全由父窗口 ReBar 的兄弟顺序决定（任务列表 / 工具栏重排后
        /// 面板会被兄弟盖住，就是「消失一下」的成因）。所以用 HWND_TOP 重排兄弟顺序。
        /// 带 SWP_NOMOVE|SWP_NOSIZE 保持挤占算出来的位置不变。
        /// </summary>
        public bool EnsureOnTop()
        {
            if (_form.IsDisposed || !_form.IsHandleCreated) return false;
            if (!IsWindow(_form.Handle)) return false;
            if (!IsReady) return false;

            SetWindowPos(_form.Handle, HWND_TOP, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            return true;
        }

        public void Restore()
        {
            if (IsReady)
            {
                // 恢复逻辑
                // 这里复用之前的 Restore 逻辑，但需要适配到当前类结构
                RestoreLayout();
            }
        }

        /// <summary>
        /// 复位挤占状态基准（睡眠唤醒 / DPI 变化 / 句柄重建后调用）。
        ///
        /// 为什么要复位：_lastSqueezed* 记录的是「上一轮挤占后的任务列表尺寸」。唤醒后 explorer
        /// 重建了任务列表，它已经是原始尺寸，旧基准却还留着——isSqueezed 判定会把当前尺寸当成
        /// 「我挤过的结果」，于是再减一次 _lastUsed*，任务列表被二次压缩（甚至压成负数宽度被跳过）。
        /// 复位后第一次计算走 needAdjust=true 的完整分支，按当前真实尺寸重新挤占。
        /// 只清基准，不重建窗口、不做任何跨进程调用。
        /// </summary>
        public void ResetSqueezeState()
        {
            _lastSqueezedWidth = -1;
            _lastSqueezedHeight = -1;
            _lastUsedWidth = 0;
            _lastUsedHeight = 0;
            _lastAlignLeft = true;
            _lastVertical = false;
        }

        private void EnsureHandles(IntPtr hTaskbar)
        {
            if (hTaskbar == IntPtr.Zero || !IsWindow(hTaskbar))
            {
                _hReBar = IntPtr.Zero;
                _hMin = IntPtr.Zero;
                _initializedTaskbar = IntPtr.Zero;
                return;
            }

            // 同一个任务栏句柄且内部两个窗口都还活着：沿用；否则（含 Explorer 重建了
            // ReBar/任务列表、或任务栏句柄本身换代）重新枚举，绝不拿旧句柄继续 SetParent。
            if (_initializedTaskbar == hTaskbar &&
                _hReBar != IntPtr.Zero && _hMin != IntPtr.Zero &&
                IsWindow(_hReBar) && IsWindow(_hMin))
                return;

            _initializedTaskbar = hTaskbar;
            _hReBar = IntPtr.Zero;
            _hMin = IntPtr.Zero;

            // Win10 结构：Shell_TrayWnd -> ReBarWindow32 -> MSTaskSwWClass
            // 必须用 GetWindow 逐层查找：ExplorerPatcher 改造过的任务栏里，FindWindowEx
            // 跨进程匹配这几个类名会返回 0（实测），会让策略永远停留在 IsReady=false
            // 并退化成 SetWindowPos(0,0)，面板就跑到屏幕左上角去了。
            _hReBar = FindChildByClass(hTaskbar, "ReBarWindow32");
            if (_hReBar == IntPtr.Zero)
                _hReBar = FindChildByClass(hTaskbar, "WorkerW");

            if (_hReBar != IntPtr.Zero)
            {
                _hMin = FindChildByClass(_hReBar, "MSTaskSwWClass");
                if (_hMin == IntPtr.Zero)
                    _hMin = FindChildByClass(_hReBar, "MSTaskListWClass");
            }
        }

        // =================================================================
        // 核心布局逻辑 (从 TaskbarWin10LayoutHelper 移植)
        // =================================================================
        private bool TryAdjustLayout(int w, int h, int manualOffset, bool alignLeft, out int x, out int y)
        {
            x = 0; y = 0;
            if (!IsReady) return false;

            if (!GetWindowRect(_hMin, out RECT rMin) || !GetWindowRect(_hReBar, out RECT rBar))
                return false;

            Rectangle rcMin = Rectangle.FromLTRB(rMin.left, rMin.top, rMin.right, rMin.bottom);
            Rectangle rcBar = Rectangle.FromLTRB(rBar.left, rBar.top, rBar.right, rBar.bottom);

            bool isVertical = rcBar.Height > rcBar.Width;

            // 如果方向改变，重置状态
            if (isVertical != _lastVertical)
            {
                _lastSqueezedWidth = -1;
                _lastSqueezedHeight = -1;
                _lastVertical = isVertical;
            }

            if (isVertical)
            {
                return AdjustVerticalLayout(rcMin, rcBar, w, h, manualOffset, alignLeft, out x, out y);
            }
            else
            {
                return AdjustHorizontalLayout(rcMin, rcBar, w, h, manualOffset, alignLeft, out x, out y);
            }
        }

        private bool AdjustVerticalLayout(Rectangle rcMin, Rectangle rcBar, int w, int h, int manualOffset, bool alignLeft, out int x, out int y)
        {
            int currentRelTop = rcMin.Top - rcBar.Top;
            int originalRelTop = currentRelTop;
            int originalHeight = rcMin.Height;
            // [Fix 1] 增加容差判断，防止 1px 抖动导致的死循环闪烁
            bool isSqueezed = _lastSqueezedHeight > 0 && Math.Abs(rcMin.Height - _lastSqueezedHeight) <= GAP_TOLERANCE;

            if (isSqueezed)
            {
                originalHeight = rcMin.Height + _lastUsedHeight;
                if (_lastAlignLeft) // 之前是顶部挤占
                    originalRelTop = currentRelTop - _lastUsedHeight;
            }

            // [Fix 2] 挤占高度
            int effectiveHeight = h;
            int totalUsedHeight = h + manualOffset;
            bool needAdjust = !isSqueezed || (totalUsedHeight != _lastUsedHeight) || (alignLeft != _lastAlignLeft);

            int targetHeight = originalHeight;
            int targetRelTop = originalRelTop;
            
            if (alignLeft)
            {
                // 居顶模式
                // 任务栏图标起始位置 = 原始位置 + 插件高度 + 偏移量 (随插件一起下移)
                targetRelTop += effectiveHeight + manualOffset;
                // 剩余空间变小
                targetHeight = originalHeight - effectiveHeight - manualOffset;
                
                y = originalRelTop + manualOffset;
            }
            else
            {
                // 居底模式
                y = rcBar.Height - h - manualOffset; // Form 位置保持不变
                int maxTaskListHeight = y - originalRelTop;
                targetHeight = maxTaskListHeight;
            }

            if (needAdjust)
            {
                if (targetHeight > 0)
                {
                    // [关键] 最后一参 bRepaint 必须是 false：
                    // MoveWindow 后跟 WM_PAINT 的话，Windows 会**在我们的调用栈里同步等 explorer 的
                    // UI 线程重绘整条任务列表**（MSTaskSwWClass 是 explorer 的窗口）。唤醒瞬间 explorer
                    // 正忙着重建任务栏，这一等就叠成 AppHangXProcB1（explorer 卡在等 LiteMonitor 返回）。
                    // 传 false 只是移动：explorer 自己下一次 WM_PAINT 会重绘，视觉上察觉不到。
                    MoveWindow(_hMin, 0, targetRelTop, rcMin.Width, targetHeight, false);
                    _lastSqueezedHeight = targetHeight;
                    _lastUsedHeight = originalHeight - targetHeight; 
                    _lastAlignLeft = alignLeft;
                }
            }
            else
            {
                _lastSqueezedHeight = rcMin.Height;
            }

            x = (rcBar.Width - w) / 2;
            return true;
        }

        private bool AdjustHorizontalLayout(Rectangle rcMin, Rectangle rcBar, int w, int h, int manualOffset, bool alignLeft, out int x, out int y)
        {
            int currentRelLeft = rcMin.Left - rcBar.Left;
            int originalRelLeft = currentRelLeft;
            int originalWidth = rcMin.Width;
            // [Fix 1] 增加容差判断，防止 1px 抖动导致的死循环闪烁
            bool isSqueezed = _lastSqueezedWidth > 0 && Math.Abs(rcMin.Width - _lastSqueezedWidth) <= GAP_TOLERANCE;

            if (isSqueezed)
            {
                originalWidth = rcMin.Width + _lastUsedWidth;
                if (_lastAlignLeft) 
                    originalRelLeft = currentRelLeft - _lastUsedWidth;
            }

            // [Fix 2] 挤占宽度
            int effectiveWidth = w;
            int totalUsedWidth = w + manualOffset;
            bool needAdjust = !isSqueezed || (totalUsedWidth != _lastUsedWidth) || (alignLeft != _lastAlignLeft);

            int targetWidth = originalWidth;
            int targetRelLeft = originalRelLeft;

            if (alignLeft)
            {
                // 居左模式
                // 任务栏图标起始位置 = 原始位置 + 插件宽度 + 偏移量 (随插件一起右移)
                targetRelLeft += effectiveWidth + manualOffset;
                // 剩余空间变小
                targetWidth = originalWidth - effectiveWidth - manualOffset;
                
                x = originalRelLeft + manualOffset;
            }
            else
            {
                // 居右模式
                x = rcBar.Width - w - manualOffset; // Form 位置保持不变
                int maxTaskListWidth = x - originalRelLeft;
                targetWidth = maxTaskListWidth;
            }

            if (needAdjust)
            {
                if (targetWidth > 0)
                {
                    // [关键] bRepaint=false，理由同 AdjustVerticalLayout：
                    // 不要在自己的调用栈里同步等 explorer 重绘任务列表（唤醒期会拖成 explorer 卡死）。
                    MoveWindow(_hMin, targetRelLeft, 0, targetWidth, rcMin.Height, false);
                    _lastSqueezedWidth = targetWidth;
                    _lastUsedWidth = originalWidth - targetWidth;
                    _lastAlignLeft = alignLeft;
                }
            }
            else
            {
                _lastSqueezedWidth = rcMin.Width;
            }

            y = (rcBar.Height - h) / 2;
            return true;
        }

        private void RestoreLayout()
        {
            // 简单恢复：如果之前有记录挤占信息，尝试还原
            if (_lastSqueezedWidth != -1 || _lastSqueezedHeight != -1)
            {
                if (GetWindowRect(_hMin, out RECT rMin) && GetWindowRect(_hReBar, out RECT rBar))
                {
                    Rectangle rcMin = Rectangle.FromLTRB(rMin.left, rMin.top, rMin.right, rMin.bottom);
                    Rectangle rcBar = Rectangle.FromLTRB(rBar.left, rBar.top, rBar.right, rBar.bottom);
                    
                    bool isVertical = rcBar.Height > rcBar.Width;

                    if (isVertical)
                    {
                         // 垂直恢复
                         int currentRelTop = rcMin.Top - rcBar.Top;
                         int originalRelTop = currentRelTop;
                         if (_lastAlignLeft) originalRelTop = currentRelTop - _lastUsedHeight;
                         int originalHeight = rcMin.Height + _lastUsedHeight;

                         if (originalHeight > 0 && originalRelTop >= 0)
                            // [关键] bRepaint 同样必须是 false：这里是唤醒/退出时的恢复路径，
                            // true 会让 Windows 在我们的调用栈里同步等 explorer 重绘整条任务列表，
                            // 唤醒瞬间正是 explorer 最忙的时候（AppHangXProcB1 的成因之一）。
                            MoveWindow(_hMin, 0, originalRelTop, rcMin.Width, originalHeight, false);
                    }
                    else
                    {
                        // 水平恢复
                        int currentRelLeft = rcMin.Left - rcBar.Left;
                        int originalRelLeft = currentRelLeft;
                        if (_lastAlignLeft) originalRelLeft = currentRelLeft - _lastUsedWidth;
                        int originalWidth = rcMin.Width + _lastUsedWidth;

                        if (originalWidth > 0 && originalRelLeft >= 0)
                            // [关键] bRepaint=false，理由同上（恢复路径也不能同步等 explorer 重绘）。
                            MoveWindow(_hMin, originalRelLeft, 0, originalWidth, rcMin.Height, false);
                    }
                }
                _lastSqueezedWidth = -1;
                _lastSqueezedHeight = -1;
            }
        }
    }
}
