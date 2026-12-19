using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using static LiteMonitor.src.UI.Helpers.NativeMethods;

namespace LiteMonitor
{
    public class TaskbarForm : Form
    {
        private readonly Settings _cfg;
        private readonly UIController _ui;
        private readonly MainForm _mainForm;
        private readonly System.Windows.Forms.Timer _timer = new();

        // ★★★ 双助手架构 ★★★
        private readonly TaskbarWinHelper _winHelper;
        private readonly TaskbarBizHelper _bizHelper;
        
        private HorizontalLayout _layout;
        private List<Column>? _cols;
        private ContextMenuStrip? _currentMenu;
        private DateTime _lastFindHandleTime = DateTime.MinValue;
        private string _lastLayoutSignature = "";

        // [去抖] 待确认的布局签名与已连续出现的 tick 次数
        // 布局签名单帧抖动（单位/文本长度瞬时变化）不应立刻重建面板，需连续 2 个 tick 稳定才重建
        private string _pendingSignature = "";
        private int _pendingCount;

        // [去抖] 重建布局所需的最小稳定 tick 数
        private const int LayoutSigStableTicks = 2;

        // [保护] 上一次完成布局时的列数（Build 不会增删列，只能与上一次布局比较列数是否变化）
        private int _lastBuildColCount;

        // [护栏] 大跳变时待确认的新宽度与已连续观测到的 tick 数。
        // 旧实现只靠「超过阈值就忽略」，一旦宽度被写成异常小值（如 2px）就永久锁死，
        // 因为 jumpLimit = max(60, 2/2) = 60 让随后任何正常宽度都超阈值。
        // 现在按 TaskbarPanelWidth.Decide 分三档：不可信→保留旧值；跳变大→等连续稳定；其余→直接应用。
        private int _pendingWidth;
        private int _pendingWidthCount;

        // [自愈] 当前 layout 生效的 DPI 缩放。HorizontalLayout 只在构造时快照 DPI，
        // 远程桌面（Todesk 虚拟显示器）会话切换会让任务栏 DPI 变化，
        // 不重建 layout 就会一直沿用旧缩放，面板宽度再也回不来（必须重启软件）。
        private float _layoutDpiScale;

        // [自愈] 待确认的新 DPI 缩放与已连续观察到的 tick 次数（防止 DPI 读数的瞬态跳变触发反复重建）
        private float _pendingDpiScale;
        private int _pendingDpiCount;
        private const int DpiStableTicks = 2;
        private readonly TaskbarTooltipHelper _tooltipHelper;
        
        // 公开属性
        public string TargetDevice { get; private set; } = "";

        // 判断菜单是否打开
        public bool IsMenuOpen => _currentMenu != null && !_currentMenu.IsDisposed && _currentMenu.Visible;
        
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int WM_ENABLE = 0x000A;

        // [窗口层守卫] 负责两件事：
        // 1) 前台窗口变化（焦点切到任务栏、开始菜单展开/收起）后把面板重新置顶，避免被压住看不见；
        // 2) 设置页 ShowDialog 期间模态循环把面板禁用后立刻恢复可用，让左右键仍能响应。
        // 两者都不激活窗口、不抢焦点。
        private readonly TaskbarZOrderGuard _zOrderGuard;

        // ---- 睡眠唤醒冷静期 / UI 降级节流（见 PowerResumeMonitor、UiThreadWatchdog）----
        // 上一次「真正干活」的 Tick 时刻（TickCount64）。冷静期与降级节流都按它算间隔：
        // 定时器在某次卡顿里可能积压多次回调，按 Interval 算会立刻把积压的回调全放行。
        private long _lastRealTick;

        // 最近一次执行过唤醒恢复流程的 ResumeEpoch。同一次唤醒会被 WndProc 与 SystemEvents
        // 两路广播重复投递（只刷新时间戳、不 +1 epoch），按 epoch 去重保证恢复流程只跑一次。
        private int _handledResumeEpoch = -1;

        // 冷静期/降级期把右键菜单投递到消息队列时，防止连点重复建菜单。
        private bool _menuPending;

        // 构造阶段可能因 ApplyLayeredStyle 首次创建窗口句柄；构造完成前不把 OnHandleCreated
        // 当作「句柄被 Explorer 销毁后的重建」来重放样式/挂载。
        private bool _constructed;

