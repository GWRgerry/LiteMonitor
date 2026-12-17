using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Controls;
using LiteMonitor.src.Core.Actions;

namespace LiteMonitor.src.UI.SettingsPage
{
    public class MonitorPage : SettingsPageBase
    {
        private Panel _container;
        private Panel _containerBar;
        private bool _mainViewBuilt = false;
        private bool _barViewBuilt = false;
        private string _mainViewSig = "";
        private string _barViewSig = "";
        private bool _isLoaded = false;
        private bool _isTaskbarTab = false;
        private string _lastDataSignature = ""; // ★★★ 性能优化：数据指纹

        private Panel _tabPanel;    
        private Panel _headerPanel; 

        private Button _btnTabMain;
        private Button _btnTabBar;
        private LiteCheck _chkLinkHorizontal;
        private LiteCheck _chkOnlyVisible;
        
        private Label _lblCol1; 
        private Label _lblCol2; 
        private Label _lblColUnit;
        private Label _lblCol3; 
        private Label _lblCol4; 
        // 任务栏页才有：给「换列」勾选框一个列头，否则单字符方框看不出是干什么的。
        // 声明为可空：它在 InitHeader() 里创建，构造函数体看不出已赋值（其它列头沿用同一写法，
        // 会各自产生一条 CS8618），这里不再往基线警告里添新的一条，用前判空即可。
        private Label? _lblColBreak;

        private List<MonitorItemConfig> _workingList;

        public MonitorPage()
        {
            this.BackColor = UIColors.MainBg;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);

            _container = CreateListPanel();
            _containerBar = CreateListPanel();
            _containerBar.Visible = false;
            this.Controls.Add(_container);
            this.Controls.Add(_containerBar);

            InitHeader();
            this.Controls.SetChildIndex(_container, 0);
            this.Controls.SetChildIndex(_containerBar, 1);
        }

