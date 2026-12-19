using LiteMonitor.src.Core;
using LiteMonitor.src.SystemServices;
using LiteMonitor.src.UI;
using LiteMonitor.src.UI.Helpers;
using Microsoft.Win32;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LiteMonitor
{
    public class MainForm : Form
    {
        private readonly Settings _cfg = Settings.Load();
        private UIController? _ui;
        
        // ★★★ 双助手架构 ★★★
        private readonly MainFormWinHelper _winHelper;
        private readonly MainFormBizHelper _bizHelper;
        private readonly int _wmTaskbarCreated;
        private const int WM_DISPLAYCHANGE = 0x007E;
        private CancellationTokenSource _displayChangeCts;

        private Point _dragOffset;
        private bool _uiDragging = false;

        // [电源] SystemEvents.PowerModeChanged 的订阅句柄。必须由字段持有：
        // 用 lambda 直接 += 会让 -= 拿不到同一个委托实例，退订失败；
        // 而 SystemEvents 是**静态**事件，退订失败就等于让它永久持有本 Form（泄漏 + 退出后仍回调）。
        private PowerModeChangedEventHandler? _powerModeHandler;

        // 防止 Win11 自动隐藏无边框 + 无任务栏窗口
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW
                cp.ExStyle &= ~0x00040000; // WS_EX_APPWINDOW
                if (_cfg != null && _cfg.TopMost)
                {
                    cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST，防止句柄重建后丢失置顶样式
                }
                
                // [Fix] 启动时应用鼠标穿透配置，防止因句柄重建导致样式丢失
                if (_cfg != null && _cfg.ClickThrough)
                {
                    cp.ExStyle |= 0x20; // WS_EX_TRANSPARENT
                    cp.ExStyle |= 0x80000; // WS_EX_LAYERED (必须配合才能实现完整穿透)
                }

                return cp;
            }
        }

        // ========== 代理方法 (保持兼容性) ==========
        public void SetClickThrough(bool enable) => _winHelper.SetClickThrough(enable);
        public void InitAutoHideTimer() => _bizHelper.StartTimer();
        public void StopAutoHideTimer() => _bizHelper.StopTimer();
        public void HideTrayIcon() => _bizHelper.SetTrayVisible(false);
        public void ShowTrayIcon() => _bizHelper.SetTrayVisible(true);
        public void RebuildMenus() => _bizHelper.RebuildMenus();
        public void ShowNotification(string title, string text, ToolTipIcon icon) => _bizHelper.ShowNotification(title, text, icon);
        
        // 供 Helper 调用
        public void ToggleLayoutMode() => _bizHelper.ToggleLayoutMode();
        public void EnsureVisibleAndSavePos() => _bizHelper.SavePos();
        public void ApplyRoundedCorners() => _winHelper.ApplyRoundedCorners();
        public void RefreshTopMost(bool forceReinsert = false) => _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert);
        
        // 供外部调用
        public void OpenTaskManager() => _bizHelper.OpenTaskManager();
        public void OpenSettings() => _bizHelper.OpenSettings();
        public void OpenTrafficHistory() => _bizHelper.OpenTrafficHistory();
        public void CleanMemory() => _bizHelper.CleanMemory();

        // ==== 任务栏显示 ====
        private TaskbarForm? _taskbar;
        // Explorer 重启时 WM_TASKBARCREATED 可能连续来好几条；每次广播 +1 版本号，
        // 延迟回调只有仍是最新版本才执行，避免多条回调叠着反复销毁/重建面板；
        // 用户手动 ToggleTaskbar / 关闭主窗口也会 +1，使排队的旧回调作废。
        private int _taskbarRebuildVersion;

        public void ToggleTaskbar(bool show)
        {
            Interlocked.Increment(ref _taskbarRebuildVersion);
            if (show)
            {
                if (_taskbar != null && !_taskbar.IsDisposed)
                {
                    if (_taskbar.TargetDevice != _cfg.TaskbarMonitorDevice)
                    {
                        _taskbar.Close();
                        _taskbar.Dispose();
                        _taskbar = null;
                    }
                }

                if (_taskbar == null || _taskbar.IsDisposed)
                {
                    if (_ui != null)
                    {
                        _taskbar = new TaskbarForm(_cfg, _ui, this);
                        _taskbar.Show();
                    }
                }
                else
                {
                    if (!_taskbar.Visible)
                    {
                        _taskbar.Show();
                        _taskbar.ReloadLayout();
                    }
                }
            }
            else
            {
                if (_taskbar != null)
                {
                    _taskbar.Close();
                    _taskbar.Dispose();
                    _taskbar = null;
                }
            }
        }

        // ========== 构造函数 ==========
        public MainForm()
        {
            // 语言加载
            if (string.IsNullOrEmpty(_cfg.Language))
            {
                string sysLang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLower();
                string langPath = Path.Combine(AppContext.BaseDirectory, "resources/lang", $"{sysLang}.json");
                _cfg.Language = File.Exists(langPath) ? sysLang : "en";
            }
            LanguageManager.Load(_cfg.Language);
            _cfg.SyncToLanguage();

            // 1. 初始化业务
            // ★★★ Fix: 初始化全局 DPI 缩放系数，防止未打开设置面板时弹窗排版异常 ★★★
            UIUtils.ScaleFactor = this.DeviceDpi / 96f;

            TrafficLogger.Load();
            HardwareHistoryLogger.Load();
            src.Plugins.PluginManager.Instance.LoadPlugins(Path.Combine(AppContext.BaseDirectory, "resources", "plugins"));
            src.Plugins.PluginManager.Instance.Start();
            _ui = new UIController(_cfg, this);
            new src.WebServer.LiteWebServer(_cfg);

            // 5. 设置背景色 (这是关键！解耦时漏掉了这行，导致背景是系统默认色而非透明或皮肤色)
            BackColor = ThemeManager.ParseColor(ThemeManager.Current.Color.Background);

            // 2. 初始化双助手
            _winHelper = new MainFormWinHelper(this);
            
            //资源管理器重启监听
            _wmTaskbarCreated = MainFormWinHelper.RegisterTaskbarCreatedMessage();

            // ★★★ 关键修复：补全 SetStyle 调用，开启透明支持 ★★★
            // 原始代码中这里调用了 SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            // 解耦时漏掉了这一行，导致背景无法透明，显示为黑色或系统默认色
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            _winHelper.InitializeStyle(_cfg.TopMost, _cfg.ClickThrough);

            // 原始代码还原：这里需要手动设置 Opacity = 0，
            // 但是要在构造函数里设置，和原始代码保持一致的位置
            this.Opacity = 0; 

            _bizHelper = new MainFormBizHelper(this, _cfg, _ui, _winHelper);
            _bizHelper.Initialize();

            // === 渐入透明度 (还原原始代码逻辑) ===
            // 原始代码是在构造函数末尾启动 Task
            // 之前解耦时移到了 OnShown 里，这可能导致时序差异（OnShown 之前会有一瞬间的默认绘制）
            _winHelper.StartFadeIn(_cfg.Opacity);

            // 3. 事件绑定
            BindEvents();

            SubscribePowerEvents();

            // [UI-STALL] 启动 UI 线程看门狗（线程池定时器，1s 一次）。
            // 它独立于任务栏面板是否存在：主面板自身也可能卡住，且它是睡眠兜底的主要来源
            //（广播丢失时靠墙钟/tick 戳差补发 RESUME）。重复调用无副作用。
            UiThreadWatchdog.Start();
        }

        /// <summary>
        /// 订阅 SystemEvents.PowerModeChanged，作为 WM_POWERBROADCAST 的二次确认。
        ///
        /// 线程模型：回调跑在 SystemEvents 自己的专用隐藏窗口线程上，**既不是 UI 线程也不是线程池**。
        /// 所以回调里只允许写 PowerResumeMonitor 的静态字段（内部全是 Interlocked），
        /// **绝不碰控件、绝不调 BeginInvoke**。回调必须 <1ms。
        ///
        /// 去重交给 PowerResumeMonitor：SystemEvents 的隐藏窗口也是顶层窗口，会与 WndProc
        /// 重复收到同一次唤醒，靠 ResumeEpoch 的「同一轮只 +1」保证幂等。
        ///
        /// 订阅可能抛 InvalidOperationException / ExternalException（例如服务会话里没交互桌面），
        /// 失败就只靠 WndProc，不能影响启动。
        /// </summary>
        private void SubscribePowerEvents()
        {
            try
            {
                _powerModeHandler = OnPowerModeChanged;
                SystemEvents.PowerModeChanged += _powerModeHandler;
            }
            catch (Exception ex)
            {
                _powerModeHandler = null;
                try { UiWidthLog.Note("[POWER] PowerModeChanged 订阅失败，仅靠 WndProc: " + ex.GetType().Name); } catch { }
            }
        }

        private void UnsubscribePowerEvents()
        {
            try
            {
                if (_powerModeHandler != null)
                {
                    SystemEvents.PowerModeChanged -= _powerModeHandler;
                    _powerModeHandler = null;
                }
            }
            catch { }
        }

        /// <summary>
        /// 电源模式变化回调（SystemEvents 专用线程）。**只做静态字段写入**。
        /// </summary>
        private static void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            try
            {
                switch (e.Mode)
                {
                    case PowerModes.Suspend:
                        PowerResumeMonitor.OnBroadcast(PowerResumeMonitor.PBT_APMSUSPEND);
                        break;

                    case PowerModes.Resume:
                        // 这里无法区分 AUTOMATIC / CRITICAL / RESUMESUSPEND，
                        // 按保守的 AUTOMATIC 处理；真要更精细的信息由 WndProc 那条路提供，
                        // 两条路到 PowerResumeMonitor 后会被同一个 epoch 合并。
                        PowerResumeMonitor.OnBroadcast(PowerResumeMonitor.PBT_APMRESUMEAUTOMATIC);
                        break;

                    default:
                        // PowerModes.StatusChange 等：与唤醒无关，不处理
                        break;
                }
            }
            catch
            {
                // 静态事件回调里的异常绝不能外抛（会走到 AppDomain 未处理异常 → 崩溃弹窗）
            }
        }

        private void BindEvents()
        {
            // 拖拽
            MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _ui?.SetDragging(true);
                    _uiDragging = true;
                    _bizHelper.IsDragging = true;
                    _dragOffset = e.Location;
                }
            };
            MouseMove += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (Math.Abs(e.X - _dragOffset.X) + Math.Abs(e.Y - _dragOffset.Y) < 1) return;
                    Location = new Point(Left + e.X - _dragOffset.X, Top + e.Y - _dragOffset.Y);
                }
            };
            MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _ui?.SetDragging(false);
                    _uiDragging = false;
                    _bizHelper.IsDragging = false;
                    _bizHelper.ClampToScreen(); 
                    _bizHelper.SavePos();
                }
            };

            // 双击
            this.DoubleClick += (_, __) => _bizHelper.HandleDoubleClick();
            
            // DPI / Resize
            this.Resize += (_, __) => _winHelper.ApplyRoundedCorners();
            this.VisibleChanged += (_, __) => { if (Visible) _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert: true); };
            this.HandleCreated += (_, __) => _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert: true);
        }

        public void ShowMainWindow()
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            this.Activate();
            _cfg.HideMainForm = false;
            _cfg.Save();

            _bizHelper.ForceShow();
            _winHelper.RefreshTopMost(_cfg.TopMost, forceReinsert: true);
            _bizHelper.RebuildMenus();
        }

        public void HideMainWindow()
        {
            this.Hide();
            _cfg.HideMainForm = true;
            _cfg.Save();
            _bizHelper.RebuildMenus();
        }

        /// <summary>
        /// Explorer 重启 / ExplorerPatcher 切换风格后，旧 TaskbarForm 可能已被连带销毁，
        /// 也可能还活着但句柄/父窗已失效。广播后不再无脑等 3 秒叠多重回调和整窗闪烁，
        /// 而是短暂去抖后重建一次；TaskbarForm 自身的句柄恢复逻辑负责广播丢失/延迟的场景。
        /// </summary>
        private void ScheduleTaskbarRebuild()
        {
            int version = Interlocked.Increment(ref _taskbarRebuildVersion);
            try
            {
                this.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await Task.Delay(600);
                        if (IsDisposed || version != Volatile.Read(ref _taskbarRebuildVersion)) return;

                        ToggleTaskbar(false);
                        if (!_cfg.ShowTaskbar) return;
                        ToggleTaskbar(true);
                        UiWidthLog.Note("[SHELL] 收到 WM_TASKBARCREATED，已重建任务栏面板");
                    }
                    catch (Exception ex)
                    {
                        UiWidthLog.Note("[SHELL] 任务栏重建回调失败: " + ex.Message);
                    }
                }));
            }
            catch (Exception ex)
            {
                UiWidthLog.Note("[SHELL] 投递任务栏重建回调失败: " + ex.Message);
            }
        }

        protected override void WndProc(ref Message m)
        {
            // ---- 电源广播：必须排在这一方法所有分支之前 ----
            // 只写静态时间戳，**绝不做窗口调用**：WM_POWERBROADCAST 是系统同步广播，
            // 广播链上一个慢窗口会拖慢同机所有应用的恢复（正是本次要修的那类问题）。
            //
            // 为什么挂在 MainForm 而不是 TaskbarForm：LegacySqueeze 策略下 TaskbarForm 被
            // SetParent 成 WS_CHILD 子窗口，**收不到广播**（装了 ExplorerPatcher 的机器正好走这条路）。
            // MainForm 恒为顶层窗口，HideMainForm=true 只是 Hide()，句柄与消息泵都在。
            if (m.Msg == PowerResumeMonitor.WM_POWERBROADCAST)
            {
                try { PowerResumeMonitor.OnBroadcast((int)m.WParam); }
                catch { }
                m.Result = (IntPtr)1; // 表示已处理
                return;
            }

            if (m.Msg == _wmTaskbarCreated && _wmTaskbarCreated != 0)
            {
                // [Fix] Explorer 重启后，子窗口 TaskbarForm 会被销毁或失效。
                // 必须由主窗口感知并重建 TaskbarForm，才能恢复显示。
                if (_cfg.ShowTaskbar)
                {
                    // 短暂等待 Explorer 把新任务栏树搭好；同批次多条广播按版本号去重。
                    ScheduleTaskbarRebuild();
                }
            }

            if (m.Msg == WM_DISPLAYCHANGE)
            {
                // [Fix #288] 分辨率改变后，延迟执行位置恢复，确保 Screen.AllScreens 已完全更新
                // 增加防抖机制，避免短时间内多次触发
                _displayChangeCts?.Cancel();
                _displayChangeCts = new System.Threading.CancellationTokenSource();
                var token = _displayChangeCts.Token;

                Task.Delay(500, token).ContinueWith(t => 
                {
                    if (!t.IsCanceled)
                    {
                        this.BeginInvoke(new Action(() => _bizHelper?.RestorePos()));
                    }
                });
            }

            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            _ui?.Render(e.Graphics);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            // 跟随系统模式下按系统深浅色重新解析主题名
            _ui?.ApplyTheme(ThemeManager.ResolveActiveSkin(_cfg));
            _winHelper.ApplyRoundedCorners();
            this.Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            
            // 恢复可见性
            if (_cfg.HideMainForm) this.Hide();
            
            this.Update();
            
            // 恢复位置
            _bizHelper.RestorePos();

            // 确保渲染尺寸正确 (横屏模式)
            if (_cfg.HorizontalMode && _ui != null)
            {
                this.Size = new Size(this.Width, this.Height);
            }
            
            // 移除了 StartFadeIn 调用，因为它已经还原回构造函数了
            _winHelper.ApplyRoundedCorners();
            _bizHelper.KeepVisible(3.0); // 启动保护期

            if (_cfg.ShowTaskbar) ToggleTaskbar(true);

            // 启动 WebServer
            if (_cfg.WebServerEnabled)
            {
                if (src.WebServer.LiteWebServer.Instance?.Start(out string err) == false)
                {
                     ShowNotification("WebServer Error", 
                         (_cfg.Language == "zh" ? "Web服务启动失败: " : "Web Server Failed: ") + err, 
                         ToolTipIcon.Error);
                }
            }
            // 这样既检查了驱动，也检查了更新，以及置顶 透明度 穿透 等，而且时机完美（窗口显示后）
            if (_bizHelper != null)
            {
                 _ = _bizHelper.RunStartupChecksAsync();
            }
            // [Fix] 强制置顶刷新，增加重试机制确保在某些系统环境下依然生效
            if (_cfg.TopMost)
            {
                this.BeginInvoke(new Action(async () =>
                {
                    await Task.Delay(3000);
                    _winHelper.RefreshTopMost(true, forceReinsert: true);
                }));
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            // 作废已排队但还没执行的任务栏重建回调。
            Interlocked.Increment(ref _taskbarRebuildVersion);
            // [电源] 必须最先退订：SystemEvents 是静态事件，晚一步就可能带着已释放的 Form 再回调一次
            UnsubscribePowerEvents();

            // [UI-STALL] 停掉看门狗定时器（Dispose，不是 Stop 定时器语义的降级开关）
            UiThreadWatchdog.Stop();

            _cfg.Save(); 
            TrafficLogger.Save(); 
            HardwareHistoryLogger.Save();
            src.WebServer.LiteWebServer.Instance?.Stop();
            
            base.OnFormClosed(e);
            
            _ui?.Dispose();
            _bizHelper.Dispose();
        }
    }
}