        public TaskbarForm(Settings cfg, UIController ui, MainForm mainForm)
        {
            _cfg = cfg;
            _ui = ui;
            _mainForm = mainForm;
            TargetDevice = _cfg.TaskbarMonitorDevice;

            // 初始化组件
            _winHelper = new TaskbarWinHelper(this);
            _bizHelper = new TaskbarBizHelper(this, _cfg, _winHelper);
            _zOrderGuard = new TaskbarZOrderGuard(this, _winHelper);

            // 窗体属性
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            ControlBox = false;
            TopMost = false;
            DoubleBuffered = true;

            ReloadLayout();

            _bizHelper.CheckTheme(true);
            _bizHelper.FindHandles();
            
            _bizHelper.AttachToTaskbar();
            _winHelper.ApplyLayeredStyle(_bizHelper.TransparentKey, _cfg.TaskbarClickThrough);

            ApplyRefreshRate();
            _timer.Tick += (_, __) => Tick();
            _timer.Start();

            // 鼠标悬浮提示初始化
            _tooltipHelper = new TaskbarTooltipHelper(this, _cfg, _ui);

            // 构造阶段已经做过 FindHandles / AttachToTaskbar / ReloadLayout，
            // 把当前 epoch 记成「已处理」，否则下面这第一次 Tick 会再整条重跑一遍恢复流程
            // （上一次真实唤醒的 epoch 与本实例无关，真正的新唤醒会让 epoch 再 +1）。
            _handledResumeEpoch = PowerResumeMonitor.ResumeEpoch;

            _constructed = true;
            Tick();
        }

        /// <summary>
        /// 让任务栏定时器跟上当前设置里的刷新率。
        /// 定时器间隔原本只在构造时设置一次，改设置后不重启就不会生效，所以由 AppActions 在应用设置时再调一次。
        /// </summary>
        public void ApplyRefreshRate()
        {
            _timer.Interval = RefreshRate.ForTaskbar(_cfg.RefreshMs);
        }

        /// <summary>
        /// 立即按当前 Settings 重算任务栏配色并重画（设置页「预览另一套配色」用）。
        /// ReloadStyle 只读 Settings，不重建布局，代价很小。
        /// </summary>
        public void RefreshThemeNow()
        {
            TaskbarRenderer.ReloadStyle(_cfg);
            _bizHelper.ForceRefresh();
            Invalidate();
        }