        private Panel CreateListPanel() => new BufferedPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = UIUtils.S(new Padding(20, 5, 20, 0))
        };

        /// <summary>当前标签对应的列表容器。主界面用 _container（保留给回归反射使用），任务栏页用 _containerBar。</summary>
        private Panel ActiveListPanel => _isTaskbarTab ? _containerBar : _container;

        private void InitHeader()
        {
            _tabPanel = new Panel 
            { 
                Dock = DockStyle.Top, Height = UIUtils.S(42), BackColor = UIColors.MainBg,
                Padding = UIUtils.S(new Padding(20, 0, 20, 0))
            };
            _tabPanel.Paint += (s, e) => {
                using (var p = new Pen(UIColors.Border))
                    e.Graphics.DrawLine(p, 0, _tabPanel.Height - 1, _tabPanel.Width, _tabPanel.Height - 1);
            };

            _btnTabMain = CreateTabButton("🖥️ " + LanguageManager.T("Menu.MainForm"), true);
            _btnTabBar = CreateTabButton("➖ " + LanguageManager.T("Menu.Taskbar") + " / " + LanguageManager.T("Menu.Horizontal"), false);

            _btnTabMain.Click += (s, e) => SwitchTab(false);
            _btnTabBar.Click += (s, e) => SwitchTab(true);

            _btnTabMain.Location = new Point(UIUtils.S(20), UIUtils.S(8));
            // [Fix] 动态跟随：防止 HighDPI 下 AutoSize 尚未计算完成导致重叠
            _btnTabMain.SizeChanged += (s, e) => {
                 _btnTabBar.Location = new Point(_btnTabMain.Right + UIUtils.S(10), UIUtils.S(8));
            };
            // 初始也设置一次 (虽然此时 Width 可能不准，但有了 SizeChanged 兜底)
            _btnTabBar.Location = new Point(_btnTabMain.Right + UIUtils.S(10), UIUtils.S(8));

            _chkLinkHorizontal = new LiteCheck(false, LanguageManager.T("Menu.HorizontalFollowsTaskbar")) 
            {
                AutoSize = true, Visible = false, ForeColor = UIColors.TextSub, Font = UIFonts.Bold(9F)
            };
            
            // Immediate binding to avoid conflict with MainPanelPage
            _chkLinkHorizontal.CheckedChanged += (s, e) => {
                if (Config != null) Config.HorizontalFollowsTaskbar = _chkLinkHorizontal.Checked;
            };
            
            _chkOnlyVisible = new LiteCheck(false, LanguageManager.T("Menu.OnlyShowEnabled")) 
            {
                AutoSize = true, Visible = false, ForeColor = UIColors.TextSub, Font = UIFonts.Bold(9F)
            };
            
            _chkOnlyVisible.CheckedChanged += (s, e) => 
            {
                SaveToWorkingList(isFilteredOverride: !_chkOnlyVisible.Checked);
                ReloadList();
            };
            
            _tabPanel.Resize += (s, e) => {
                _chkLinkHorizontal.Location = new Point(_tabPanel.Width - _chkLinkHorizontal.Width - UIUtils.S(20), UIUtils.S(10));
                _chkOnlyVisible.Location = new Point(_chkLinkHorizontal.Left - _chkOnlyVisible.Width - UIUtils.S(20), UIUtils.S(10));
            };

            _tabPanel.Controls.AddRange(new Control[] { _btnTabMain, _btnTabBar, _chkLinkHorizontal, _chkOnlyVisible });

            _headerPanel = new Panel
            {
                Dock = DockStyle.Top, Height = UIUtils.S(34), BackColor = UIColors.MainBg, 
                Padding = UIUtils.S(new Padding(20, 0, 20, 0))
            };

            _lblCol1 = CreateHeaderLabel(); _lblCol2 = CreateHeaderLabel();
            _lblColUnit = CreateHeaderLabel(); 
            _lblCol3 = CreateHeaderLabel(); _lblCol4 = CreateHeaderLabel();
            _lblColBreak = CreateHeaderLabel();
            _headerPanel.Controls.AddRange(new Control[] { _lblCol1, _lblCol2, _lblColUnit, _lblCol3, _lblCol4, _lblColBreak });
            _lblColBreak.Visible = false; // 默认隐藏：只有切到任务栏页才显示

            this.Controls.Add(_headerPanel);
            this.Controls.Add(_tabPanel);
        }

        private Label CreateHeaderLabel() => new Label { AutoSize = true, ForeColor = UIColors.TextSub, Font = UIFonts.Bold(8F), Visible = true };
        
        private Button CreateTabButton(string text, bool active)
        {
            // [Fix] Scale Padding for High DPI
            var btn = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = UIFonts.Bold(9F), Padding = UIUtils.S(new Padding(5, 0, 5, 0)) };
            btn.FlatAppearance.BorderSize = 0;
            UpdateBtnStyle(btn, active);
            return btn;
        }

        private void UpdateBtnStyle(Button btn, bool active)
        {
            btn.BackColor = active ? UIColors.Primary : Color.Transparent;
            // 选中态底色是固定主色，深色主题下用主题正文色更协调
            btn.ForeColor = active ? (UIColors.IsLight ? Color.White : UIColors.TextMain) : UIColors.TextSub;
        }

        private void SwitchTab(bool toTaskbarMode)
        {
            if (_isTaskbarTab == toTaskbarMode && _isLoaded) return;
            
            bool leavingMode = _isTaskbarTab;
            if (_isLoaded)
            {
                // 把当前标签的编辑写回 _workingList；该标签自身的控件已经是最新状态，
                // 刷新它的签名，切回来时可以直接复用缓存视图，不再整页重建。
                SaveToWorkingList();
                RefreshViewSignature(leavingMode);
            }

            _isTaskbarTab = toTaskbarMode;

            UpdateBtnStyle(_btnTabMain, !_isTaskbarTab);
            UpdateBtnStyle(_btnTabBar, _isTaskbarTab);
            
            _chkLinkHorizontal.Visible = _isTaskbarTab;
            _chkOnlyVisible.Visible = _isTaskbarTab;
            
            if (_isTaskbarTab && Config != null)
                _chkLinkHorizontal.Checked = Config.HorizontalFollowsTaskbar;

            _tabPanel.Width++; _tabPanel.Width--; 
            UpdateHeaderLayout();
            if (_workingList != null) EnsureActiveView();
            else SetActivePanelVisibility();
        }

        // ★★★ 性能优化核心：按需加载 ★★★
        public override void OnShow()
        {
            base.OnShow();
            if (Config == null) return;

            // Sync Checkbox if in taskbar tab (in case it was changed in MainPanelPage)
            if (_isTaskbarTab)
                _chkLinkHorizontal.Checked = Config.HorizontalFollowsTaskbar;

            // 1. 计算数据指纹 (Data Signature)
            // 只要 Config.MonitorItems 的内容（Keys的组合）没变，我们就不需要重新加载
            string currentSig = GenerateSignature();

            // 2. 脏检查：如果已加载且指纹未变，直接返回！(0ms 耗时)
            if (_isLoaded && currentSig == _lastDataSignature) 
            {
                return; 
            }

            // 3. 数据变了（例如在插件页添加了新项），执行全量加载
            try
            {
                var json = JsonSerializer.Serialize(Config.MonitorItems);
                _workingList = JsonSerializer.Deserialize<List<MonitorItemConfig>>(json) ?? new List<MonitorItemConfig>();

                var liveMap = Config.MonitorItems.ToDictionary(x => x.Key, x => x);
                foreach (var item in _workingList)
                {
                    if (liveMap.TryGetValue(item.Key, out var liveItem))
                    {
                        item.DynamicLabel = liveItem.DynamicLabel;
                        item.DynamicTaskbarLabel = liveItem.DynamicTaskbarLabel;
                    }
                }
            }
            catch
            {
                _workingList = new List<MonitorItemConfig>();
            }

            _lastDataSignature = currentSig;
            // 配置内容变了，两个标签的缓存视图都作废，按需重建当前标签即可。
            _mainViewBuilt = false;
            _barViewBuilt = false;
            EnsureActiveView();
            
            _isLoaded = true;
        }

        private string GenerateSignature()
        {
            if (Config?.MonitorItems == null) return "null";
            
            // [Fix] Include DynamicLabel in signature to detect label updates (Plugin Sync)
            var sb = new System.Text.StringBuilder();
            sb.Append(Config.MonitorItems.Count);
            
            foreach (var item in Config.MonitorItems)
            {
                sb.Append('|');
                sb.Append(item.Key);
                // 动态属性
                sb.Append(':');
                sb.Append(item.DynamicLabel ?? ""); 
                sb.Append(':');
                sb.Append(item.DynamicTaskbarLabel ?? "");
                
                // ★★★ 新增：必须包含用户可编辑的属性，否则修改后切回 Tab 不会刷新 ★★★
                sb.Append(':');
                sb.Append(item.UserLabel ?? "");      // 名称
                sb.Append(':');
                sb.Append(item.TaskbarLabel ?? "");   // 简称
                sb.Append(':');
                sb.Append(item.UnitPanel ?? "null");  // 主面板单位 (null表示默认)
                sb.Append(':');
                sb.Append(item.UnitTaskbar ?? "null");// 任务栏单位
                sb.Append(':');
                sb.Append(item.VisibleInPanel ? "1" : "0"); // 可见性也建议加上
                sb.Append(':');
                sb.Append(item.VisibleInTaskbar ? "1" : "0");

            }
            return sb.ToString();
        }

        /// <summary>强制重建当前标签的列表（例如「只显示已启用项」筛选切换、外部数据失效）。</summary>
        private void ReloadList()
        {
            if (_workingList == null || _container == null || _container.IsDisposed || _containerBar == null || _containerBar.IsDisposed) return;
            bool taskbar = _isTaskbarTab;
            BuildView(ActiveListPanel, taskbar);
            SetViewBuilt(taskbar, ComputeViewSignature(taskbar));
            SetActivePanelVisibility();
            _isLoaded = true;
        }

        /// <summary>
        /// 标签切换只做显示/隐藏：两个标签各自保留一份视图，签名未变就直接复用；
        /// 只有首次进入或数据真的变了才重建目标视图。
        /// 旧实现每次切换都会 Dispose 当前视图再重建目标视图，可见窗口下要 1~2.5 秒。
        /// </summary>
        private void EnsureActiveView()
        {
            if (_workingList == null || _container == null || _container.IsDisposed || _containerBar == null || _containerBar.IsDisposed) return;
            bool taskbar = _isTaskbarTab;
            string sig = ComputeViewSignature(taskbar);
            bool built = taskbar ? _barViewBuilt : _mainViewBuilt;
            string prev = taskbar ? _barViewSig : _mainViewSig;
            if (!built || !string.Equals(sig, prev, StringComparison.Ordinal))
            {
                var panel = taskbar ? _containerBar : _container;
                // 先在隐藏状态下构建完，再整块显示：避免可视状态下逐控件创建句柄、反复布局造成数秒卡顿与闪烁。
                panel.Visible = false;
                BuildView(panel, taskbar);
                SetViewBuilt(taskbar, sig);
            }
            SetActivePanelVisibility();
        }

        private void SetViewBuilt(bool taskbarMode, string sig)
        {
            if (taskbarMode) { _barViewBuilt = true; _barViewSig = sig; }
            else { _mainViewBuilt = true; _mainViewSig = sig; }
        }

        private void RefreshViewSignature(bool taskbarMode)
        {
            // 离开的标签刚把编辑写回 _workingList，但它的现有控件已经是最新状态；
            // 刷新签名可让切回来时直接复用，不必因为刚才的编辑整页重建。
            if (taskbarMode) { if (_barViewBuilt) _barViewSig = ComputeViewSignature(true); }
            else { if (_mainViewBuilt) _mainViewSig = ComputeViewSignature(false); }
        }

        private void SetActivePanelVisibility()
        {
            if (_container != null) _container.Visible = !_isTaskbarTab;
            if (_containerBar != null) _containerBar.Visible = _isTaskbarTab;
        }

        /// <summary>视图签名只包含该标签实际显示的字段和顺序，避免另一标签的编辑让它误重建。</summary>
        private string ComputeViewSignature(bool taskbarMode)
        {
            if (_workingList == null) return "null";
            var sb = new System.Text.StringBuilder();
            if (taskbarMode)
            {
                sb.Append("T|").Append(_chkOnlyVisible.Checked ? '1' : '0');
                IEnumerable<MonitorItemConfig> items = _workingList
                    .Where(x => !MultiDeviceKeys.IsMultiDeviceKey(x.Key))
                    .OrderBy(x => x.TaskbarSortIndex)
                    .ThenBy(x => x.SortIndex);
                if (_chkOnlyVisible.Checked) items = items.Where(x => x.VisibleInTaskbar);
                foreach (var x in items)
                {
                    sb.Append('|').Append(x.Key)
                      .Append(':').Append(x.VisibleInTaskbar ? '1' : '0')
                      .Append(':').Append(x.TaskbarBreakAfter ? '1' : '0')
                      .Append(':').Append(MetricLabelResolver.ResolveShortLabel(x))
                      .Append(':').Append(x.UnitTaskbar ?? "null");
                }
            }
            else
            {
                sb.Append('M');
                if (Config?.GroupAliases != null)
                {
                    foreach (var kv in Config.GroupAliases.OrderBy(k => k.Key, StringComparer.Ordinal))
                        sb.Append("|A:").Append(kv.Key).Append('=').Append(kv.Value);
                }
                var items = _workingList.OrderBy(x => x.SortIndex);
                foreach (var g in items.GroupBy(x => x.UIGroup))
                {
                    sb.Append("|G:").Append(g.Key);
                    foreach (var x in g)
                    {
                        sb.Append('|').Append(x.Key)
                          .Append(':').Append(x.VisibleInPanel ? '1' : '0')
                          .Append(':').Append(MetricLabelResolver.ResolveLabel(x))
                          .Append(':').Append(x.UnitPanel ?? "null");
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>按指定标签把 _workingList 构建成控件树（视图构建的唯一实现）。</summary>
        private void BuildView(Panel panel, bool taskbarMode)
        {
            if (panel == null || panel.IsDisposed) return;
            panel.SuspendLayout();
            try
            {
                UpdateLanguageCacheFromWorkingList();

                // 清理旧控件（只有该视图首次构建或数据变化时才走到这里）
                for (int i = panel.Controls.Count - 1; i >= 0; i--)
                {
                    var control = panel.Controls[i];
                    if (control is GroupBlock block)
                    {
                        block.Header.MoveUp -= GroupHeader_MoveUp; block.Header.MoveDown -= GroupHeader_MoveDown;
                        foreach (var row in block.RowsPanel.Controls.OfType<MonitorItemRow>()) { row.MoveUp -= Row_MoveUp; row.MoveDown -= Row_MoveDown; }
                    }
                    else if (control is MonitorItemRow row)
                    {
                        row.MoveUp -= Row_MoveUp; row.MoveDown -= Row_MoveDown;
                    }
                    panel.Controls.RemoveAt(i);
                    control.Dispose();
                }

                UpdateHeaderLayout();

                var controlsToAdd = new List<Control>();
                var spacer = new Panel { Dock = DockStyle.Top, Height = UIUtils.S(30), BackColor = Color.Transparent };
                controlsToAdd.Add(spacer);

                if (taskbarMode)
                {
                    // [Fix] Taskbar sort fallback to Global SortIndex if TaskbarSortIndex is 0 (or equal)
                    // [多设备] 额外显卡/网卡/硬盘（GPU2.* / NET2.* / DISK2.*）按设计不进任务栏，
                    // 这里直接排除，免得列出一堆勾了也不生效的项。
                    var items = _workingList
                        .Where(x => !MultiDeviceKeys.IsMultiDeviceKey(x.Key))
                        .OrderBy(x => x.TaskbarSortIndex)
                        .ThenBy(x => x.SortIndex)
                        .ToList();

                    if (_chkOnlyVisible.Checked)
                        items = items.Where(x => x.VisibleInTaskbar).ToList();

                    for (int i = items.Count - 1; i >= 0; i--)
                    {
                        var row = new MonitorItemRow(items[i], true);
                        row.MoveUp += Row_MoveUp; row.MoveDown += Row_MoveDown;
                        controlsToAdd.Add(row);
                    }
                }
                else
                {
                    var items = _workingList.OrderBy(x => x.SortIndex).ToList();
                    var groups = items.GroupBy(x => x.UIGroup);

                    foreach (var g in groups.Reverse())
                    {
                        var block = CreateGroupBlock(g.Key, g.ToList());
                        controlsToAdd.Add(block);
                    }
                }

                panel.Controls.AddRange(controlsToAdd.ToArray());

                // 底部提示文案
                var bottomLabel = new Label
                {
                    Text = LanguageManager.T("Menu.MonitorItemTip"),
                    AutoSize = true,
                    ForeColor = UIColors.TextSub,
                    Font = new Font("Microsoft YaHei UI", 8.5F),
                    Dock = DockStyle.Bottom,
                    Padding = new Padding(0, 25, 20, 10)
                };
                panel.Controls.Add(bottomLabel);
            }
            finally
            {
                panel.ResumeLayout();
            }
        }

        private void UpdateLanguageCacheFromWorkingList()
        {
            if (_workingList == null) return;
            
            LanguageManager.ClearOverrides();
            if (Config.GroupAliases != null)
            {
                foreach (var kv in Config.GroupAliases)
                    LanguageManager.SetOverride(UIUtils.Intern("Groups." + kv.Key), kv.Value);
            }
            
            foreach (var item in _workingList)
            {
                // [Fix] Use MetricLabelResolver to get the best available label (User > InfoService > Dynamic)
                // This ensures that plugin items show their dynamic labels even in the settings list
                string resolvedLabel = MetricLabelResolver.ResolveLabel(item);
                if (!string.IsNullOrEmpty(resolvedLabel))
                    LanguageManager.SetOverride(UIUtils.Intern("Items." + item.Key), resolvedLabel);

                string resolvedShort = MetricLabelResolver.ResolveShortLabel(item);
                if (!string.IsNullOrEmpty(resolvedShort))
                    LanguageManager.SetOverride(UIUtils.Intern("Short." + item.Key), resolvedShort);
            }
        }

        private void SyncUIToWorkingList()
        {
            foreach (Control c in ActiveListPanel.Controls)
            {
                if (c is MonitorItemRow row) row.SyncToConfig();
                else if (c is GroupBlock block)
                {
                    foreach (Control rc in block.RowsPanel.Controls)
                        if (rc is MonitorItemRow r) r.SyncToConfig();
                }
            }
        }

        private void UpdateHeaderLayout()
        {
            int y = UIUtils.S(10); 
            int offset = UIUtils.S(20); 

            _lblCol1.Text = LanguageManager.T("Menu.MonitorItem");
            _lblCol1.Location = new Point(MonitorLayout.X_COL1 + offset, y);

            if (_isTaskbarTab) _lblCol2.Text = LanguageManager.T("Menu.short"); 
            else _lblCol2.Text = LanguageManager.T("Menu.name");  
            _lblCol2.Location = new Point(MonitorLayout.X_COL2 + offset, y);

            _lblColUnit.Text = LanguageManager.T("Menu.Unit");
            _lblColUnit.Location = new Point(MonitorLayout.X_COL_UNIT + offset, y);

            _lblCol3.Text = LanguageManager.T("Menu.showHide"); 
            _lblCol3.Location = new Point(MonitorLayout.X_COL3 + offset, y);

            _lblCol4.Text = LanguageManager.T("Menu.sort");
            _lblCol4.Location = new Point(MonitorLayout.X_COL4 + offset, y);

            // 「换列」列头只在任务栏页出现（主面板没有这一列）
            if (_lblColBreak != null)
            {
                _lblColBreak.Text = LanguageManager.T("Menu.TaskbarBreak");
                _lblColBreak.Location = new Point(MonitorLayout.X_COL_BREAK + offset, y);
                _lblColBreak.Visible = _isTaskbarTab;
            }
        }

        private GroupBlock CreateGroupBlock(string groupKey, List<MonitorItemConfig> items)
        {
            string alias = Config.GroupAliases.ContainsKey(groupKey) ? Config.GroupAliases[groupKey] : "";
            var header = new MonitorGroupHeader(groupKey, alias);
            var rowsPanel = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = UIColors.IsLight ? Color.White : UIColors.CardBg };
            var block = new GroupBlock(header, rowsPanel);

            header.MoveUp += GroupHeader_MoveUp;
            header.MoveDown += GroupHeader_MoveDown;
            header.ToggleGroup += (s, checkState) => 
            {
                foreach(MonitorItemRow row in rowsPanel.Controls) row.SetPanelChecked(checkState);
            };
            header.Tag = block;

            var rows = new List<Control>();
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var row = new MonitorItemRow(items[i], false);
                row.MoveUp += Row_MoveUp; row.MoveDown += Row_MoveDown;
                rows.Add(row);
            }
            rowsPanel.Controls.AddRange(rows.ToArray());
            
            return block;
        }

        private void GroupHeader_MoveUp(object sender, EventArgs e) { if (sender is MonitorGroupHeader h && h.Tag is GroupBlock b) MoveControl(b, -1); }
        private void GroupHeader_MoveDown(object sender, EventArgs e) { if (sender is MonitorGroupHeader h && h.Tag is GroupBlock b) MoveControl(b, 1); }
        private void Row_MoveUp(object sender, EventArgs e) { if (sender is Control r) MoveControl(r, -1); }

        private void Row_MoveDown(object sender, EventArgs e) { if (sender is Control r) MoveControl(r, 1); }
        
        private void MoveControl(Control c, int dir)
        {
            var p = c.Parent as ScrollableControl; if (p == null) return;
            
            // [Fix] 防止 WinForms 自动滚动跳动
            p.SuspendLayout();
            var scroll = p.AutoScrollPosition;
            
            int idx = p.Controls.GetChildIndex(c); 
            int newIdx = idx - dir; 
            if (newIdx >= 0 && newIdx < p.Controls.Count) p.Controls.SetChildIndex(c, newIdx);

            p.AutoScrollPosition = new Point(Math.Abs(scroll.X), Math.Abs(scroll.Y));
            p.ResumeLayout(false);
            p.PerformLayout();
        }

        private void SaveToWorkingList(bool? isFilteredOverride = null)
        {
            if (_workingList == null) return;

            SyncUIToWorkingList();

            if (_isTaskbarTab)
            {
                bool isFiltered = isFilteredOverride ?? _chkOnlyVisible.Checked;

                if (isFiltered)
                {
                    var uiRows = ActiveListPanel.Controls.Cast<Control>().Reverse().OfType<MonitorItemRow>().ToList();
                    var newVisibleList = uiRows.Select(r => r.Config).ToList();
                    
                    var fullList = _workingList.OrderBy(x => x.TaskbarSortIndex).ToList();
                    var oldVisibleList = fullList.Where(x => newVisibleList.Contains(x)).ToList();

                    var lcs = GetLCS(oldVisibleList, newVisibleList);
                    var anchors = new HashSet<MonitorItemConfig>(lcs);

                    var backbone = new List<MonitorItemConfig>();
                    foreach (var item in fullList)
                    {
                        if (!newVisibleList.Contains(item) || anchors.Contains(item))
                        {
                            backbone.Add(item);
                        }
                    }

                    int insertCursor = 0;
                    foreach (var item in newVisibleList)
                    {
                        if (anchors.Contains(item))
                        {
                            int idx = backbone.IndexOf(item);
                            if (idx >= 0) insertCursor = idx + 1;
                        }
                        else
                        {
                            if (insertCursor > backbone.Count) insertCursor = backbone.Count;
                            backbone.Insert(insertCursor, item);
                            insertCursor++;
                        }
                    }

                    for (int i = 0; i < backbone.Count; i++) backbone[i].TaskbarSortIndex = i;
                }
                else
                {
                    var uiRows = ActiveListPanel.Controls.Cast<Control>().Reverse().OfType<MonitorItemRow>().ToList();
                    for(int i=0; i<uiRows.Count; i++) uiRows[i].Config.TaskbarSortIndex = i;
                }
            }
            else
            {
                int idx = 0;
                var blocks = ActiveListPanel.Controls.Cast<Control>().Reverse().OfType<GroupBlock>();
                foreach (var block in blocks)
                {
                    string alias = block.Header.InputAlias.Inner.Text.Trim();
                    string defName = LanguageManager.GetOriginal("Groups." + block.Header.GroupKey);
                    if (!string.IsNullOrEmpty(alias) && alias != defName) 
                        Config.GroupAliases[block.Header.GroupKey] = alias;
                    else 
                        Config.GroupAliases.Remove(block.Header.GroupKey);

                    foreach (MonitorItemRow row in block.RowsPanel.Controls.Cast<Control>().Reverse())
                        row.Config.SortIndex = idx++;
                }
            }
        }

        public override void Save()
        {
            if (!_isLoaded || Config == null || _workingList == null) return;
            
            SaveToWorkingList();
            
            // Delegate logic to SettingsOperations
            SettingsChanger.UpdateMonitorList(Config, _workingList, _chkLinkHorizontal.Checked);
        }

        private List<MonitorItemConfig> GetLCS(List<MonitorItemConfig> list1, List<MonitorItemConfig> list2)
        {
            if (list1.Count == list2.Count && list1.SequenceEqual(list2))
                return new List<MonitorItemConfig>(list1);

            int n = list1.Count; int m = list2.Count;
            if (n == 0 || m == 0) return new List<MonitorItemConfig>();

            int[,] dp = new int[n + 1, m + 1];
            for (int i = 1; i <= n; i++) {
                for (int j = 1; j <= m; j++) {
                    if (list1[i - 1] == list2[j - 1]) dp[i, j] = dp[i - 1, j - 1] + 1;
                    else dp[i, j] = Math.Max(dp[i - 1, j], dp[i, j - 1]);
                }
            }
            var lcs = new List<MonitorItemConfig>();
            int x = n, y = m;
            while (x > 0 && y > 0) {
                if (list1[x - 1] == list2[y - 1]) { lcs.Add(list1[x - 1]); x--; y--; }
                else if (dp[x - 1, y] > dp[x, y - 1]) x--; else y--;
            }
            lcs.Reverse();
            return lcs;
        }

        private class GroupBlock : Panel
        {
            public MonitorGroupHeader Header { get; }
            public Panel RowsPanel { get; }
            public GroupBlock(MonitorGroupHeader header, Panel rowsPanel)
            {
                Header = header; RowsPanel = rowsPanel;
                Dock = DockStyle.Top; AutoSize = true;
                Padding = UIUtils.S(new Padding(0, 0, 0, 20));
                var card = new LiteCard { Dock = DockStyle.Top };
                card.Controls.Add(rowsPanel); card.Controls.Add(header);
                Controls.Add(card);
            }
        }
    }
}
