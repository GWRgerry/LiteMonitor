using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Helpers;
using System;
using System.Collections.Generic;
using System.Drawing;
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
        private bool _isWin11;

        public TaskbarForm(Settings cfg, UIController ui, MainForm mainForm)
        {
            _cfg = cfg;
            _ui = ui;
            _mainForm = mainForm;
            TargetDevice = _cfg.TaskbarMonitorDevice;

            _isWin11 = !TaskbarWinHelper.UseLegacySqueezeLayout;

            // 初始化组件
            _winHelper = new TaskbarWinHelper(this);
            _bizHelper = new TaskbarBizHelper(this, _cfg, _winHelper);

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
            // [Fix] 兼容性修复：在 Win11 25H2 + StartAllBack 环境下，
            // 右键事件会穿透到原生任务栏。
            // 因此不再区分系统版本，统一拦截右键按下和抬起消息。
            if (m.Msg == WM_RBUTTONDOWN)
            {
                return; // 吞掉按下事件，防止穿透
            }

            if (m.Msg == WM_RBUTTONUP)
            {
                this.BeginInvoke(new Action(ShowContextMenu));
                return; 
            }

            // [Fix] 强制拦截双击事件
            // 当悬浮窗(Tooltip)显示时，WinForms 的标准双击事件可能因为焦点/激活状态的微妙变化而失效。
            // 这里直接在消息层处理 WM_LBUTTONDBLCLK，确保双击动作始终能被触发。
            if (m.Msg == WM_LBUTTONDBLCLK)
            {
                _bizHelper.HandleDoubleClick(_mainForm, _ui);
                return;
            }

            base.WndProc(ref m);
        }

        private void ShowContextMenu()
        {
            if (_currentMenu != null)
            {
                _currentMenu.Dispose();
                _currentMenu = null;
            }

            _currentMenu = MenuManager.Build(_mainForm, _cfg, _ui, "Taskbar");
            
            TaskbarWinHelper.ActivateWindow(this.Handle);
            _currentMenu.Show(Cursor.Position);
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
            // [Fix] 周期性检查句柄，防止 Explorer 重启后句柄失效
            // 优化：仅在重试期或句柄无效时调用 FindHandles，且限制调用频率
            bool isHandleInvalid = !_bizHelper.IsTaskbarValid();
            
            // 如果处于重试期，或者句柄无效且距离上次查找超过2秒(防止无Explorer时高频空转)
            if (isHandleInvalid && (DateTime.Now - _lastFindHandleTime).TotalSeconds > 2)
            {
                _bizHelper.FindHandles();
                _lastFindHandleTime = DateTime.Now;
            }

            if (Math.Abs(Environment.TickCount) % 5000 < _cfg.RefreshMs) _bizHelper.CheckTheme();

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