        public void ReloadLayout()
        {
            _layout = new HorizontalLayout(ThemeManager.Current, 300, LayoutMode.Taskbar, _cfg);
            _layoutDpiScale = _layout.DpiScale; // 记录本次生效的缩放，供 Tick 检测 DPI 变化
            _pendingDpiScale = 0f;
            _pendingDpiCount = 0;
            _lastLayoutSignature = ""; // 重置签名，强制重算
            _pendingSignature = "";
            _pendingCount = 0;
            _lastBuildColCount = 0;
            _winHelper.ApplyLayeredStyle(_bizHelper.TransparentKey, _cfg.TaskbarClickThrough);
            _bizHelper.CheckTheme(true);

            // 更新悬浮窗模式 (支持热切换)
            _tooltipHelper?.ReloadMode();

            // 注意：这里仍然可能因为 _cols 为空而暂时不 Build，
            // 但随后的 Tick 会在获取到新数据后自动 Build
            if (_cols != null && _cols.Count > 0)
            {
                _layout.Build(_cols, _bizHelper.Height);
                // [护栏] 只接受可信宽度：重载布局时测量可能因远程会话切换而失效（PanelWidth 退化成 pad*2=2），
                // 直接写进 Width 会让 Tick 的突变保护永久锁死在这个坏值上。
                if (TaskbarPanelWidth.IsSane(_layout.PanelWidth))
                {
                    Width = _layout.PanelWidth;
                    _lastBuildColCount = _cols.Count; // 这里已按新宽度应用，列数基准同步更新
                }
                else
                {
                    UiWidthLog.Note($"重载布局时宽度不可信，保持旧宽度 old={Width} new={_layout.PanelWidth}");
                }
                _pendingWidth = _layout.PanelWidth;
                _pendingWidthCount = 1;
                _bizHelper.UpdatePlacement(Width);
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _zOrderGuard?.Dispose();
                _winHelper?.RestoreTaskbar();
                _timer.Stop();
                _timer.Dispose();
                _currentMenu?.Dispose();
                _tooltipHelper?.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void WndProc(ref Message m)
        {
            // [模态自愈] 设置页 ShowDialog 期间，模态消息循环会对同一线程上所有顶层窗口
            // EnableWindow(FALSE)（面板没有 owner 也一样，实测），被禁用的窗口收到点击只会
            // 发系统提示音、消息根本进不到这里 —— 这就是「打开设置页后左右键没动作、只响提示音」。
            // 收到「被禁用」的通知后立刻把自己重新启用，并且不把这条消息交给基类：
            // 交给基类会让 WinForms 认为控件已禁用，把后续鼠标消息一起丢掉。
            // 只启用自己，绝不 Activate，设置页仍是唯一的模态窗口。
            if (m.Msg == WM_ENABLE)
            {
                if (m.WParam == IntPtr.Zero)
                {
                    _zOrderGuard?.EnsureEnabled();
                    return;
                }
                base.WndProc(ref m);
                return;
            }

            // [Fix] 兼容性修复：在 Win11 25H2 + StartAllBack 环境下，
            // 右键事件会穿透到原生任务栏。
            // 因此不再区分系统版本，统一拦截右键按下和抬起消息。
            if (m.Msg == WM_RBUTTONDOWN)
            {
                return; // 吞掉按下事件，防止穿透
            }

            if (m.Msg == WM_RBUTTONUP)
            {
                // [模态] 两条配合的改动：
                // 1) 先把面板自己恢复成可用状态。窗口被模态循环禁用时点击根本进不到 WndProc，
                //    这一句是兜底（WM_ENABLE 那条路径通常已经先恢复了）。
                // 2) 常规路径仍同步弹菜单，不再 BeginInvoke。点击是在 wParam 的鼠标释放消息里处理的，
                //    同步弹出可以让菜单立刻跟上这次输入；投递到消息队列会晚一拍，
                //    菜单可能在鼠标捕获已经转移之后才出现。
                // 实测：模态期间 ContextMenuStrip.Show 正常工作，菜单不会被模态循环关掉，
                // 设置页也不受影响（仍 enabled、仍可见）。
                // [唤醒冷静期] 只有冷静期/降级期才由 ShowContextMenuOrDefer 改成投递，见那里的说明。
                _zOrderGuard?.EnsureEnabled();
                ShowContextMenuOrDefer();
                return;
            }

            // [Fix] 强制拦截双击事件
            // 当悬浮窗(Tooltip)显示时，WinForms 的标准双击事件可能因为焦点/激活状态的微妙变化而失效。
            // 这里直接在消息层处理 WM_LBUTTONDBLCLK，确保双击动作始终能被触发。
            if (m.Msg == WM_LBUTTONDBLCLK)
            {
                // 双击可能弹出主面板或设置页，这里只恢复自己的可用状态，
                // 不做强制置顶：会话刚弹出的窗口（尤其模态设置页）不该被面板反压在下面。
                // 面板自身的可见性由 Tick 的常规置顶逻辑与前台变化监听负责。
                _zOrderGuard?.EnsureEnabled();

                // [唤醒冷静期] 双击默认动作是开设置页 / 任务管理器 / 关主面板，都算重活：
                // 唤醒瞬间在这里同步做，explorer 会一直等我们返回（AppHangXProcB1）。
                // 冷静期与降级期改成投递到消息队列，这一拍只把消息收下、立刻返回。
                // 常规路径必须保持同步（回调晚一拍会让双击动作看起来没响应）。
                if (PowerResumeMonitor.ShouldDeferHeavyUi || UiThreadWatchdog.IsDegraded)
                {
                    try
                    {
                        BeginInvoke(new Action(() => _bizHelper.HandleDoubleClick(_mainForm, _ui)));
                    }
                    catch
                    {
                        // 句柄正在销毁时投递会抛 InvalidOperationException：这一拍丢掉即可，
                        // 绝不能在 WndProc 里同步再跑一遍重活
                    }
                }
                else
                {
                    _bizHelper.HandleDoubleClick(_mainForm, _ui);
                }
                return;
            }

            base.WndProc(ref m);
        }

        /// <summary>
        /// 窗口句柄重建时补回 Win32 状态。Explorer 重启时 ReBar 被销毁会连带销毁挂在它下面的
        /// 子窗 TaskbarForm；WinForms 之后再次访问 Handle 会静默重建顶层窗口，但不会重放
        /// SetLayeredWindowAttributes（颜色键）和 SetParent 挂载。这里在重建完成后立刻重放，
        /// 避免面板变成没有透明键/浮在错误位置的不可见窗口。
        /// </summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!_constructed || IsDisposed) return;

            try
            {
                _winHelper.ApplyLayeredStyle(_bizHelper.TransparentKey, _cfg.TaskbarClickThrough);
                if (_bizHelper.IsTaskbarValid())
                {
                    _bizHelper.ResetSqueezeState();
                    _bizHelper.AttachToTaskbar();
                }
            }
            catch (Exception ex)
            {
                UiWidthLog.Note("[HANDLE] 句柄重建后重放样式/挂载失败: " + ex.Message);
            }
        }

        private void ShowContextMenu()
        {
            if (_currentMenu != null)
            {
                _currentMenu.Dispose();
                _currentMenu = null;
            }

            _currentMenu = MenuManager.Build(_mainForm, _cfg, _ui, "Taskbar");

            // 原来这里无条件调 TaskbarWinHelper.ActivateWindow(this.Handle)（= SetForegroundWindow），
            // 目的是让菜单能收到键盘输入。但设置页开着时面板是被模态循环禁用的，
            // 强行置前台既可能失败，也可能把设置页的激活状态抢走（用户正在操作的窗口不该被顶掉）。
            // 实测：只要面板是 enabled 状态，模态期间 ContextMenuStrip.Show 就能正常接收
            // 鼠标与键盘、菜单也不会被模态循环关掉，因此模态期间只保证自己可用、不抢前台；
            // 没有模态窗口时保持原来的行为不变。
            if (IsModalFormOpen())
            {
                _zOrderGuard?.EnsureEnabled();
            }
            else
            {
                TaskbarWinHelper.ActivateWindow(this.Handle);
            }

            _currentMenu.Show(Cursor.Position);
        }

        /// <summary>
        /// 右键菜单入口：常规路径保持同步弹出（见 WndProc 里的说明），
        /// 只有冷静期/降级期才把建菜单投递到消息队列，避免在唤醒瞬间让 explorer 等我们。
        /// </summary>
        private void ShowContextMenuOrDefer()
        {
            if (PowerResumeMonitor.ShouldDeferHeavyUi || UiThreadWatchdog.IsDegraded)
            {
                if (_menuPending) return;
                _menuPending = true;
                try
                {
                    BeginInvoke(new Action(() => { _menuPending = false; ShowContextMenu(); }));
                }
                catch
                {
                    // 句柄正在销毁：投递失败，必须复位标记，否则菜单会被永久卡住
                    _menuPending = false;
                }
                return;
            }

            ShowContextMenu();
        }

        /// <summary>
        /// 线程上是否有模态窗口正开着（设置页 / 关于页都是 ShowDialog）。
        /// 用 Form.Modal 而不是自己维护标记：ShowDialog 结束后它自动变回 false，
        /// 不会因为异常路径漏掉复位而让右键菜单永远不进前台。
        /// </summary>
        private bool IsModalFormOpen()
        {
            foreach (Form f in Application.OpenForms)
            {
                if (ReferenceEquals(f, this)) continue;
                if (f.Modal && f.Visible) return true;
            }
            return false;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                ShowContextMenu();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left)
            {
                _bizHelper.HandleDoubleClick(_mainForm, _ui);
            }
        }

