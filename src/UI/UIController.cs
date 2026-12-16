using LiteMonitor.src.Core;
using LiteMonitor.src.SystemServices.InfoService;
using LiteMonitor.src.SystemServices;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace LiteMonitor
{
    public class UIController : IDisposable
    {
        private readonly Settings _cfg;
        private readonly Form _form;
        private readonly HardwareMonitor _mon;
        private readonly System.Windows.Forms.Timer _timer;

        // [新增] 最近一次真正应用的主题名（用于「跟随系统」时避免重复切换）
        private string _lastAppliedSkin = "";
        // [新增] 系统深浅色采样累计时长（毫秒），每满 2000ms 采样一次
        private int _systemThemePollAcc = 0;

        private UILayout _layout;
        private bool _layoutDirty = true;
        private bool _dragging = false;
        private string _lastLayoutSignature = "";

        // [新增] 每核心 CPU 负载缓存（合成列共享同一份数组）
        private float[]? _cpuCoreLoads = null;

        // 主面板「每核心 CPU 占用」合成项（竖版独占一行）；未启用时为 null
        private MetricItem? _panelCoresItem = null;

        private List<GroupLayoutInfo> _groups = new();
        private List<Column> _hxColsHorizontal = new();
        private List<Column> _hxColsTaskbar = new();
        private HorizontalLayout? _hxLayout;
        private Dictionary<string, DateTime> _overheatStartTimes = new Dictionary<string, DateTime>();
        public MainForm MainForm => (MainForm)_form;
        
        // 辅助判断当前渲染状态是否为横屏 (用于 AppActions 判断是否切换了模式)
        // 只有在 Render 并在横屏分支运行后 _hxLayout 才不为 null
        // 竖屏模式下 ApplyTheme 会将其重置为 null
        public bool IsLayoutHorizontal => _hxLayout != null;

        public List<Column> GetTaskbarColumns() => _hxColsTaskbar;
        public List<GroupLayoutInfo> GetMainGroups() => _groups;

        public UIController(Settings cfg, Form form)
        {
            _cfg = cfg;
            _form = form;
            _mon = new HardwareMonitor(cfg);
            // [渐进刷新] 任一采样通道返回即通知界面局部重绘，不必等其余硬件
            _mon.OnValuesUpdated += OnHardwareValuesUpdated;

            _layout = new UILayout(ThemeManager.Current);

            _timer = new System.Windows.Forms.Timer { Interval = RefreshRate.ForMainPanel(_cfg.RefreshMs) };
            _timer.Tick += (_, __) => Tick();
            _timer.Start();

            // 启动时按当前模式选主题：SkinMode == "follow" 时直接跟随系统深浅色
            ApplyTheme(ThemeManager.ResolveActiveSkin(_cfg));
        }

        public float GetCurrentDpiScale()
        {
            using (Graphics g = _form.CreateGraphics())
            {
                return g.DpiX / 96f;
            }
        }

        public void ApplyTheme(string name, bool retainData = false)
        {
            // 1. 先保留旧主题的引用 (为了稍后释放)
            var oldTheme = ThemeManager.Current;

            // 2. 清理全局画刷缓存 (这不会影响 ThemeManager 的字体了，因为解耦了)
            UIRenderer.ClearCache();
            UIUtils.ClearBrushCache();

            // 3. 加载新主题 (Current 指向新对象，包含全新的字体)
            // 如果主题名相同且要求保留数据，可以考虑跳过 Load，但为了应用 Scale 还是重新 Load 比较稳妥
            // 或者优化：ThemeManager.Load 内部判断是否已加载
            ThemeManager.Load(name);
            var t = ThemeManager.Current;

            // 记录最近真正应用的主题名，「跟随系统」定时采样时用它判断要不要重切
            _lastAppliedSkin = name;

            // 4. 安全释放旧主题的字体
            // 此时 Current 已经是新主题了，Paint 事件只会用新字体，所以释放旧的是安全的
            if (oldTheme != null && oldTheme != t)
            {
                oldTheme.DisposeFonts();
            }

            // ... 后续缩放逻辑保持不变 ...
            float dpiScale = GetCurrentDpiScale();   
            float userScale = (float)_cfg.UIScale;    
            float finalScale = dpiScale * userScale;

            t.Scale(dpiScale, userScale); // Scale 内部现在会自动清理旧缩放字体

            // ... 边距修复逻辑 ...
            if (!_cfg.HorizontalMode)
            {
                t.Layout.Width = (int)(_cfg.PanelWidth * finalScale);
                _form.ClientSize = new Size(t.Layout.Width, _form.ClientSize.Height);
            }

            TaskbarRenderer.ReloadStyle(_cfg);

            _layout = new UILayout(t);
            _hxLayout = null;

            if (!retainData)
            {
                BuildMetrics();
                BuildHorizontalColumns();
            }
            else
            {
                // [Safety Check] Even if retaining data, ensure we have content.
                // This handles cases where we switch modes but data wasn't built for that mode yet.
                if (_groups.Count == 0) BuildMetrics();
                if (_hxColsHorizontal.Count == 0) BuildHorizontalColumns();
            }
            
            _layoutDirty = true;

            _form.BackColor = ThemeManager.ParseColor(t.Color.Background);

            _timer.Interval = RefreshRate.ForMainPanel(_cfg.RefreshMs);
            _form.Invalidate();
            _form.Update();
        }

        public void RebuildLayout()
        {
            BuildMetrics();
            BuildHorizontalColumns(); 
            _layoutDirty = true;
            _form.Invalidate();
            _form.Update();
        }

        public void SetDragging(bool dragging) => _dragging = dragging;

        public void Render(Graphics g)
        {
            var t = ThemeManager.Current;
            _layout ??= new UILayout(t);

            // === 横屏模式 ===
            if (_cfg.HorizontalMode)
            {
                _hxLayout ??= new HorizontalLayout(t, _form.Width, LayoutMode.Horizontal);

                // [通用方案] 动态检测是否需要重新计算布局
                // 移至 Tick() 中低频检查，避免 Render 高频调用
                if (_layoutDirty)
                {
                    int h = _hxLayout.Build(_hxColsHorizontal);
                    // 同样建议横屏模式也使用 ClientSize
                    // _form.Width = ... 
                    // _form.Height = h;
                    _form.ClientSize = new Size(_hxLayout.PanelWidth, h);
                    _layoutDirty = false;
                }
                HorizontalRenderer.Render(g, t, _hxColsHorizontal, _hxLayout.PanelWidth);
                return;
            }

            // === 竖屏模式 ===
            if (_layoutDirty)
            {
                int h = _layout.Build(_groups);
                // [修复2补充] 设置高度时也使用 ClientSize，确保高度精准
                _form.ClientSize = new Size(_form.ClientSize.Width, h);
                _layoutDirty = false;
            }

            // === [关键修改] 获取布局中的看板信息 ===
            // var dashboard = _layout.Dashboard; // 已移除
            // ==========================================

            UIRenderer.Render(g, _groups, t);
        }

        private bool _busy = false;
        private bool _disposed = false;
        // [渐进刷新] 已排队一次局部重绘（0/1），合并同一时刻多个通道完成的通知。
        private int _partialRefreshPending;

        private void Tick()
        {
            if (_dragging || _busy) return;
            _busy = true;

            try
            {
                // [渐进刷新] 只启动后台分通道采样，不等待所有硬件返回；
                // 任一通道完成会回调 OnHardwareValuesUpdated 立即重绘。
                _ = Task.Run(() => { try { _mon.UpdateAllProgressive(); } catch { } });

                ApplyHardwareValues();

                HardwareHistoryLogger.RecordSnapshot(_cfg, key => _mon.Get(key));

                CheckTemperatureAlert();

                // 驱动 DashboardService 更新
                InfoService.Instance.Update();

                // [优化] 在数据更新后检查布局签名 (每秒一次)
                // 只有当充电状态等导致样本变化时，才标记 Dirty
                if (_cfg.HorizontalMode && _hxLayout != null)
                {
                    string currentLayoutSig = _hxLayout.GetLayoutSignature(_hxColsHorizontal);
                    if (currentLayoutSig != _lastLayoutSignature)
                    {
                        _lastLayoutSignature = currentLayoutSig;
                        _layoutDirty = true;
                    }
                }

                // [新增] 跟随系统深浅色：低频（≥2 秒）采样一次注册表，
                // 变化时只在「跟随系统」模式下切主题，且与上次应用的主题不同才动，避免重复应用。
                // 先判模式再采样：固定模式下一个注册表都不用读。
                _systemThemePollAcc += _timer.Interval;
                if (_systemThemePollAcc >= 2000)
                {
                    _systemThemePollAcc = 0;
                    if (ThemeManager.IsFollowSystem(_cfg) && ThemeManager.SystemThemeChanged())
                    {
                        string followSkin = ThemeManager.ResolveActiveSkin(_cfg);
                        if (!string.Equals(followSkin, _lastAppliedSkin, StringComparison.OrdinalIgnoreCase))
                        {
                            // retainData = true：系统深浅色切换时列结构与监控项都不变，
                            // 只换配色与字体，避免整块界面重建造成闪一下
                            ApplyTheme(followSkin, true);
                        }
                    }
                }

                _form.Invalidate();   
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// [渐进刷新] 采样通道完成后的回调（后台线程）：合并排队到 UI 线程，
        /// 立即按当前已就绪的数据重算取值并重绘，不等未响应的硬件。
        /// </summary>
        private void OnHardwareValuesUpdated()
        {
            if (_disposed || _dragging) return;
            if (Interlocked.Exchange(ref _partialRefreshPending, 1) == 1) return;
            try
            {
                if (!_form.IsHandleCreated || _form.IsDisposed)
                {
                    Interlocked.Exchange(ref _partialRefreshPending, 0);
                    return;
                }
                _form.BeginInvoke((Action)(() =>
                {
                    Interlocked.Exchange(ref _partialRefreshPending, 0);
                    if (_disposed || _dragging) return;
                    try
                    {
                        ApplyHardwareValues();
                        _form.Invalidate();
                    }
                    catch { }
                }));
            }
            catch
            {
                Interlocked.Exchange(ref _partialRefreshPending, 0);
            }
        }

        /// <summary>按当前可用的硬件读数刷新竖屏/横屏/任务栏/每核心条带（只碰 UI 线程）。</summary>
        private void ApplyHardwareValues()
        {
            // [新增] 刷新文字型指标（内存/电池文本项）缓存（内部自带节流）
            TextMetrics.Poll(_cfg);

            // ① 更新竖屏 items
                foreach (var g in _groups)
                    foreach (var it in g.Items)
                    {
                        // [新增] 主面板每核心条带：数据由下面的 GetCpuCoreLoads 统一回填，这里跳过硬件取值
                        if (it.Key == CpuCoreBarGeometry.MetricKey) continue;

                        // [新增] 文字型指标（内存提交/虚拟、电池剩余时间/容量）：只取文本，不做动画平滑
                        if (TextMetrics.IsTextMetric(it.Key))
                        {
                            it.TextValue = TextMetrics.GetText(it.Key);
                            it.Value = null;
                        }
                        // [新增] Dashboard 实时更新
                        else if (it.Key.StartsWith("DASH."))
                        {
                             string dashKey = it.Key.Substring(5);
                             string val = InfoService.Instance.GetValue(dashKey);
                             it.TextValue = val;
                        }
                        else
                        {
                            it.Value = _mon.Get(it.Key);
                            it.TickSmooth(_cfg.AnimationSpeed);
                        }
                    }

                // ② 更新横版 / 任务栏 (清理了冗余代码)
                void UpdateCol(Column col)
                {
                    void UpdateItem(MetricItem it) 
                    {
                        if (it == null) return;

                        // [新增] 每核心条带列的数据由 Tick 统一刷新，这里跳过硬件取值
                        if (it.Key == CpuCoreBarGeometry.MetricKey) return;
                        
                        // [新增] 文字型指标（内存提交/虚拟、电池剩余时间/容量）：只取文本，不做动画平滑
                        if (TextMetrics.IsTextMetric(it.Key))
                        {
                            it.TextValue = TextMetrics.GetText(it.Key);
                            it.Value = null;
                        }
                        // [新增] Dashboard 实时更新 (横版/任务栏)
                        else if (it.Key.StartsWith("DASH."))
                        {
                             string dashKey = it.Key.Substring(5);
                             string val = InfoService.Instance.GetValue(dashKey);
                             it.TextValue = val;
                        }
                        else 
                        {
                            it.Value = _mon.Get(it.Key);
                            it.TickSmooth(_cfg.AnimationSpeed);
                        }
                    }
                    UpdateItem(col.Top);
                    UpdateItem(col.Bottom);
                }
                
                foreach (var col in _hxColsHorizontal) UpdateCol(col);
                foreach (var col in _hxColsTaskbar) UpdateCol(col);

                // [新增] 刷新每核心占用数据，并同步给任务栏合成列
                // 硬件重载瞬间可能拿不到数据，此时保留上一帧的有效值，避免条带闪空
                var coreLoads = _mon.GetCpuCoreLoads();
                if (coreLoads != null && coreLoads.Length > 0) _cpuCoreLoads = coreLoads;

                foreach (var col in _hxColsTaskbar)
                {
                    if (col.Top != null && col.Top.Key == CpuCoreBarGeometry.MetricKey)
                        col.Top.CoreLoads = _cpuCoreLoads;
                }

                // [新增] 主面板条带（如果启用了）同样回填，竖版布局每帧按 MetricItem.CoreLoads 绘制
                if (_panelCoresItem != null) _panelCoresItem.CoreLoads = _cpuCoreLoads;
        }

        private void BuildMetrics()
        {
            _groups = new List<GroupLayoutInfo>();

            var activeItems = _cfg.MonitorItems
                .Where(x => x.VisibleInPanel)
                // ★★★ 终极排序逻辑 ★★★
                // 1. 先按 Group 分组，解决 "分裂问题" (物理聚类)
                .GroupBy(x => x.UIGroup)
                // 2. 组间排序：使用组内最小的 SortIndex 决定组的位置 (保留用户的整体排序意图)
                .OrderBy(g => g.Min(x => x.SortIndex))
                // 3. 组内排序并展平：组内按 SortIndex 排列
                .SelectMany(g => g.OrderBy(x => x.SortIndex))
                .ToList();

            if (activeItems.Count == 0) return;

            string currentGroupKey = "";
            List<MetricItem> currentGroupList = new List<MetricItem>();

            foreach (var cfgItem in activeItems)
            {
                string groupKey = cfgItem.UIGroup;

                if (groupKey != currentGroupKey && currentGroupList.Count > 0)
                {
                    var gr = new GroupLayoutInfo(currentGroupKey, currentGroupList);
                    string gName = LanguageManager.T(UIUtils.Intern("Groups." + currentGroupKey));
                    if (_cfg.GroupAliases.ContainsKey(currentGroupKey)) gName = _cfg.GroupAliases[currentGroupKey];
                    
                    gr.Label = gName;
                    _groups.Add(gr);
                    currentGroupList = new List<MetricItem>();
                }

                currentGroupKey = groupKey;

                string label = LanguageManager.T(UIUtils.Intern("Items." + cfgItem.Key));
                var item = new MetricItem 
                { 
                    Key = cfgItem.Key, 
                    BoundConfig = cfgItem 
                };
                
                // [修复] 初始化默认 Label (作为 Fallback)
                // 如果 BoundConfig.UserLabel 有值，Getter 会优先返回它
                item.Label = label;

                string defShort = LanguageManager.T(UIUtils.Intern("Short." + cfgItem.Key));
                item.ShortLabel = defShort;

                
                // [新增] 文字型指标（内存提交/虚拟、电池剩余时间/容量）：文本直出，不读硬件值
                if (TextMetrics.IsTextMetric(cfgItem.Key))
                {
                    item.TextValue = TextMetrics.GetText(cfgItem.Key);
                    item.Value = null;
                }
                // ★★★ [新增] Dashboard 数据源绑定 ★★★
                else if (cfgItem.Key.StartsWith("DASH."))
                {
                     string dashKey = cfgItem.Key.Substring(5); // DASH.HOST -> HOST
                     
                     // 直接从服务获取值，不再依赖 WidgetItem 对象
                     string val = InfoService.Instance.GetValue(dashKey);
                     item.TextValue = val;
                     item.Value = null; // Dashboard 项没有数值，只有文本
                }
                else
                {
                    float? val = _mon.Get(item.Key);
                    item.Value = val;
                    if (val.HasValue) item.DisplayValue = val.Value;
                }

                currentGroupList.Add(item);
            }

            if (currentGroupList.Count > 0)
            {
                var gr = new GroupLayoutInfo(currentGroupKey, currentGroupList);
                string gName = LanguageManager.T(UIUtils.Intern("Groups." + currentGroupKey));
                 if (_cfg.GroupAliases.ContainsKey(currentGroupKey)) gName = _cfg.GroupAliases[currentGroupKey];
                
                gr.Label = gName;
                _groups.Add(gr);
            }

            // [新增] 主面板每核心条带：作为合成项插进 CPU 组（插在 CPU 占用项之后），不写回 MonitorItems。
            // 必须在分组构建完成后再做，避免它被 GroupBy/SortIndex 当成普通监控项参与排序。
            InsertPanelCpuCoresItem();
        }

        /// <summary>
        /// 在竖版主面板的 CPU 组里插入「每核心占用」合成项：独占一行，位置紧随 CPU 占用项。
        /// 由 Settings.PanelShowCpuCores 控制；关闭时 _panelCoresItem 置空，布局与绘制都不受影响。
        /// 该合成项只存在于内存，不写回 settings.json。
        /// </summary>
        private void InsertPanelCpuCoresItem()
        {
            _panelCoresItem = null;
            if (!_cfg.PanelShowCpuCores) return;
            if (_groups == null || _groups.Count == 0) return;

            GroupLayoutInfo? cpuGroup = null;
            foreach (var g in _groups)
            {
                if (string.Equals(g.GroupName, "CPU", StringComparison.OrdinalIgnoreCase))
                {
                    cpuGroup = g;
                    break;
                }
            }
            if (cpuGroup == null || cpuGroup.Items.Count == 0) return;

            var item = new MetricItem
            {
                Key = CpuCoreBarGeometry.MetricKey,
                Label = " ",        // 合成行不显示标签
                ShortLabel = " ",
                CoreLoads = _cpuCoreLoads
            };

            int anchor = cpuGroup.Items.FindIndex(x => x.Key == CpuCoreBarGeometry.AnchorKey);
            if (anchor < 0) anchor = 0;
            cpuGroup.Items.Insert(anchor + 1, item);
            _panelCoresItem = item;
        }

        private void BuildHorizontalColumns()
        {
            _hxColsHorizontal = BuildColumnsCore(forTaskbar: false);
            _hxColsTaskbar = BuildColumnsCore(forTaskbar: true);

            // [新增] 任务栏每核心占用条带：作为合成列插入，不写回 MonitorItems
            InsertCpuCoresColumn(_hxColsTaskbar);
        }

        /// <summary>
        /// 在任务栏列中插入「每核心占用」合成列：插在 CPU 占用列之前，使条带紧贴 CPU 位于面板最左。
        /// 找不到 CPU 占用列时放最前（索引 0）。定位规则在 CpuCoreBarGeometry.ResolveInsertIndex，
        /// 该列只存在于内存，不影响 settings.json 的监控项列表。
        /// </summary>
        private void InsertCpuCoresColumn(List<Column> cols)
        {
            if (!_cfg.TaskbarShowCpuCores) return;

            var item = new MetricItem
            {
                Key = CpuCoreBarGeometry.MetricKey,
                ShortLabel = " ",   // 隐藏标签，与 IP 等文本项一致的约定
                CoreLoads = _cpuCoreLoads
            };

            var topKeys = new List<string?>(cols.Count);
            var bottomKeys = new List<string?>(cols.Count);
            foreach (var col in cols)
            {
                topKeys.Add(col.Top?.Key);
                bottomKeys.Add(col.Bottom?.Key);
            }

            int insertAt = CpuCoreBarGeometry.ResolveInsertIndex(topKeys, bottomKeys);
            cols.Insert(insertAt, new Column { Top = item });
        }

        private List<Column> BuildColumnsCore(bool forTaskbar)
        {
            var cols = new List<Column>();

            // 1. 筛选
            // [多设备] 额外设备项（GPU2.* / NET2.* / DISK2.*）只在主面板与网页端显示，
            // 任务栏一律排除：默认 VisibleInTaskbar=false 已能挡住，这里再兜一层，
            // 避免用户在设置页误勾后任务栏被多台设备撑爆。
            var query = _cfg.MonitorItems
                .Where(x => forTaskbar ? (x.VisibleInTaskbar && !MultiDeviceKeys.IsMultiDeviceKey(x.Key))
                                       : x.VisibleInPanel);

            // 2. 排序 (优化：先按组聚类，防止新插件跑到末尾)
            bool useTaskbarSort = forTaskbar || _cfg.HorizontalFollowsTaskbar;
            List<MonitorItemConfig> items;

            if (useTaskbarSort)
            {
                // [Taskbar Mode] Allow cross-group sorting (Flat Sort)
                // 用户要求：任务栏排序不受分组约束，可以跨组混排
                items = query
                    .OrderBy(item => item.TaskbarSortIndex)
                    .ToList();
            }
            else
            {
                // [Panel Mode] Enforce grouping (Grouped Sort)
                // 面板模式默认保持分组聚合的视觉习惯
                items = query
                    .GroupBy(x => x.UIGroup)
                    .OrderBy(g => g.Min(item => item.SortIndex))
                    .SelectMany(g => g.OrderBy(item => item.SortIndex))
                    .ToList();
            }

            bool singleLine = (forTaskbar && _cfg.TaskbarSingleLine) || 
                              (!forTaskbar && _cfg.HorizontalMode && _cfg.HorizontalSingleLine);
            int step = singleLine ? 1 : 2;

            if (!singleLine && forTaskbar)
            {
                // [新增] 任务栏双行：允许用户用「换列」标记在两列之间插入空位。
                // 分列规则统一在 TaskbarPairing 里，设置页的分组横线用的是同一套结果。
                var keys = new List<string>(items.Count);
                var breaks = new List<bool>(items.Count);
                foreach (var it in items)
                {
                    keys.Add(it.Key);
                    breaks.Add(it.TaskbarBreakAfter);
                }

                var colIndexOf = TaskbarPairing.BuildColumnIndex(keys, breaks);
                var halfTop = TaskbarPairing.BuildHalfTopFlags(colIndexOf, breaks);

                Column? cur = null;
                for (int i = 0; i < items.Count; i++)
                {
                    if (cur == null || colIndexOf[i] != colIndexOf[i - 1])
                    {
                        cur = new Column();
                        cols.Add(cur);
                    }

                    if (cur.Top == null)
                    {
                        cur.Top = CreateMetric(items[i]);
                        // 被「换列」强制结束的单列：保持上排对齐，下排自行留空。
                        if (halfTop[i]) cur.TopAlignTop = true;
                    }
                    else if (cur.Bottom == null)
                    {
                        cur.Bottom = CreateMetric(items[i]);
                    }
                }

                return cols;
            }

            for (int i = 0; i < items.Count; i += step)
            {
                var col = new Column();
                col.Top = CreateMetric(items[i]);

                if (!singleLine && i + 1 < items.Count)
                {
                    col.Bottom = CreateMetric(items[i + 1]);
                }
                cols.Add(col);
            }

            return cols;
        }

        private MetricItem CreateMetric(MonitorItemConfig cfg)
        {
            var item = new MetricItem 
            { 
                Key = cfg.Key,
                BoundConfig = cfg // [核心修复] 绑定 Config
            };
            
            // Standard initialization
            // 优先使用用户自定义的 Label/ShortLabel
            // 如果用户未定义 (null/empty)，则使用语言包中的默认值
            // 如果用户定义了 " " (空格)，则保留空格 (意味着隐藏标签)
            
            string defLabel = LanguageManager.T(UIUtils.Intern("Items." + cfg.Key));
            item.Label = defLabel; // 设为默认值，BoundConfig 会负责处理覆盖

            string defShort = LanguageManager.T(UIUtils.Intern("Short." + cfg.Key));
            item.ShortLabel = defShort;


            // [新增] 文字型指标（内存提交/虚拟、电池剩余时间/容量）：文本直出，不读硬件值
            if (TextMetrics.IsTextMetric(cfg.Key))
            {
                item.TextValue = TextMetrics.GetText(cfg.Key);
                item.Value = null;
            }
            // [新增] Dashboard 数据源绑定
            else if (cfg.Key.StartsWith("DASH."))
            {
                 string dashKey = cfg.Key.Substring(5);
                 // 立即尝试获取一次，如果是 Loading 且 NetworkManager 有缓存，则直接更新
                 // 避免异步等待导致的 "?"
                 if (dashKey == "IP")
                 {
                      string cachedIP = HardwareMonitor.Instance?.GetNetworkIP();
                      if (!string.IsNullOrEmpty(cachedIP) && cachedIP != "?")
                      {
                           InfoService.Instance.InjectIP(cachedIP);
                      }
                 }
                 
                 string val = InfoService.Instance.GetValue(dashKey);   
                 item.TextValue = val;
                 item.Value = null;
            }
            else
            {
                InitMetricValue(item);
            }
            
            return item;
        }

        private void InitMetricValue(MetricItem? item)
        {
            if (item == null) return;
            float? val = _mon.Get(item.Key);
            item.Value = val;
            if (val.HasValue) item.DisplayValue = val.Value;
        }
        
        private void CheckTemperatureAlert()
        {
            if (!_cfg.AlertTempEnabled) 
            {
                _overheatStartTimes.Clear();
                return;
            }

            if ((DateTime.Now - _cfg.LastAlertTime).TotalMinutes < 3) return;

            int globalThreshold = _cfg.AlertTempThreshold; 
            int diskThreshold = Math.Min(globalThreshold - 20, 60); 

            List<string> alertLines = new List<string>();
            string alertTitle = LanguageManager.T("Menu.AlertTemp"); 

            void Check(string key, float? val, int threshold, string label, string msgSuffix = "")
            {
                if (val.HasValue && val.Value >= threshold)
                {
                    if (!_overheatStartTimes.ContainsKey(key))
                        _overheatStartTimes[key] = DateTime.Now;
                    
                    if ((DateTime.Now - _overheatStartTimes[key]).TotalSeconds >= 5)
                    {
                        alertLines.Add($"{label} {alertTitle}: 🔥{val:F0}°C{msgSuffix}");
                    }
                }
                else
                {
                    if (_overheatStartTimes.ContainsKey(key))
                        _overheatStartTimes.Remove(key);
                }
            }

            Check("CPU.Temp", _mon.Get("CPU.Temp"), globalThreshold, LanguageManager.T("Short.CPU.Temp"));
            Check("GPU.Temp", _mon.Get("GPU.Temp"), globalThreshold, LanguageManager.T("Short.GPU.Temp"));
            Check("MOBO.Temp", _mon.Get("MOBO.Temp"), globalThreshold, LanguageManager.T("Short.MOBO.Temp"));
            Check("DISK.Temp", _mon.Get("DISK.Temp"), diskThreshold, LanguageManager.T("Short.DISK.Temp"), $" (>{diskThreshold}°C)");

            if (alertLines.Count > 0)
            {
                string thresholdText = (alertLines.Count == 1 && alertLines[0].StartsWith("DISK")) 
                    ? $"(>{diskThreshold}°C)" 
                    : $"(>{globalThreshold}°C)";

                alertTitle += $" {thresholdText}";
                string bodyText = string.Join("\n", alertLines);
                
                ((MainForm)_form).ShowNotification(alertTitle, bodyText, ToolTipIcon.Warning);
                _cfg.LastAlertTime = DateTime.Now;
            }
        }
        public void Dispose()
        {
            _disposed = true;
            _mon.OnValuesUpdated -= OnHardwareValuesUpdated;
            _timer.Stop();
            _timer.Dispose();
            _mon.Dispose();
        }
    }
}
