using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq; 
using System.Windows.Forms;
using System.Threading.Tasks;
using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Controls;

namespace LiteMonitor.src.UI.SettingsPage
{
    public class TaskbarPage : SettingsPageBase
    {
        private Panel _container;
        private List<Control> _customColorInputs = new List<Control>();
        private List<Control> _customLayoutInputs = new List<Control>();
        private Control _styleCombo;
        private CheckBox _chkCustomLayout;
        
        // 类型名称修正为 LiteComboBox
        private LiteComboBox _cbFont;
        private Task<List<string>> _taskFonts;

        // ====== 每核心条带渐变 ======
        private Panel? _gradRowsPanel;             // 颜色点行的容器（动态重建）
        private CpuCoreGradientPreview? _gradPreview;
        private LiteCheck? _chkGradient;

        public TaskbarPage()
        {
            this.BackColor = UIColors.MainBg;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);
            _container = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20) }; 
            this.Controls.Add(_container);

            // 1. 启动后台任务 (字体扫描)
            _taskFonts = Task.Run(() => {
                try {
                    return FontFamily.Families.Select(f => f.Name).ToList();
                } catch {
                    return new List<string> { Settings.DEFAULT_TB_FONT };
                }
            });

            // 2. 立即构建 UI (此时 Config 为 null，必须安全访问)
            InitializeUI();
        }

        private void InitializeUI()
        {
            CreateGeneralGroup(); 
            CreateLayoutGroup();
            CreateColorGroup();   
            CreateGradientGroup();
        }

        public override void OnShow()
        {
            base.OnShow();
            if (Config == null) return;
            
            // 3. 异步填充字体
            PopulateFonts();
        }

        private async void PopulateFonts()
        {
            if (_cbFont == null || _cbFont.Inner.Items.Count > 5) return; 

            var fonts = await _taskFonts;
            
            // ★★★ 锁定布局 ★★★
            this.SuspendLayout();
            try
            {
                string current = Config.TaskbarFontFamily ?? Settings.DEFAULT_TB_FONT;
                if (!fonts.Contains(current)) fonts.Insert(0, current);

                _cbFont.Inner.BeginUpdate();
                _cbFont.Inner.Items.Clear();
                // 优化：使用 AddRange (如果你的 Inner 是标准 ComboBox)
                _cbFont.Inner.Items.AddRange(fonts.ToArray());
                
                if (fonts.Contains(current)) _cbFont.Inner.SelectedItem = current;
                else if (_cbFont.Inner.Items.Count > 0) _cbFont.Inner.SelectedIndex = 0;
                _cbFont.Inner.EndUpdate();
            }
            finally
            {
                this.ResumeLayout(true);
                // 强制刷新一次布局，解决异步加载字体导致底部留白未被正确计算的问题
                _container.PerformLayout();
            }
        }

        public override void Save()
        {
            base.Save();
            // 预览开关只是界面临时标记，保存后复位，避免下次启动仍停在「另一套」
            RestorePreview();
            if (Config != null) TaskbarRenderer.ReloadStyle(Config);
        }

        /// <summary>
        /// 复位「预览另一套配色」：draft 与 live 都清掉，并按 live 重刷任务栏样式。
        /// 设置页被取消/直接关闭时也要调用，否则预览会一直留在任务栏上。
        /// </summary>
        public static void RestorePreview()
        {
            Settings live = Settings.Load();
            if (live != null)
            {
                live.TaskbarPreviewOtherScheme = false;
                TaskbarRenderer.ReloadStyle(live);
            }
            foreach (var f in Application.OpenForms)
                if (f is LiteMonitor.TaskbarForm tf) tf.RefreshThemeNow();
        }

        private void CreateGeneralGroup()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.TaskbarSettings"));

            // ★★★ 修复：增加 Config? 判空和默认值 ★★★
            var chkShow = group.AddToggle(this, "Menu.TaskbarShow", 
                () => Config?.ShowTaskbar ?? true, 
                v => { if(Config!=null) Config.ShowTaskbar = v; });
            chkShow.CheckedChanged += (s, e) => { if(Config!=null) EnsureSafeVisibility(null, null, chkShow); };

            // Style Combo
            var combo = group.AddComboIndex(this, "Menu.TaskbarStyle",
                new[] { LanguageManager.T("Menu.TaskbarStyleBold"), LanguageManager.T("Menu.TaskbarStyleRegular") },
                // UI: 0=Bold, 1=Regular | Config: 1=Bold, 0=Regular
                () => (Config?.TaskbarPresetStyle ?? 1) == 1 ? 0 : 1,
                idx => { if (Config != null) Config.TaskbarPresetStyle = (idx == 0) ? 1 : 0; }
            );
            _styleCombo = combo; 
            _styleCombo.Enabled = !(Config?.TaskbarCustomLayout ?? false);

            group.AddToggle(this, "Menu.TaskbarSingleLine", () => Config?.TaskbarSingleLine ?? false, v => { if(Config!=null) Config.TaskbarSingleLine = v; });

            // [新增] 每核心 CPU 占用条带开关（默认开启）
            group.AddToggle(this, "Menu.TaskbarCpuCores",
                () => Config?.TaskbarShowCpuCores ?? true,
                v => { if (Config != null) Config.TaskbarShowCpuCores = v; });
            group.AddToggle(this, "Menu.TaskbarHoverShowAll", () => Config?.TaskbarHoverShowAll ?? false, v => { if (Config != null) Config.TaskbarHoverShowAll = v; });
            group.AddToggle(this, "Menu.ClickThrough", () => Config?.TaskbarClickThrough ?? false, v => { if(Config!=null) Config.TaskbarClickThrough = v; });
           
            // Monitor Selection
            var screens = Screen.AllScreens;
            var screenNames = screens.Select((s, i) => $"{i + 1}: {s.DeviceName.Replace(@"\\.\DISPLAY", "Display ")}{(s.Primary ? " [Main]" : "")}").ToList();
            screenNames.Insert(0, LanguageManager.T("Menu.Auto"));
            
            group.AddComboIndex(this, "Menu.TaskbarMonitor", screenNames.ToArray(), 
                () => {
                    if (string.IsNullOrEmpty(Config?.TaskbarMonitorDevice)) return 0;
                    var idx = Array.FindIndex(screens, s => s.DeviceName == Config.TaskbarMonitorDevice);
                    return idx >= 0 ? idx + 1 : 0;
                },
                idx => {
                    if (Config == null) return;
                    if (idx == 0) Config.TaskbarMonitorDevice = ""; 
                    else Config.TaskbarMonitorDevice = screens[idx - 1].DeviceName;
                }
            );

            // Double Click Action
            string[] actions = { 
                LanguageManager.T("Menu.ActionToggleVisible"),
                LanguageManager.T("Menu.ActionTaskMgr"), 
                LanguageManager.T("Menu.ActionSettings"),
                LanguageManager.T("Menu.ActionTrafficHistory"),
                LanguageManager.T("Menu.CleanMemory"),
                LanguageManager.T("Menu.OpenWeb")
            };
            group.AddComboIndex(this, "Menu.DoubleClickAction", actions,
                () => Config?.TaskbarDoubleClickAction ?? 0,
                idx => { if(Config!=null) Config.TaskbarDoubleClickAction = idx; }
            );

            group.AddComboIndex(this, "Menu.TaskbarAlign",
                new[] { LanguageManager.T("Menu.TaskbarAlignRight"), LanguageManager.T("Menu.TaskbarAlignLeft") },
                () => (Config?.TaskbarAlignLeft ?? false) ? 1 : 0,
                idx => { if(Config!=null) Config.TaskbarAlignLeft = (idx == 1); }
            );

            group.AddInt(this, "Menu.TaskbarOffset", "px", 
                () => Config?.TaskbarManualOffset ?? 0, 
                v => { if(Config!=null) Config.TaskbarManualOffset = v; });

            group.AddHint(LanguageManager.T("Menu.TaskbarAlignTip"));
            AddGroupToPage(group);
        }

        private void CreateLayoutGroup()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.TaskbarCustomLayout")); 
            _customLayoutInputs.Clear();

            var chk = group.AddToggle(this, "Menu.TaskbarCustomLayout", 
                () => Config?.TaskbarCustomLayout ?? false, 
                v => { if(Config!=null) Config.TaskbarCustomLayout = v; });
            _chkCustomLayout = chk;
            chk.CheckedChanged += (s, e) => {
                foreach(var c in _customLayoutInputs) c.Enabled = chk.Checked;
                if (_styleCombo != null) 
                {
                    _styleCombo.Enabled = !chk.Checked;
                }
            };

            void AddL(Control ctrl) {
                _customLayoutInputs.Add(ctrl);
                ctrl.Enabled = Config?.TaskbarCustomLayout ?? false;
            }

            // ★★★ 字体 ComboBox (LiteComboBox) ★★★
            var initialFonts = new List<string> { Settings.DEFAULT_TB_FONT };
            _cbFont = (LiteComboBox)group.AddCombo(this, "Menu.TaskbarFont", initialFonts, 
                () => Config?.TaskbarFontFamily ?? Settings.DEFAULT_TB_FONT, 
                v => { if(Config!=null && Config.TaskbarCustomLayout) Config.TaskbarFontFamily = v; }
            );
            AddL(_cbFont);

            group.AddHint(LanguageManager.T("Menu.TaskbarCustomLayoutTip"));

            AddL(group.AddDouble(this, "Menu.TaskbarFontSize", "pt", 
                () => Config?.TaskbarFontSize ?? Settings.DEFAULT_TB_SIZE_REGULAR, 
                v => { if(Config!=null && Config.TaskbarCustomLayout) Config.TaskbarFontSize = (float)v; }));
            
            AddL(group.AddToggle(this, "Menu.TaskbarFontBold", 
                () => Config?.TaskbarFontBold ?? false, 
                v => { if (Config != null && Config.TaskbarCustomLayout) Config.TaskbarFontBold = v; }));


            AddL(group.AddInt(this, "Menu.TaskbarItemSpacing", "px", 
                () => Config?.TaskbarItemSpacing ?? Settings.DEFAULT_TB_GAP, 
                v => { if(Config!=null && Config.TaskbarCustomLayout) Config.TaskbarItemSpacing = v; }));
            
            AddL(group.AddInt(this, "Menu.TaskbarInnerSpacing", "px", 
                () => Config?.TaskbarInnerSpacing ?? Settings.DEFAULT_TB_INNER_REGULAR, 
                v => { if(Config!=null && Config.TaskbarCustomLayout) Config.TaskbarInnerSpacing = v; }));
            
            AddL(group.AddInt(this, "Menu.TaskbarVerticalPadding", "px", 
                () => Config?.TaskbarVerticalPadding ?? Settings.DEFAULT_TB_VOFF, 
                v => { if(Config!=null && Config.TaskbarCustomLayout) Config.TaskbarVerticalPadding = v; }));

            AddGroupToPage(group);
        }

        private void CreateColorGroup()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.TaskbarCustomColors"));
            _customColorInputs.Clear();

            var chkColor = group.AddToggle(this, "Menu.TaskbarCustomColors", 
                () => Config?.TaskbarCustomStyle ?? false, 
                v => { if(Config!=null) Config.TaskbarCustomStyle = v; });
            
            chkColor.CheckedChanged += (s, e) => {
                foreach(var c in _customColorInputs) c.Enabled = chkColor.Checked;
            };

            // Color Picker Tool
            var tbResult = new LiteUnderlineInput("#000000", "", "", 65, null, HorizontalAlignment.Center);
            tbResult.Padding = UIUtils.S(new Padding(0, 5, 0, 1)); 
            tbResult.Inner.ReadOnly = true; 
            var btnPick = new LiteSortBtn("🖌"); 
            btnPick.Location = new Point(UIUtils.S(70), UIUtils.S(1));
            btnPick.Click += (s, e) => {
                using (Form f = new Form { FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized, TopMost = true, Cursor = Cursors.Cross })
                {
                    Bitmap bmp = new Bitmap(Screen.PrimaryScreen.Bounds.Width, Screen.PrimaryScreen.Bounds.Height);
                    using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, bmp.Size);
                    f.BackgroundImage = bmp;
                    f.MouseClick += (ms, me) => {
                        Color c = bmp.GetPixel(me.X, me.Y);
                        string hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                        tbResult.Inner.Text = hex;
                        f.Close();
                        if (MessageBox.Show(string.Format("{0} {1}?", LanguageManager.T("Menu.ScreenColorPickerTip"), hex), "LiteMonitor", MessageBoxButtons.YesNo) == DialogResult.Yes)
                        {
                            if (Config != null) Config.TaskbarColorBg = hex;
                            foreach (var control in _customColorInputs)
                                if (control is LiteColorInput ci && ci.Input.Inner.Tag?.ToString() == "Menu.BackgroundColor") { ci.HexValue = hex; break; }
                        }
                    };
                    f.ShowDialog();
                }
            };
            Panel toolCtrl = new Panel { Size = new Size(UIUtils.S(96), UIUtils.S(26)) };
            toolCtrl.Controls.Add(tbResult); toolCtrl.Controls.Add(btnPick);
            group.AddItem(new LiteSettingsItem(LanguageManager.T("Menu.ScreenColorPicker"), toolCtrl));
            group.AddHint(LanguageManager.T("Menu.TaskbarCustomTip"));

            void AddC(string key, Func<string> get, Action<string> set)
            {
                var c = group.AddColor(this, key, get, set);
                c.Input.Inner.Tag = key; 
                c.Enabled = Config?.TaskbarCustomStyle ?? false;
                _customColorInputs.Add(c);
            }

            // ===== 浅色那一套（旧字段，保持原观感）=====
            group.AddHint(LanguageManager.T("Menu.TaskbarColorsLightSet"));
            AddC("Menu.BackgroundColor", () => Config?.TaskbarColorBg ?? "#000000", v => { if(Config!=null) Config.TaskbarColorBg = v; });
            AddC("Menu.LabelColor", () => Config?.TaskbarColorLabel ?? "#FFFFFF", v => { if(Config!=null) Config.TaskbarColorLabel = v; });
            AddC("Menu.ValueSafeColor", () => Config?.TaskbarColorSafe ?? "#00FF00", v => { if(Config!=null) Config.TaskbarColorSafe = v; });
            AddC("Menu.ValueWarnColor", () => Config?.TaskbarColorWarn ?? "#FFFF00", v => { if(Config!=null) Config.TaskbarColorWarn = v; });
            AddC("Menu.ValueCritColor", () => Config?.TaskbarColorCrit ?? "#FF0000", v => { if(Config!=null) Config.TaskbarColorCrit = v; });

            // ===== 深色那一套（上游 #667 第 2 条）=====
            // 两套同时存在，按 Windows 系统深浅色自动取用；下面的预览开关只是界面预览，不写盘。
            group.AddHint(LanguageManager.T("Menu.TaskbarColorsDarkSet"));
            AddC("Menu.BackgroundColorDark", () => Config?.TaskbarColorBgDark ?? "#282828", v => { if(Config!=null) Config.TaskbarColorBgDark = v; });
            AddC("Menu.LabelColorDark", () => Config?.TaskbarColorLabelDark ?? "#F5F5F5", v => { if(Config!=null) Config.TaskbarColorLabelDark = v; });
            AddC("Menu.ValueSafeColorDark", () => Config?.TaskbarColorSafeDark ?? "#66FF99", v => { if(Config!=null) Config.TaskbarColorSafeDark = v; });
            AddC("Menu.ValueWarnColorDark", () => Config?.TaskbarColorWarnDark ?? "#FFD666", v => { if(Config!=null) Config.TaskbarColorWarnDark = v; });
            AddC("Menu.ValueCritColorDark", () => Config?.TaskbarColorCritDark ?? "#FF6666", v => { if(Config!=null) Config.TaskbarColorCritDark = v; });

            // 预览另一套：TaskbarPreviewOtherScheme 是 [JsonIgnore] 的运行期标记，不写盘。
            // 设置页拿的是 draft 副本，而任务栏窗口读的是 live 单例，所以只改 Config 不会立刻生效；
            // 这里同时写 live 并刷新任务栏窗口，保存/关闭设置页时再复位（见 RestorePreview / Save）。
            var chkPreview = group.AddToggle(this, "Menu.TaskbarPreviewOther",
                () => Config?.TaskbarPreviewOtherScheme ?? false,
                v =>
                {
                    if (Config == null) return;
                    Config.TaskbarPreviewOtherScheme = v;
                    Settings live = Settings.Load();
                    if (live != null && !ReferenceEquals(live, Config)) live.TaskbarPreviewOtherScheme = v;
                    TaskbarRenderer.ReloadStyle(Settings.Load());
                    foreach (var f in Application.OpenForms)
                        if (f is LiteMonitor.TaskbarForm tf) tf.RefreshThemeNow();
                });
            chkPreview.Enabled = Config?.TaskbarCustomStyle ?? false;
            chkColor.CheckedChanged += (s, e) => { chkPreview.Enabled = chkColor.Checked; };
            group.AddHint(LanguageManager.T("Menu.TaskbarPreviewOtherTip"));

            AddGroupToPage(group);
        }

        // =====================================================================
        //  每核心条带渐变
        // =====================================================================
        private void CreateGradientGroup()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.CpuCoreGradient"));

            // 总开关：关闭后条带回退到按占用状态的纯色
            _chkGradient = group.AddToggle(this, "Menu.CpuCoreGradientEnabled",
                () => Config?.CpuCoreGradientEnabled ?? true,
                v => { if (Config != null) Config.CpuCoreGradientEnabled = v; });

            _chkGradient.CheckedChanged += (s, e) =>
            {
                if (_gradRowsPanel != null) _gradRowsPanel.Enabled = _chkGradient.Checked;
                _gradPreview?.SetEnabledState(_chkGradient.Checked);
                RefreshGradientNow();
            };

            // 颜色点容器（动态行全部塞进这里，增删时整体重建）
            _gradRowsPanel = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0)
            };
            group.AddFullItem(_gradRowsPanel);

            // 增删按钮
            var btnBox = new Panel { Height = UIUtils.S(34), Margin = new Padding(0) };
            var btnAdd = new LiteButton(LanguageManager.T("Menu.CpuCoreGradientAdd"), false)
            {
                Size = new Size(UIUtils.S(120), UIUtils.S(28)),
                Location = new Point(0, UIUtils.S(2))
            };
            btnAdd.Click += (s, e) => AddGradientStop();

            var btnDel = new LiteButton(LanguageManager.T("Menu.CpuCoreGradientRemove"), false)
            {
                Size = new Size(UIUtils.S(120), UIUtils.S(28)),
                Location = new Point(UIUtils.S(130), UIUtils.S(2))
            };
            btnDel.Click += (s, e) => RemoveLastGradientStop();

            btnBox.Controls.Add(btnAdd);
            btnBox.Controls.Add(btnDel);
            group.AddFullItem(btnBox);

            // 实时预览
            _gradPreview = new CpuCoreGradientPreview
            {
                Dock = DockStyle.Top,
                Height = UIUtils.S(104),
                Margin = new Padding(0)
            };
            var previewWrap = new Panel
            {
                Dock = DockStyle.Top,
                Height = UIUtils.S(112),
                Padding = new Padding(0),
                Margin = new Padding(0)
            };
            previewWrap.Controls.Add(_gradPreview);
            group.AddFullItem(previewWrap);

            group.AddHint(LanguageManager.T("Menu.CpuCoreGradientTip"));

            AddGroupToPage(group);

            // 与其它设置页一致：配置就绪（SetContext/OnShow）时重建行与预览
            RegisterRefresh(SyncGradientStops);

            RebuildGradientRows();
            SyncGradientPreview();
            if (_gradRowsPanel != null && _chkGradient != null) _gradRowsPanel.Enabled = _chkGradient.Checked;
        }

        /// <summary>把配置里的颜色点写到设置界面（供 RegisterRefresh 与初始化共用）。</summary>
        private void SyncGradientStops()
        {
            if (_chkGradient != null)
            {
                bool enabled = Config?.CpuCoreGradientEnabled ?? true;
                _chkGradient.Checked = enabled;
                if (_gradRowsPanel != null) _gradRowsPanel.Enabled = enabled;
            }

            // 打开设置页时先规范化（排序 + 同位置去重），保证列表顺序与任务栏实际的上色顺序一致
            if (Config != null)
            {
                var normalized = CpuCoreGradient.ToSettings(CpuCoreGradient.Normalize(Config.CpuCoreGradientStops));
                if (!ListEquals(normalized, Config.CpuCoreGradientStops))
                    Config.CpuCoreGradientStops = normalized;
            }

            RebuildGradientRows();
            SyncGradientPreview();
        }

        private static bool ListEquals(List<string>? a, List<string>? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        /// <summary>重画预览：读取当前配置的颜色点。</summary>
        private void SyncGradientPreview()
        {
            if (_gradPreview == null) return;
            var raw = Config?.CpuCoreGradientStops;
            _gradPreview.SetStops(raw == null ? CpuCoreGradient.CreateDefault() : raw);
            _gradPreview.SetEnabledState(Config?.CpuCoreGradientEnabled ?? true);
        }

        /// <summary>立即把改动同步给渲染器，任务栏下一帧就变成新颜色。</summary>
        private void RefreshGradientNow()
        {
            if (Config != null) TaskbarRenderer.ReloadGradient(Config);
            SyncGradientPreview();
        }

        private List<string> CurrentStops()
        {
            if (Config == null) return CpuCoreGradient.CreateDefault();
            if (Config.CpuCoreGradientStops == null || Config.CpuCoreGradientStops.Count == 0)
                Config.CpuCoreGradientStops = CpuCoreGradient.CreateDefault();
            return Config.CpuCoreGradientStops;
        }

        private void WriteStops(IEnumerable<GradientStop> stops)
        {
            if (Config == null) return;
            Config.CpuCoreGradientStops = CpuCoreGradient.ToSettings(stops);
            RefreshGradientNow();
        }

        /// <summary>按当前配置重建所有颜色点行（顺序 = 配置里的顺序，保存时统一排序上色）。</summary>
        private void RebuildGradientRows()
        {
            if (_gradRowsPanel == null) return;

            _gradRowsPanel.SuspendLayout();
            try
            {
                foreach (Control c in _gradRowsPanel.Controls)
                    c.Dispose();
                _gradRowsPanel.Controls.Clear();

                // 行序必须与「按百分比升序上色」一致：这里先规范化（排序 + 去重 + 截断），
                // 再按同一顺序写回配置，保证行下标和配置下标一一对应。
                var stops = CpuCoreGradient.Normalize(CurrentStops());
                if (stops.Length == 0) stops = CpuCoreGradient.Parse(CpuCoreGradient.DefaultStops);
                if (Config != null)
                {
                    var canonical = CpuCoreGradient.ToSettings(stops);
                    if (!ListEquals(Config.CpuCoreGradientStops, canonical))
                        Config.CpuCoreGradientStops = canonical;
                }

                int rowH = UIUtils.S(38);
                int index = 0;
                foreach (var stop in stops)
                {
                    _gradRowsPanel.Controls.Add(BuildStopRow(stop, index, rowH));
                    index++;
                }
            }
            finally
            {
                _gradRowsPanel.ResumeLayout(true);
                _gradRowsPanel.PerformLayout();
            }
            if (_container != null) _container.PerformLayout();
        }

        /// <summary>一行颜色点：左侧百分比输入 + 右侧取色器 + 删除按钮。</summary>
        private Control BuildStopRow(GradientStop stop, int index, int rowH)
        {
            var row = new Panel
            {
                Dock = DockStyle.Top,
                Height = rowH,
                Margin = new Padding(0)
            };
            row.Paint += (s, e) =>
            {
                using (var p = new Pen(UIColors.IsLight ? Color.FromArgb(240, 240, 240) : UIColors.Border))
                    e.Graphics.DrawLine(p, 0, row.Height - 1, row.Width, row.Height - 1);
            };

            var lbl = new Label
            {
                Text = LanguageManager.T("Menu.CpuCoreGradientStop"),
                AutoSize = true,
                Font = UIFonts.Regular(9f),
                ForeColor = UIColors.TextMain
            };

            var pos = new LiteNumberInput(
                ((int)Math.Round(stop.Position)).ToString(), "%", "", 52, null, 3)
            {
                Padding = UIUtils.S(new Padding(0, 5, 0, 1))
            };
            pos.Inner.TextChanged += (s, e) =>
            {
                if (!int.TryParse(pos.Inner.Text, out int v)) return;
                CommitStopPosition(index, v);
            };

            var color = new LiteColorInput(stop.Hex)
            {
                Padding = UIUtils.S(new Padding(0, 5, 0, 1))
            };
            color.Input.Inner.TextChanged += (s, e) =>
            {
                string hex = CpuCoreGradient.SanitizeHex(color.Input.Inner.Text, stop.Hex);
                CommitStopColor(index, hex);
            };

            var btnDel = new LiteSortBtn("✕");
            btnDel.Click += (s, e) => RemoveStopAt(index);

            row.Controls.Add(lbl);
            row.Controls.Add(pos);
            row.Controls.Add(color);
            row.Controls.Add(btnDel);

            row.Layout += (s, e) =>
            {
                int mid = row.Height / 2;
                lbl.Location = new Point(0, mid - lbl.Height / 2);
                btnDel.Location = new Point(row.Width - btnDel.Width, mid - btnDel.Height / 2);
                color.Location = new Point(btnDel.Left - color.Width - UIUtils.S(6), mid - color.Height / 2);
                pos.Location = new Point(color.Left - pos.Width - UIUtils.S(6), mid - pos.Height / 2);
            };

            // 整行左右都跟着启用开关走
            row.Enabled = Config?.CpuCoreGradientEnabled ?? true;
            return row;
        }

        /// <summary>改第 index 个颜色点的位置（0..100）；位置冲突时由 Normalize 去重。</summary>
        private void CommitStopPosition(int index, int pct)
        {
            var stops = CpuCoreGradient.Parse(CurrentStops());
            if (index < 0 || index >= stops.Length) return;

            var list = new List<GradientStop>(stops);
            var old = list[index];
            list[index] = new GradientStop(pct, old.R, old.G, old.B);
            WriteStops(list);
        }

        /// <summary>改第 index 个颜色点的颜色。</summary>
        private void CommitStopColor(int index, string hex)
        {
            var stops = CpuCoreGradient.Parse(CurrentStops());
            if (index < 0 || index >= stops.Length) return;
            if (!CpuCoreGradient.TryParseHex(hex, out int r, out int g, out int b)) return;

            var old = stops[index];
            if (old.R == r && old.G == g && old.B == b) return; // 避免 TextChanged 频繁重建

            var list = new List<GradientStop>(stops);
            list[index] = new GradientStop(old.Position, r, g, b);
            WriteStops(list);
        }

        /// <summary>新增一个颜色点：接在最后一档后面，位置按下限留出空间。</summary>
        private void AddGradientStop()
        {
            var stops = CpuCoreGradient.Parse(CurrentStops());
            if (stops.Length >= CpuCoreGradient.MaxStops)
            {
                MessageBox.Show(LanguageManager.T("Menu.CpuCoreGradientLimit"), "LiteMonitor");
                return;
            }

            var list = new List<GradientStop>(stops);

            // 新点放在「最大间隔的中点」：连续点几次也不会和已有档位撞在一起被去重
            var sorted = CpuCoreGradient.Normalize(CurrentStops());
            float newPos = 50f;
            if (sorted.Length >= 2)
            {
                float bestGap = -1f;
                for (int i = 1; i < sorted.Length; i++)
                {
                    float gap = sorted[i].Position - sorted[i - 1].Position;
                    if (gap > bestGap)
                    {
                        bestGap = gap;
                        newPos = (sorted[i].Position + sorted[i - 1].Position) / 2f;
                    }
                }
            }
            newPos = CpuCoreGradient.ClampPosition((float)Math.Round(newPos));

            // 颜色取新位置处的插值色，视觉上平滑
            var mid = CpuCoreGradient.Interpolate(sorted, newPos);
            list.Add(new GradientStop(newPos, mid.R, mid.G, mid.B));

            // 按位置升序排好再写回，保证配置里的顺序始终与「从小到大上色」一致；
            // 用户手动改百分比可能造成临时乱序，这里一并归位。
            list.Sort((a, b) => a.Position.CompareTo(b.Position));
            WriteStops(list);
            RebuildGradientRows();
        }

        /// <summary>删除末尾一个颜色点；至少保留 1 个（1 个点时整条纯色）。</summary>
        private void RemoveLastGradientStop()
        {
            var stops = CpuCoreGradient.Parse(CurrentStops());
            if (stops.Length <= 1) return;

            var list = new List<GradientStop>(stops);
            list.RemoveAt(list.Count - 1);
            WriteStops(list);
            RebuildGradientRows();
        }

        private void RemoveStopAt(int index)
        {
            var stops = CpuCoreGradient.Parse(CurrentStops());
            if (index < 0 || index >= stops.Length || stops.Length <= 1) return;

            var list = new List<GradientStop>(stops);
            list.RemoveAt(index);
            WriteStops(list);
            RebuildGradientRows();
        }

        private void AddGroupToPage(LiteSettingsGroup group)
        {
            var wrapper = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 20) };
            wrapper.Controls.Add(group);
            _container.Controls.Add(wrapper);
            _container.Controls.SetChildIndex(wrapper, 0);
        }
    }
}