        /// <summary>
        /// [自愈] 任务栏 DPI 变化检测与布局重建。
        /// HorizontalLayout 只在构造时快照 DPI；远程桌面（Todesk 虚拟显示器）会话切换会让任务栏 DPI
        /// 在 96/120 之间切换，旧实现一直沿用旧缩放，面板宽度再也回不来（必须重启软件）。
        /// 连续 DpiStableTicks 个 tick 都读到同一个新 DPI 才重建，避免瞬时读数引起反复重建。
        /// 返回 true 表示本 tick 已重建并应用宽度，调用方应跳过本次 tick 的其余布局逻辑。
        /// </summary>
        private bool TryRelayoutOnDpiChange()
        {
            float current;
            try
            {
                int dpi = TaskbarWinHelper.GetTaskbarDpi();
                current = dpi > 0 ? dpi / 96f : 1.0f;
            }
            catch
            {
                return false;
            }

            // 首次或基准无效：直接记录，不做重建
            if (_layoutDpiScale <= 0f)
            {
                _layoutDpiScale = current;
                _pendingDpiScale = 0f;
                _pendingDpiCount = 0;
                return false;
            }

            // 与生效缩放一致：清空待确认状态
            if (Math.Abs(current - _layoutDpiScale) < 0.01f)
            {
                _pendingDpiScale = 0f;
                _pendingDpiCount = 0;
                return false;
            }

            // 累计同一个新 DPI 的连续出现次数
            if (Math.Abs(current - _pendingDpiScale) < 0.01f) _pendingDpiCount++;
            else { _pendingDpiScale = current; _pendingDpiCount = 1; }

            if (_pendingDpiCount < DpiStableTicks) return false;

            // 确认变化：重建布局并立即应用新宽度（这是合法变化，不走突变保护）
            UiWidthLog.Note($"任务栏 DPI 变化 {_layoutDpiScale:0.##} -> {current:0.##}，重建布局");

            _layout = new HorizontalLayout(ThemeManager.Current, 300, LayoutMode.Taskbar, _cfg);
            _layoutDpiScale = _layout.DpiScale;
            _pendingDpiScale = 0f;
            _pendingDpiCount = 0;
            _lastLayoutSignature = "";
            _pendingSignature = "";
            _pendingCount = 0;
            _lastBuildColCount = 0;

            if (_cols != null && _cols.Count > 0)
            {
                _layout.Build(_cols, _bizHelper.Height);
                // [护栏] 同 ReloadLayout：DPI 切换瞬间测量可能读不到字形，别把 2px 写进 Width。
                if (TaskbarPanelWidth.IsSane(_layout.PanelWidth))
                {
                    Width = _layout.PanelWidth;
                    _lastBuildColCount = _cols.Count;
                }
                else
                {
                    UiWidthLog.Note($"DPI 重建时宽度不可信，保持旧宽度 old={Width} new={_layout.PanelWidth}");
                }
                _pendingWidth = _layout.PanelWidth;
                _pendingWidthCount = 1;
                _lastLayoutSignature = _layout.GetLayoutSignature(_cols) + "_" + _bizHelper.Height;
                _bizHelper.UpdatePlacement(Width);
            }

            Invalidate();
            return true;
        }

