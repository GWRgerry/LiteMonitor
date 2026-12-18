using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using static LiteMonitor.src.UI.Helpers.TaskbarWinHelper;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// 任务栏业务助手 (Business Helper)
    /// 职责：布局计算、位置定位、主题检测、菜单与双击逻辑
    /// </summary>
    public class TaskbarBizHelper
    {
        private readonly Form _form;
        private readonly Settings _cfg;
        private readonly TaskbarWinHelper _winHelper;
        
        private Rectangle _taskbarRect = Rectangle.Empty;
        private int _taskbarHeight = 32;
        private IntPtr _hTaskbar = IntPtr.Zero;
        private IntPtr _hTray = IntPtr.Zero;
        // 用 shell 结构而不是版本号：ExplorerPatcher 把 Win11 任务栏改成 Win10 式时，
        // build 仍是 22000+，但右侧预留宽度（timeWidth）不该按 Win11 算。
        private bool _isNativeWin11;
        
        // 样式相关
        private bool _lastIsLightTheme = false;
        private Color _transparentKey = Color.Black;

        public int Height => _taskbarHeight;
        public Rectangle Rect => _taskbarRect;
        public IntPtr HandleTaskbar => _hTaskbar;
        public Color TransparentKey => _transparentKey;
        public bool LastIsLightTheme => _lastIsLightTheme;

        public TaskbarBizHelper(Form form, Settings cfg, TaskbarWinHelper winHelper)
        {
            _form = form;
            _cfg = cfg;
            _winHelper = winHelper;
            _isNativeWin11 = TaskbarWinHelper.IsNativeWin11;
        }

        // =================================================================
        // 样式与主题
        // =================================================================
        /// <summary>
        /// 强制重算透明键色并重新应用分层样式。
        /// CheckTheme 开头有「深浅色没变就早退」的判断，切换「预览另一套」或系统深浅色变化后
        /// 即使 isLight 没变、只换了自定义色那一套，也需要用它绕过该判断。
        /// </summary>
        public void ForceRefresh() => CheckTheme(true);

        public void CheckTheme(bool force = false)
        {
            bool isLight = _winHelper.IsSystemLightTheme();
            if (!force && isLight == _lastIsLightTheme) return;
            _lastIsLightTheme = isLight;

            if (_cfg.TaskbarCustomStyle)
            {
                // 自定义字体背景色统一由 TaskbarRenderer 维护：它已经按系统深浅色选出
                // 当前该用的那一套（浅色/深色，或预览另一套），这里不再自己解析 Settings。
                string bgHex = TaskbarRenderer.CurrentCustomBg;
                Color customColor = TaskbarCustomColors.ParseColor(bgHex, Color.Black);
                if (customColor.R == customColor.G && customColor.G == customColor.B)
                {
                    int r = customColor.R;
                    int g = customColor.G;
                    int b = customColor.B;
                    if (b >= 255) b = 254; else b += 1;
                    _transparentKey = Color.FromArgb(r, g, b);
                }
                else
                {
                    _transparentKey = customColor;
                }
            }
            else
            {
                if (isLight) _transparentKey = Color.FromArgb(210, 210, 211); 
                else _transparentKey = Color.FromArgb(40, 40, 41);       
            }

            _winHelper.ApplyLayeredStyle(_transparentKey, _cfg.TaskbarClickThrough);
        }

        // =================================================================
        // 布局与定位
        // =================================================================
        public void FindHandles()
        {
            var handles = _winHelper.FindHandles(_cfg.TaskbarMonitorDevice);
            _hTaskbar = handles.hTaskbar;
            _hTray = handles.hTray;
        }

        public bool IsTaskbarValid()
        {
            if (_hTaskbar == IntPtr.Zero) return false;
            return TaskbarWinHelper.IsWindow(_hTaskbar);
        }

        public void AttachToTaskbar()
        {
            if (_hTaskbar == IntPtr.Zero) FindHandles();
            if (_hTaskbar == IntPtr.Zero) return;
            _winHelper.AttachToTaskbar(_hTaskbar);
        }

        /// <summary>复位挤占状态基准（唤醒恢复流程第 3 步调用，仅 Win10 式布局有实际动作）。</summary>
        public void ResetSqueezeState()
        {
            _winHelper.ResetSqueezeState();
        }

        public void UpdateTaskbarRect()
        {
            _taskbarRect = _winHelper.GetTaskbarRect(_hTaskbar, _cfg.TaskbarMonitorDevice);
            _taskbarHeight = Math.Max(24, _taskbarRect.Height);
        }

        public bool IsVertical()
        {
            return _taskbarRect.Height > _taskbarRect.Width;
        }

        public void UpdatePlacement(int panelWidth)
        {
            if (_hTaskbar == IntPtr.Zero) return;

            int leftScreen = _taskbarRect.Left;
            int topScreen;

            // ★★★ 垂直任务栏定位 ★★★
            if (IsVertical())
            {
                // 如果策略自带布局逻辑 (如 Win10 挤占模式)，直接委托处理
                if (_winHelper.UsesInternalLayout)
                {
                    // 注意：垂直模式下，Width 是固定的（任务栏宽度），Height 是 Monitor 高度
                    _winHelper.SetPosition(_hTaskbar, 0, 0, _taskbarRect.Width, _form.Height, _cfg.TaskbarManualOffset, _cfg.TaskbarAlignLeft);
                    return;
                }

                // 尝试定位到托盘上方
                int bottomLimit = _taskbarRect.Bottom;
                
                if (_hTray != IntPtr.Zero && _winHelper.GetWindowRectWrapper(_hTray, out Rectangle trayRect))
                {
                    if (trayRect.Top >= _taskbarRect.Top && trayRect.Bottom <= _taskbarRect.Bottom)
                    {
                        bottomLimit = trayRect.Top;
                    }
                }

                topScreen = bottomLimit - _form.Height - _cfg.TaskbarManualOffset - 6;
                if (topScreen < _taskbarRect.Top) topScreen = _taskbarRect.Top;

                var adjusted = AdjustForBandOcclusion(leftScreen, topScreen, _taskbarRect.Width, _form.Height);
                _winHelper.SetPosition(_hTaskbar, adjusted.left, adjusted.top, _taskbarRect.Width, _form.Height);
                return;
            }

            // ★★★ 水平任务栏定位 ★★★

            Screen currentScreen = Screen.FromRectangle(_taskbarRect);
            if (currentScreen == null) currentScreen = Screen.PrimaryScreen;
            
            bool sysCentered = TaskbarWinHelper.IsCenterAligned();
            bool isPrimary = currentScreen.Primary;
            
            int rawWidgetWidth = TaskbarWinHelper.GetWidgetsWidth();      
            int manualOffset = _cfg.TaskbarManualOffset; 
            int leftModeTotalOffset = rawWidgetWidth + manualOffset;
            int sysRightAvoid = sysCentered ? 0 : rawWidgetWidth;
            int rightModeTotalOffset = sysRightAvoid + manualOffset;

            // 原生 Win11 任务栏右侧时钟区更宽，兜底定位时要让开
            int timeWidth = _isNativeWin11 ? 90 : 0; 
            // 左右位置跟设置走。老式任务栏保留原来的「系统居中才左排」约束；
            // 原生 Win11 是浮层，位置自己算，不必要求系统居中（用户可能选左对齐但系统仍居中）。
            bool alignLeft = _cfg.TaskbarAlignLeft && (sysCentered || _isNativeWin11);

            topScreen = _taskbarRect.Top;

            if (alignLeft)
            {
                int startX = _taskbarRect.Left + 6;
                if (leftModeTotalOffset > 0) startX += leftModeTotalOffset;
                leftScreen = startX;
            }
            else
            {
                // 如果策略自带布局逻辑 (如 Win10 挤占模式)，直接委托处理
                // 我们不需要计算 Right 偏移，位置由 Strategy 内部决定
                if (_winHelper.UsesInternalLayout)
                {
                    _winHelper.SetPosition(_hTaskbar, 0, 0, panelWidth, _taskbarHeight, _cfg.TaskbarManualOffset, _cfg.TaskbarAlignLeft);
                    return;
                }

                if (isPrimary && _hTray != IntPtr.Zero && _winHelper.GetWindowRectWrapper(_hTray, out Rectangle tray))
                {
                    leftScreen = tray.Left - panelWidth - 6;
                    leftScreen -= rightModeTotalOffset;
                }
                else
                {
                    leftScreen = _taskbarRect.Right - panelWidth - 10;
                    leftScreen -= rightModeTotalOffset;
                    leftScreen -= timeWidth;
                }
            }

            var bandAdjusted = AdjustForBandOcclusion(leftScreen, topScreen, panelWidth, _taskbarHeight);
            _winHelper.SetPosition(_hTaskbar, bandAdjusted.left, bandAdjusted.top, panelWidth, _taskbarHeight);
        }

        /// <summary>
        /// 开始菜单展开时 explorer 会把 Shell_TrayWnd 抬到更高的 window band（实测 6），
        /// 普通顶层窗口（band 1）即使置顶也会被整个任务栏矩形盖住。检测到任务栏 band 高于
        /// 面板自身时，把浮层沿屏幕法线移到任务栏矩形之外；band 回落即恢复原位。
        /// 挤占式（Win10 式）挂在 ReBar 下，不适用此规避。
        /// </summary>
        private (int left, int top) AdjustForBandOcclusion(int left, int top, int width, int height)
        {
            if (_winHelper.UsesInternalLayout || _hTaskbar == IntPtr.Zero || !_form.IsHandleCreated || _taskbarRect.IsEmpty)
                return (left, top);
            try
            {
                if (!NativeMethods.GetWindowBand(_hTaskbar, out uint taskbarBand)) return (left, top);
                if (!NativeMethods.GetWindowBand(_form.Handle, out uint panelBand)) return (left, top);
                if (!TaskbarBandPlacement.NeedsEscape(taskbarBand, panelBand)) return (left, top);

                var screen = Screen.FromRectangle(_taskbarRect);
                if (screen == null) return (left, top);
                var proposed = new Rectangle(left, top, width, height);
                var adjusted = TaskbarBandPlacement.AvoidOcclusion(proposed, _taskbarRect, screen.Bounds, taskbarBand, panelBand);
                return (adjusted.Left, adjusted.Top);
            }
            catch (EntryPointNotFoundException) { return (left, top); }
            catch (DllNotFoundException) { return (left, top); }
        }

        public void BuildVerticalLayout(List<Column> cols)
        {
            var s = _cfg.GetStyle(); 
            
            int w = _taskbarRect.Width;
            if (w < 20) w = 60; 

            int itemHeight = (int)(s.Size * 1.5f + 6); 
            if (itemHeight < 20) itemHeight = 20;

            int margin = Math.Max(0, s.Inner / 2);
            int contentWidth = w - (margin * 2);

            int y = 0;
            foreach (var col in cols)
            {
                col.Bounds = Rectangle.Empty;
                col.BoundsTop = Rectangle.Empty;
                col.BoundsBottom = Rectangle.Empty;

                // [新增] 垂直任务栏不显示每核心条带（横向条带在竖排里无法呈现），直接跳过
                if (col.Top != null && col.Top.Key == CpuCoreBarGeometry.MetricKey) continue;
                if (col.Bottom != null && col.Bottom.Key == CpuCoreBarGeometry.MetricKey) continue;

                if (col.Top != null)
                {
                    col.BoundsTop = new Rectangle(margin, y, contentWidth, itemHeight);
                    y += itemHeight;
                }

                if (col.Bottom != null)
                {
                    col.BoundsBottom = new Rectangle(margin, y, contentWidth, itemHeight);
                    y += itemHeight;
                }

                if (col.Top != null && col.Bottom == null)
                {
                    col.Bounds = col.BoundsTop;
                }

                y += s.VOff;
            }
            _form.Width = w;
            _form.Height = y;
        }

        // =================================================================
        // 交互动作
        // =================================================================
        public async void HandleDoubleClick(MainForm mainForm, UIController ui)
        {
            switch (_cfg.TaskbarDoubleClickAction)
            {
                case 1: try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskmgr") { UseShellExecute = true }); } catch { } break;
                case 2: 
                    foreach (Form f in Application.OpenForms) { if (f is SettingsForm) { f.Activate(); return; } }
                    new SettingsForm(_cfg, ui, mainForm).Show(); 
                    break;
                case 3: 
                    foreach (Form f in Application.OpenForms) { if (f is TrafficHistoryForm) { f.Activate(); return; } }
                    new TrafficHistoryForm(_cfg).Show(); 
                    break;
                case 4: 
                    try { using (var form = new CleanMemoryForm()) await form.StartCleaningAsync(); } catch { } 
                    break;
                case 5:
                    Core.Actions.WebActions.OpenWebMonitor(_cfg);
                    break;
                case 0: 
                default:
                    if (mainForm.Visible) mainForm.HideMainWindow(); else mainForm.ShowMainWindow();
                    break;
            }
        }
    }
}
