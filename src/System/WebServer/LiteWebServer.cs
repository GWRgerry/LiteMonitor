using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json; // [Fix] Added missing using
using System.Buffers; // [Optimization] Use ArrayPool
using LiteMonitor.src.Core;
using LiteMonitor.src.SystemServices;
using LiteMonitor.src.SystemServices.InfoService;
using System.Diagnostics;

namespace LiteMonitor.src.WebServer
{
    public class LiteWebServer : IDisposable
    {
        private TcpListener? _listener;
        private volatile bool _isRunning = false;
        private int _currentRunningPort = -1;

        public string CurrentPassword { get;set; }

        private readonly Settings _cfg;

        // 上一帧有效的每核心负载。硬件重载/枚举期间 GetCpuCoreLoads 会短暂返回 null，
        // 桌面端用的是 UIController._cpuCoreLoads 缓存，网页端保持同一口径：
        // 只在拿到有效数据时替换，暂时取不到就沿用上一帧，避免条带闪烁（也不影响 items 的既有行为）。
        private float[]? _lastCoreLoads;
        
        // [Refactor] Decoupled WebSocket Logic
        private readonly WebSessionManager _sessionManager;
        
        public static LiteWebServer? Instance { get; private set; }

        public bool IsRunning => _isRunning;
        public int CurrentRunningPort => _isRunning ? _currentRunningPort : -1;

        public LiteWebServer(Settings cfg)
        {
            _cfg = cfg;
            Instance = this;
            // Initialize WebSocket Manager with the data provider delegate
            _sessionManager = new WebSessionManager(WriteSnapshotJson);
        }

        public bool Start(out string errorMsg)
        {
            errorMsg = "";
            if (_isRunning) return true;
            if (!_cfg.WebServerEnabled) return true;

            try
            {
                int port = _cfg.WebServerPort;

                try
                {
                    // [Fix] 优先尝试绑定 IPv6Any 并开启 DualMode，以同时支持 IPv4 和 IPv6
                    _listener = new TcpListener(IPAddress.IPv6Any, port);
                    _listener.Server.DualMode = true;
                    _listener.Start();
                }
                catch (Exception)
                {
                    // 如果系统不支持 IPv6，回退到 IPv4
                    _listener = new TcpListener(IPAddress.Any, port);
                    _listener.Start();
                }

                _isRunning = true;
                _currentRunningPort = port;
                CurrentPassword = _cfg.WebServerPassword;

                // 1. 启动监听连接的循环
                Task.Run(ListenLoop);
                
                // 2. 启动 WebSocket 管理器 (广播循环在内部)
                _sessionManager.Start();
                
                return true;
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
                Debug.WriteLine("WebServer Start Error: " + ex.Message);
                return false;
            }
        }

        public void Stop()
        {
            _isRunning = false;
            _currentRunningPort = -1;
            try { _listener?.Stop(); } catch { }
            
            // 停止 WebSocket 管理器
            _sessionManager.Stop();
        }

        public void Dispose()
        {
            Stop();
        }