        private void Tick()
        {
            if (IsDisposed) return;

            // ====================================================================
            // [唤醒冷静期 / 降级节流] 必须放在所有跨进程窗口调用之前
            // ====================================================================
            // 睡眠唤醒瞬间 explorer 正在重建任务栏，而我们对它的窗口做的是跨进程同步调用
            // （FindWindow / SetParent / SetWindowPos / MoveWindow）。这段时间里每调一次都可能让
            // explorer 的 UI 线程等在我们的窗口过程上（AppHangXProcB1）。所以下面三条判断
            // 一律在「第一个真正干活的语句」之前，命中就只重画一帧然后立刻返回。
            //
            // 注意：这里不能用 _timer.Stop() / 改 Interval —— 停了就没人恢复，
            // 改 Interval 又会让恢复时间取决于设置里的刷新率。一律「早退但不改定时器」。
            long now = Environment.TickCount64;

            // 先写看门狗的时间戳：它判「UI 线程是否卡死」靠的就是我们自己报告活着。
            Interlocked.Exchange(ref UiThreadWatchdog.LastTickStamp, now);

            PowerResumeState state = PowerResumeMonitor.Evaluate(now);
            if (state != PowerResumeState.Running)
            {
                // 硬冷静期：绝对静默，零跨进程调用，只按旧 _cols 重画（面板不空白）。
                if (state == PowerResumeState.HardCooldown) { Invalidate(); return; }

                // 慢速期：完整逻辑但降频——1s 内最多跑一次真实 tick。
                if (state == PowerResumeState.SlowMode && now - _lastRealTick < 1000) { Invalidate(); return; }

                // 软冷静期：只读探测，每秒最多放行一次真实 tick（配额由 ProbeDue 抢占）。
                if (state == PowerResumeState.SoftCooldown && !PowerResumeMonitor.ProbeDue(now)) { Invalidate(); return; }
            }

            // 降级节流：看门狗判定 UI 线程卡顿后，把 Tick 降到 ThrottleMs(2000) 一次。
            // 定时器在某次卡顿里可能积压多次回调，所以按「距上次真实 tick」算间隔。
            if (UiThreadWatchdog.ThrottleMs > 0 && now - _lastRealTick < UiThreadWatchdog.ThrottleMs)
            {
                Invalidate();
                return;
            }

            // 唤醒后的恢复流程：同一个 epoch 只跑一次，整条流程自己吞异常。
            int epoch = PowerResumeMonitor.ResumeEpoch;
            if (epoch != _handledResumeEpoch)
            {
                _handledResumeEpoch = epoch;
                RunResumeRecovery();
                return;
            }

            _lastRealTick = now;

            // Explorer 重启 / EP 切换任务栏风格会销毁旧 ReBar，挂在它下面的子窗句柄也随之一并销毁。
            // 此时不要继续调用 Z 序守卫/主题/定位（访问 Handle 会静默重建顶层窗口却没人重放样式），
            // 而是等新任务栏就绪后按「重建句柄 → 重放颜色键 → 重新挂载 → 重建布局」整条恢复。
            // 正常情况下 MainForm 收到 WM_TASKBARCREATED 也会重建整个 TaskbarForm；这是广播
            // 丢失/延迟时的兜底，二者谁先到都可以。
            if (!IsHandleCreated)
            {
                TryRecoverAfterShellRestart();
                return;
            }

            // [窗口层] 第一轮 Tick 时窗口句柄已创建，可以安装前台变化监听了（只需装一次）。
            // 之后每次前台窗口变化都会立刻补一次置顶，所以「焦点切到任务栏」「开始菜单展开」
            // 这类场景不用等下一次 Tick；这里的低频兜底只处理钩子漏掉的情况
            //（如 Explorer 自己重绘任务栏、钩子装不上），且只在确实被压住时才动 Z 序。
            _zOrderGuard?.EnsureHookInstalled();
            _zOrderGuard?.EnsureEnabled();
            _zOrderGuard?.EnsureVisible();

            // [Fix] 周期性检查句柄，防止 Explorer 重启后句柄失效
            // 优化：仅在重试期或句柄无效时调用 FindHandles，且限制调用频率
            bool isHandleInvalid = !_bizHelper.IsTaskbarValid();
            
            // 如果处于重试期，或者句柄无效且距离上次查找超过2秒(防止无Explorer时高频空转)
            if (isHandleInvalid && (DateTime.Now - _lastFindHandleTime).TotalSeconds > 2)
            {
                _bizHelper.FindHandles();
                _lastFindHandleTime = DateTime.Now;
            }

            // [Fix] 原写法 Math.Abs(Environment.TickCount) 在 TickCount 回绕到 int.MinValue 时抛 OverflowException
            // （每 24.855 天一次，长期只睡眠不关机的机器必中），异常走 Program.LogCrash → MessageBox 模态，
            // 正好把正在等我们返回的 explorer 按死。改用 TickCount64 永不回绕。
            if (Environment.TickCount64 % 5000 < _cfg.RefreshMs) _bizHelper.CheckTheme();

            // [Fix Part 1] 防空数据保护
            // 使用临时变量接收，先判断数据有效性，再赋值给成员变量 _cols
            // 防止在 UI 重建期间(RebuildLayout)获取到空列表导致任务栏闪烁或清空
            var nextCols = _ui.GetTaskbarColumns();
            if (nextCols == null || nextCols.Count == 0) return;
            
            _cols = nextCols; // 确认有效后再更新引用

            _bizHelper.UpdateTaskbarRect(); 

            // [自愈] 任务栏 DPI 变化检测。
            // HorizontalLayout 在构造时快照 DPI，Todesk 虚拟显示器远程连接/断开会让任务栏 DPI 在 96/120 之间切换，
            // 旧实现会一直沿用旧缩放（面板宽度再也回不去，必须重启软件）。
            // 这里连续 DpiStableTicks 个 tick 都读到不同的 DPI 才重建布局，避免瞬时读数抖动引起反复重建。
            if (TryRelayoutOnDpiChange()) return;

            // [Fix Part 2] 布局变更检测
            if (_bizHelper.IsVertical())
            {
                // 垂直模式逻辑简单且无测量开销，直接重算即可
                _bizHelper.BuildVerticalLayout(_cols);
                _lastLayoutSignature = "vertical";
            }
            else
            {
                // [保护] 从垂直模式切回水平模式时，宽度基准（垂直下是任务栏宽度）与列数基准都已失效，
                // 重置去抖状态与列数记录，保证切回来的第一帧就能应用正确的面板宽度。
                if (_lastLayoutSignature == "vertical")
                {
                    _pendingSignature = "";
                    _pendingCount = 0;
                    _lastBuildColCount = 0;
                }

                // [优化] 智能判断更新条件
                // 1. 必须检查：如果列表是新生成的（坐标还没算过，Bounds为空），必须重算！
                // 这解决了“主界面显隐导致任务栏消失”的问题
                bool isUninitialized = (_cols.Count > 0 && _cols[0].Bounds.IsEmpty);

                // 2. 常规检查：如果内容长度/结构变了（签名变了），也要重算
                string currentSig = _layout.GetLayoutSignature(_cols) + "_" + _bizHelper.Height;
                bool isContentChanged = (currentSig != _lastLayoutSignature);

                // [去抖] 签名变化不立刻重建：同一新签名必须连续出现 LayoutSigStableTicks 个 tick 才认账，
                // 这样单位切换、文本长度之类的单帧抖动不会每帧触发重建 + 重新定位。
                // 首次布局（Bounds 为空）不走去抖，仍然立即重建。
                bool isSignatureStable = false;
                if (isContentChanged)
                {
                    if (currentSig == _pendingSignature)
                    {
                        _pendingCount++;
                    }
                    else
                    {
                        _pendingSignature = currentSig;
                        _pendingCount = 1;
                    }

                    isSignatureStable = (_pendingCount >= LayoutSigStableTicks);
                }
                else
                {
                    // 签名回到已生效值，吊销待确认状态
                    _pendingSignature = "";
                    _pendingCount = 0;
                }

                if (isUninitialized || isSignatureStable)
                {
                    int oldWidth = Width;
                    int colCount = _cols.Count;

                    _layout.Build(_cols, _bizHelper.Height);
                    int newWidth = _layout.PanelWidth;

                    // [护栏] 大跳变需要连续稳定若干 tick 才认账，避免把单帧异常宽度写进去；
                    // 但绝不永久锁死：旧宽度异常（如被写成 2px）时直接接受任何合理的新宽度。
                    if (newWidth == _pendingWidth) _pendingWidthCount++;
                    else { _pendingWidth = newWidth; _pendingWidthCount = 1; }

                    var decision = TaskbarPanelWidth.Decide(
                        oldWidth, newWidth, colCount, _lastBuildColCount,
                        isUninitialized, _pendingWidthCount);

                    if (decision == TaskbarPanelWidth.Decision.Accept)
                    {
                        Width = newWidth;
                    }
                    else if (decision == TaskbarPanelWidth.Decision.KeepOld)
                    {
                        // 测得的宽度不可能正常显示（远程会话切换时桌面 DC 量不到字形），
                        // 保留旧宽度，等测量恢复正常。
                        UiWidthLog.Note($"宽度测量不可信，保持旧宽度 old={oldWidth} new={newWidth} cols={colCount}");
                    }
                    else
                    {
                        UiWidthLog.Note($"宽度突变待确认 old={oldWidth} new={newWidth} cols={colCount} n={_pendingWidthCount}");
                    }

                    Height = _bizHelper.Height;
                    
                    _lastLayoutSignature = currentSig;
                    _lastBuildColCount = colCount;
                }
            }
            
            _bizHelper.UpdatePlacement(Width);
            
            _tooltipHelper.UpdateContent();

            Invalidate();
        }

        /// <summary>
        /// 睡眠唤醒后的恢复流程：按 10 步固定顺序把整条链路重建一遍。
        ///
        /// 为什么需要它：唤醒/远程会话切换后，面板可能挂在 explorer 重建前的旧句柄上、
        /// 宽度是按旧 DPI 测的、任务列表的挤占状态也是上一轮的。逐条自愈的常规逻辑要跑好几个
        /// tick 才能收敛（签名去抖 2 tick、宽度护栏 3 tick），这段时间面板是错位或空白的，
        /// 所以这里一次性按依赖顺序重来一遍。
        ///
        /// 顺序不能调：句柄 → 挤占状态 → 挂载 → 矩形 → 布局（重读 DPI）→ 宽度 → 定位 → Z 序 → 悬浮窗。
        /// 全程 try/catch：任何一步失败都记日志并让本 epoch 重跑（_handledResumeEpoch 回退），
        /// 绝不抛出——抛出会走 Program.LogCrash 弹模态框，正好把等我们的 explorer 按住。
        /// </summary>
        private void RunResumeRecovery()
        {
            int epoch = _handledResumeEpoch;
            int failStep = 1;
            try
            {
                // 1. 等 explorer 把任务栏重建出来（窗口存在、尺寸合理、DPI 可读）。
                //    没就绪就整条重来，绝不带着旧句柄往下走。
                failStep = 1;
                if (!PowerResumeMonitor.WaitShellReady())
                {
                    _handledResumeEpoch = epoch - 1; // 下个 tick 重跑
                    return;
                }

                // 2. 重新找句柄：唤醒后 Shell_TrayWnd / ReBarWindow32 / MSTaskSwWClass 可能都是新建的。
                failStep = 2;
                _bizHelper.FindHandles();

                // 3. 复位挤占状态：上一轮的 _lastSqueezedWidth 等基准在 explorer 重建后完全失效，
                //    不复位会把「已挤占」的旧基准套到新任务列表上，算出一个反向的偏移。
                failStep = 3;
                _bizHelper.ResetSqueezeState();

                // 4. 重新挂载（SetParent 到新的 ReBar / 或退回顶层浮层）。
                failStep = 4;
                _bizHelper.AttachToTaskbar();

                // 5. 重新读任务栏矩形：定位与高度都按它算。
                failStep = 5;
                _bizHelper.UpdateTaskbarRect();

                // 6. 重建 HorizontalLayout：它只在构造时快照 DPI，唤醒后 DPI 可能已经变了。
                //    这一步内部会自己 ApplyLayeredStyle / CheckTheme / ReloadMode。
                failStep = 6;
                ReloadLayout();

                // 7. 宽度护栏：只接受可信宽度，测量失效时（远程会话刚恢复）保留旧值。
                failStep = 7;
                if (TaskbarPanelWidth.IsSane(_layout.PanelWidth)) Width = _layout.PanelWidth;

                // 8. 按新宽度、新矩形重新定位。
                failStep = 8;
                _bizHelper.UpdatePlacement(Width);

                // 9. 强制重排一次 Z 序：唤醒后任务栏/开始菜单往往已经排到面板上面。
                //    force:true 跳过「是否被压住」的判断与限流，因为这一步就是恢复动作本身。
                failStep = 9;
                _zOrderGuard?.EnsureVisible(force: true);

                // 10. 悬浮窗模式按当前设置重挂（唤醒后鼠标事件可能已经失效）。
                failStep = 10;
                _tooltipHelper.ReloadMode();

                _lastRealTick = Environment.TickCount64;
                UiWidthLog.Note("[RESUME] epoch=" + epoch + " 恢复流程完成");
            }
            catch (Exception ex)
            {
                // 任何一步失败：记日志 + 让下个 tick 重跑。绝不向外抛（见方法注释）。
                UiWidthLog.Note("[RESUME] step" + failStep + " 失败: " + ex.Message);
                _handledResumeEpoch = epoch - 1;
            }
        }