        private async Task ListenLoop()
        {
            while (_isRunning && _listener != null)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    // [Refactor] All connection handling logic moved to WebSessionManager (now serving as unified ConnectionManager)
                    _ = _sessionManager.HandleClientAsync(client);
                }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { Debug.WriteLine(ex.Message); }
            }
        }

        private void WriteSnapshotJson(Utf8JsonWriter writer)
        {
            var hw = HardwareMonitor.Instance;
            if (hw == null)
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
                return;
            }

            // ★★★ 修复：创建列表副本并加锁，防止遍历时 UI 线程修改集合导致崩溃 ★★★
            List<MonitorItemConfig> itemsCopy;
            Dictionary<string, int> groupIndices = new Dictionary<string, int>();
            
            lock (_cfg.MonitorItems)
            {
                // ★★★ 修复：复用主界面 (Panel模式) 的排序逻辑 ★★★
                itemsCopy = _cfg.MonitorItems
                    .GroupBy(x => x.UIGroup)
                    .OrderBy(g => g.Min(x => x.SortIndex))
                    .SelectMany(g => g.OrderBy(x => x.SortIndex))
                    .ToList();

                // 预计算组顺序索引 (基于排序后的列表)
                int gIdx = 0;
                foreach(var item in itemsCopy)
                {
                    if (!groupIndices.ContainsKey(item.UIGroup))
                    {
                        groupIndices[item.UIGroup] = gIdx++;
                    }
                }
            }

            string localIp = hw.GetNetworkIP() ?? "127.0.0.1";

            writer.WriteStartObject();

            // "sys" object
            writer.WriteStartObject("sys");
            writer.WriteString("ip", localIp);
            writer.WriteNumber("port", _currentRunningPort);
            writer.WriteString("uptime", (DateTime.Now - Process.GetCurrentProcess().StartTime).ToString(@"hh\:mm\:ss"));

            // 桌面端当前主题的调色板：网页勾了「跟随主程序主题」时用它覆盖 CSS 变量。
            // 只在需要时下发，未开启时不增加任何体积；颜色串全部经 WebThemePalette 正规化成 #rrggbb。
            WebUiConfig? uiCfg = _cfg.WebUi;
            if (uiCfg != null && (uiCfg.FollowDesktopTheme
                || string.Equals(uiCfg.Theme, "auto", StringComparison.OrdinalIgnoreCase)))
            {
                var palette = WebThemePalette.Build(ThemeManager.Current);
                writer.WriteStartObject("theme");
                writer.WriteString("bg", palette.Bg);
                writer.WriteString("card", palette.Card);
                writer.WriteString("border", palette.Border);
                writer.WriteString("textMain", palette.TextMain);
                writer.WriteString("textSub", palette.TextSub);
                writer.WriteString("accent", palette.Accent);
                writer.WriteString("warn", palette.Warn);
                writer.WriteString("crit", palette.Crit);
                writer.WriteBoolean("light", palette.IsLight);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();

            // "cpuCores"：每核心 CPU 占用条带数据（K = 核心数）。
            // 只在设置开启时输出；前端据此渲染迷你条带，关闭时连字段都不出现（旧前端也能正常工作）。
            // 配色与桌面端同源：同一个 CpuCoreGradient，前端按百分比在色带上取色。
            bool showCores = _cfg.WebShowCpuCores;
            float[]? coreLoads = showCores ? hw.GetCpuCoreLoads() : null;
            // 暂时取不到（硬件重载中）就沿用上一帧，避免条带每两帧闪一次；关闭开关时立刻停用
            if (!showCores) _lastCoreLoads = null;
            else if (coreLoads != null && coreLoads.Length > 0) _lastCoreLoads = coreLoads;
            else coreLoads = _lastCoreLoads;
            if (showCores && coreLoads != null && coreLoads.Length > 0)
            {
                writer.WriteStartObject("cpuCores");
                writer.WriteStartArray("loads");
                foreach (var v in coreLoads) writer.WriteNumberValue(Math.Round(Math.Min(100f, Math.Max(0f, v)), 2));
                writer.WriteEndArray();

                // 渐变开关与色点：与 CpuCoreBarPainter 用的是同一份设置，前端不再自写配色
                writer.WriteBoolean("grad", _cfg.CpuCoreGradientEnabled);
                writer.WriteStartArray("stops");
                var stops = CpuCoreGradient.Normalize(_cfg.CpuCoreGradientStops);
                foreach (var s in stops)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("p", Math.Round(s.Position, 2));
                    writer.WriteString("c", s.Hex);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            else if (showCores)
            {
                // 硬件还没采到数据：给空数组，前端保持占位不闪字
                writer.WriteStartObject("cpuCores");
                writer.WriteStartArray("loads");
                writer.WriteEndArray();
                writer.WriteBoolean("grad", _cfg.CpuCoreGradientEnabled);
                writer.WriteStartArray("stops");
                foreach (var s in CpuCoreGradient.Normalize(_cfg.CpuCoreGradientStops))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("p", Math.Round(s.Position, 2));
                    writer.WriteString("c", s.Hex);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            // "items" array
            writer.WriteStartArray("items");

            foreach (var item in itemsCopy)
            {
                string displayName;
                // [Fix] WebUI should also use MetricLabelResolver to show dynamic names
                string resolved = MetricLabelResolver.ResolveLabel(item);
                if (!string.IsNullOrEmpty(resolved))
                {
                    displayName = resolved;
                }
                else if (item.Key == "BAT.Remain" && !string.IsNullOrEmpty(TextMetrics.GetRemainLabelText()))
                {
                    // [新增] 剩余时间标题随供电状态变化，与桌面端保持一致
                    displayName = TextMetrics.GetRemainLabelText();
                }
                else
                {
                    // [Optimization] Use cached keys from MonitorItemConfig
                    string itemsKey = !string.IsNullOrEmpty(item.CachedItemsKey) ? item.CachedItemsKey : UIUtils.Intern("Items." + item.Key);
                    displayName = LanguageManager.T(itemsKey);
                    // 如果翻译失败 (fallback to key suffix)
                    if (displayName.StartsWith("Items.")) displayName = displayName.Split('.')[1];
                }
                
                string groupId = item.UIGroup.ToUpper();
                // [Optimization] Use cached keys
                string groupsKey = !string.IsNullOrEmpty(item.CachedGroupsKey) ? item.CachedGroupsKey : UIUtils.Intern("Groups." + item.UIGroup);
                string groupDisplay = LanguageManager.T(groupsKey);

                string valStr = "";
                string unit = "";
                double pct = 0;
                int status = 0;
                bool isPrimary = false;
                // 是否为本行输出进度条。-1 表示不画条（网页端不会创建进度条元素）。
                bool hasBar = false;

                if (item.Key.StartsWith("DASH."))
                {
                    // 特殊处理 DASH.HOST 等纯信息项 (以及插件项)
                    string dashKey = item.Key.Substring(5);
                    valStr = InfoService.Instance.GetValue(dashKey);
                    
                    // ★★★ 修复：读取插件写入的颜色状态 (.Color) ★★★
                    // [Optimization] Use cached Dash keys
                    string colorKey = !string.IsNullOrEmpty(item.CachedDashColorKey) ? item.CachedDashColorKey : dashKey + ".Color";
                    string colorStr = InfoService.Instance.GetValue(colorKey);
                    if (int.TryParse(colorStr, out int cVal)) status = cVal;

                    // 读取插件写入的单位 (.Unit)
                    string unitKey = !string.IsNullOrEmpty(item.CachedDashUnitKey) ? item.CachedDashUnitKey : dashKey + ".Unit";
                    string unitStr = InfoService.Instance.GetValue(unitKey);
                    if (!string.IsNullOrEmpty(unitStr)) unit = unitStr;

                    // DASH 插件项只提供文本与颜色，没有比例语义 -> 不画进度条
                    hasBar = false;
                    pct = -1.0;
                }
                else if (TextMetrics.IsTextMetric(item.Key))
                {
                    // 纯文本型指标（虚拟内存/已提交、电池剩余时间/容量）：直接输出 TextMetrics 的完整文本，
                    // 没有百分比与阈值语义，不能在下面按时跳过（它们的 Value 恒为 null）。
                    // 进度条：只有「已用 / 总量」真有比例的（内存两项）才给 pct，其余用 -1 表示不画条，
                    // 与桌面端 BarVisibility 的判定完全一致。
                    valStr = TextMetrics.GetText(item.Key);
                    unit = "";
                    status = 0;

                    var usage = TextMetrics.GetUsageRatio(item.Key);
                    hasBar = usage.HasValue;
                    pct = hasBar ? Math.Min(100.0, Math.Max(0.0, usage!.Value * 100.0)) : -1.0;
                }
                else
                {
                    // 硬件监控项
                    float? val = hw.Get(item.Key);

                    // [Fix] 恢复过滤逻辑：跳过没有数据的监控项（如台式机的电池），以符合业务屏蔽需求
                    // 布局顺序问题已由 CSS order (gidx) 机制解决，即使数据晚到也会插入正确位置
                    if (!val.HasValue) continue;

                    if (val.HasValue)
                    {
                        // [Refactor] 使用 MetricUtils 统一格式化逻辑，确保与桌面端完全一致 (包括单位换算、颜色阈值、内存显示模式)
                        valStr = MetricUtils.GetValueStr(item.Key, val.Value, false, item.UnitPanel); // false = Panel Context (Standard)
                        string calculatedUnit = MetricUtils.GetUnitStr(item.Key, val.Value, MetricUtils.UnitContext.Panel);
                        unit = MetricUtils.GetDisplayUnit(item.Key, calculatedUnit, item.UnitPanel);
                        
                        // GetProgressValue 返回 0.0-1.0，Web端通常需要 0-100。
                        // 只有 BarVisibility 判定该画条的指标才给百分比；其余（流量/数据量）用 -1，
                        // 网页按 -1 不创建进度条元素，规则与桌面端一致。
                        hasBar = BarVisibility.ShouldDrawBar(item.Key);
                        pct = hasBar ? MetricUtils.GetProgressValue(item.Key, val.Value) * 100.0 : -1.0;
                        
                        // 状态判断 (0=Safe, 1=Warn, 2=Crit)
                        status = MetricUtils.GetState(item.Key, val.Value);
                    }
                
                    // Primary Logic
                    if (item.Key == "BAT.Percent") isPrimary = true;
                    else if (item.Key == "CPU.Load") isPrimary = true;
                    else if (item.Key == "MEM.Load") isPrimary = true;
                    else if (item.Key == "GPU.Core.Load" || item.Key == "GPU.Load") isPrimary = true;
                    // 多显卡：GPU2.Load / GPU2.Core.Load … 也是各卡的主指标（状态色取它）
                    else if (MultiDeviceKeys.TryParseMultiDeviceKey(item.Key, out string devCategory, out _) &&
                             devCategory == "GPU" && item.Key.EndsWith(".Load", StringComparison.Ordinal)) isPrimary = true;
                    else isPrimary = false;
                }

                if (string.IsNullOrEmpty(valStr)) valStr = "--";
                
                writer.WriteStartObject();
                writer.WriteString("k", item.Key);
                writer.WriteString("n", displayName);
                writer.WriteString("gid", groupId);
                writer.WriteString("gn", groupDisplay);
                // ★★★ 新增：发送组顺序索引，供前端 CSS order 使用 ★★★
                writer.WriteNumber("gidx", groupIndices.TryGetValue(item.UIGroup, out int idx) ? idx : 999);
                writer.WriteString("v", valStr);
                writer.WriteString("u", unit);
                writer.WriteNumber("pct", pct);
                // hasBar=false 时前端不创建进度条元素；保留 pct 字段兼容旧模板
                writer.WriteBoolean("bar", hasBar);
                writer.WriteNumber("sts", status);
                // 该项实际生效的自定义三色（hex）。空串 = 前端用现有 CSS 变量（--c-0/1/2）。
                // 三项都由服务端的 MetricUtils.ResolveColor 决定，与桌面端同源，
                // 保证「主面板 / 任务栏 / 网页端」三端配色一致；字符串很短，逐项重复输出可接受。
                var (colNormal, colWarn, colCrit) = MetricUtils.ResolveColor(item.Key);
                writer.WriteString("cn", colNormal);
                writer.WriteString("cw", colWarn);
                writer.WriteString("cc", colCrit);
                writer.WriteBoolean("primary", isPrimary);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }
}