        /// <summary>
        /// 任务栏句柄换代后，面板窗体本身可能还活着但窗口句柄已被连带销毁（WS_CHILD 子窗）。
        /// 等新 Shell_TrayWnd 出现后再重建句柄，并重放分层样式/挂载/布局/定位。
        /// 每 2 秒最多尝试一次，避免 Explorer 还没起来时空转；异常只记日志不弹框。
        /// </summary>
        private void TryRecoverAfterShellRestart()
        {
            if (IsDisposed) return;
            if ((DateTime.Now - _lastFindHandleTime).TotalSeconds <= 2) return;
            _lastFindHandleTime = DateTime.Now;

            _bizHelper.FindHandles();
            if (!_bizHelper.IsTaskbarValid()) return;

            int failStep = 1;
            try
            {
                // 访问 Handle：WinForms 按当前 CreateParams 重建窗口，随后 OnHandleCreated 会重放
                // WS_EX_LAYERED/颜色键并尝试 Attach。
                IntPtr hwnd = Handle;
                if (!IsWindow(hwnd)) return;

                failStep = 2;
                _bizHelper.AttachToTaskbar();
                failStep = 3;
                _bizHelper.UpdateTaskbarRect();
                failStep = 4;
                ReloadLayout();
                failStep = 5;
                _bizHelper.UpdatePlacement(Width);
                failStep = 6;
                _zOrderGuard?.EnsureVisible(force: true);
                failStep = 7;
                _tooltipHelper.ReloadMode();
                UiWidthLog.Note("[SHELL] 面板句柄已重建并重新挂载 (mode=" + _winHelper.LayoutKind + ")");
            }
            catch (Exception ex)
            {
                UiWidthLog.Note("[SHELL] step" + failStep + " 失败: " + ex.Message);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(_bizHelper.TransparentKey);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // ★ 调试验证用：如果消失时出现了一个红块，说明 OnPaint 被调用但 _cols 为空
            // e.Graphics.FillRectangle(Brushes.Red, 0, 0, 20, 20); 

            if (_cols == null) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            TaskbarRenderer.Render(g, _cols, _bizHelper.LastIsLightTheme);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE (防止点击激活窗口，避免抢占焦点)
                if (_cfg != null && _cfg.TaskbarClickThrough)
                {
                    cp.ExStyle |= WS_EX_TRANSPARENT;
                }
                return cp;
            }
        }
    }
}
