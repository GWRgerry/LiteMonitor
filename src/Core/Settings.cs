using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Drawing;
using System.Text.Json.Serialization;
using LiteMonitor.src.Core;
using LiteMonitor.src.Plugins;
namespace LiteMonitor
{
    public class Settings
    {
        // ====== 基础设置 ======
        public string Skin { get; set; } = "DarkFlat_Classic";

        // ====== 主题跟随系统（上游 #667 第 3 条）======
        // SkinMode = "fixed"：始终用 Skin（旧行为，默认，老配置不变）。
        // SkinMode = "follow"：按 Windows 深/浅色在 SkinDark / SkinLight 之间自动切换（读注册表 SystemUsesLightTheme）。
        // 实际生效的主题名请用 ThemeManager.ResolveActiveSkin(cfg)，不要直接读 Skin。
        public string SkinMode { get; set; } = "fixed";
        public string SkinDark { get; set; } = "DarkFlat_Classic";
        public string SkinLight { get; set; } = "LightPure_Elegant";

        // ====== 设置页 / 菜单跟随主程序主题（上游 #667 第 1 条）======
        // true（默认）：设置页、托盘菜单、右键菜单、各子窗口的配色跟随当前主题（深色主题就深色 UI）。
        // false：保持旧版固定浅色界面，供不习惯深色设置页的用户回退。
        public bool UiFollowTheme { get; set; } = true;
        public bool TopMost { get; set; } = true;
        public bool AutoStart { get; set; } = false;
        public int RefreshMs { get; set; } = 1000;
        public double AnimationSpeed { get; set; } = 0.35;
        public Point Position { get; set; } = new Point(-1, -1);

        // ====== 界面与行为 ======
        public bool AutoCheckUpdate { get; set; } = true; // ★★★ [新增] 自动检查更新 ★★★
        public bool HorizontalMode { get; set; } = false;
        public double Opacity { get; set; } = 0.85;
        public string Language { get; set; } = "";
        public bool ClickThrough { get; set; } = false;
        public bool AutoHide { get; set; } = true;
        public bool ClampToScreen { get; set; } = true;
        public int PanelWidth { get; set; } = 240;
        public double UIScale { get; set; } = 1.0;

        // ====== 硬件相关 ======
        public string PreferredNetwork { get; set; } = "";
        public string LastAutoNetwork { get; set; } = "";
        public string PreferredDisk { get; set; } = "";
        public string LastAutoDisk { get; set; } = "";
        public string PreferredGpu { get; set; } = "";
        
        // ★★★ [新增] 首选风扇 ★★★
        public string PreferredCpuFan { get; set; } = "";
        public string PreferredCpuPump { get; set; } = ""; // 保存用户选的水冷接口
        public string PreferredCaseFan { get; set; } = "";
        public string PreferredMoboTemp { get; set; } = "";
        
        // 主窗体所在的屏幕设备名 (用于记忆上次位置)
        public string ScreenDevice { get; set; } = "";

        // ====== 任务栏 ======
        public bool ShowTaskbar { get; set; } = true;
        // ★★★ 新增：横条模式是否跟随任务栏布局？ ★★★
        public bool HorizontalFollowsTaskbar { get; set; } = false;
        public bool HideMainForm { get; set; } = false;
        public bool HideTrayIcon { get; set; } = false;
        // 任务栏面板显示位置：false = 右侧（贴托盘左边，任务图标保持左对齐），true = 左侧（挤占式，任务图标整体右移）。
        // 默认右侧：与历史版本的实际观感一致（历史版本无论设置值如何都贴在托盘左边），左侧作为可选能力保留。
        public bool TaskbarAlignLeft { get; set; } = false;
        // 显示位置的默认值由「左侧」改为「右侧」后的一次性迁移标记，
        // 置位后用户主动选择的「左侧」才会被尊重（见 TaskbarAlignMigration）。
        public bool TaskbarAlignLeftMigrated { get; set; } = false;
        
        // ★★★ 任务栏：预设模式选择 (1=Bold/Big, 0=Regular/Small) ★★★
        // Default = -1 用于检测老用户迁移
        public int TaskbarPresetStyle { get; set; } = -1;

        // ★★★ 任务栏：自定义布局参数 ★★★
        // 开启后，将忽略预设的"粗体/细体"逻辑，强制使用以下参数
        public bool TaskbarCustomLayout { get; set; } = false; 

        public string TaskbarFontFamily { get; set; } = DEFAULT_TB_FONT;
        public float TaskbarFontSize { get; set; } = DEFAULT_TB_SIZE_BOLD;
        public bool TaskbarFontBold { get; set; } = true;
        
        // 间距配置 (单位: px, 会自动随 DPI 缩放)
        public int TaskbarItemSpacing { get; set; } = DEFAULT_TB_GAP;      // 组与组之间的间距
        public int TaskbarInnerSpacing { get; set; } = DEFAULT_TB_INNER_BOLD;     // 标签与数值之间的间距
        public int TaskbarVerticalPadding { get; set; } = DEFAULT_TB_VOFF;  // 垂直方向的微调/行间距
        
        // ★★★ [新增] 横条/桌面模式 间距配置 ★★★
        public int HorizontalItemSpacing { get; set; } = 12;  // 组间距 (默认 12)
        public int HorizontalInnerSpacing { get; set; } = 8;  // 标签与值间距 (默认 8)
        public bool HorizontalSingleLine { get; set; } = false; // [新增] 横条模式单行显示

        // ★★★ 常量定义：用于 GetStyle 中的默认策略 ★★★
        public const string DEFAULT_TB_FONT = "Microsoft YaHei UI"; // 任务栏默认字体（兼容多语言环境，系统自带）
        public const float DEFAULT_TB_SIZE_BOLD = 10f; // 粗字模式默认字号（提升可读性）
        public const float DEFAULT_TB_SIZE_REGULAR = 9f; // 细字模式默认字号（节省空间，更精致）
        public const int DEFAULT_TB_GAP = 6; // 任务栏组间距默认值（不同监控项之间的距离）
        public const int DEFAULT_TB_INNER_BOLD = 8; // 粗字模式标签与值间距默认值（更宽的间距适配粗体）
        public const int DEFAULT_TB_INNER_REGULAR = 6; // 细字模式标签与值间距默认值（紧凑布局）
        public const int DEFAULT_TB_VOFF = 2; // 任务栏垂直内边距默认值（用于垂直居中微调）

        
        // ★★★ 新增：指定任务栏显示的屏幕设备名 ("" = 自动/主屏) ★★★
        public string TaskbarMonitorDevice { get; set; } = "";

        // 任务栏行为配置
        public bool TaskbarClickThrough { get; set; } = false;     // 鼠标穿透
        public bool TaskbarSingleLine { get; set; } = false;// 单行显示

        // ★★★ [新增] 三端各自的「每核心 CPU 占用条带」开关 ★★★
        // 条带是合成项（Key = CPU.Cores），不写回 MonitorItems，所以三端各用一个布尔开关控制：
        // 任务栏横向面板、桌面竖版主面板、网页端。默认全部开启，老配置缺键时按 true 处理。
        public bool TaskbarShowCpuCores { get; set; } = true;
        public bool PanelShowCpuCores { get; set; } = true;
        public bool WebShowCpuCores { get; set; } = true;

        // ★★★ [新增] 每核心条带的竖直渐变 ★★★
        // 整个绘制区高度＝100%，柱子只截取自身负载那一段（底部对齐），所以低负载偏冷色、满负载才见顶端色。
        // 每个颜色点的格式为 "百分比:#rrggbb"（百分比 0..100）；1 个点时整条为纯色。
        // 默认 4 档：0% 蓝 / 33% 绿 / 67% 黄 / 100% 红；旧配置缺该键时由 Load() 补默认值。
        public bool CpuCoreGradientEnabled { get; set; } = true;
        public List<string> CpuCoreGradientStops { get; set; } = CpuCoreGradient.CreateDefault();
        public bool TaskbarHoverShowAll { get; set; } = true; // [新增] 悬浮显示所有监控项
        public int TaskbarManualOffset { get; set; } = 0;// 手动偏移量 (像素)

        // ====== 任务栏：高级自定义外观 ======
        public bool TaskbarCustomStyle { get; set; } = false; // 总开关

        // 自定义色分浅色/深色两套（上游 #667 第 2 条）：按 Windows 深浅色自动取用其中一套，
        // 设置页另有「预览另一套」按钮，临时查看另一套的效果。
        // *_Light 即旧版字段的取值，保证老配置观感不变；旧配置没有 *_Dark 时由 Load() 补默认。
        public string TaskbarColorLabel      { get; set; } = "#141414"; // 标签颜色（旧字段 = 浅色那套）
        public string TaskbarColorSafe       { get; set; } = "#008040";  // 正常 (淡绿)
        public string TaskbarColorWarn       { get; set; } = "#B57500";  // 警告 (金黄)
        public string TaskbarColorCrit       { get; set; } = "#C03030";  // 严重 (橙红)
        public string TaskbarColorBg         { get; set; } = "#D2D2D2";    // 防杂边背景色 (透明键)

        public string TaskbarColorLabelDark  { get; set; } = "#F5F5F5";
        public string TaskbarColorSafeDark   { get; set; } = "#66FF99";
        public string TaskbarColorWarnDark   { get; set; } = "#FFD666";
        public string TaskbarColorCritDark   { get; set; } = "#FF6666";
        public string TaskbarColorBgDark     { get; set; } = "#282828";

        /// <summary>
        /// 设置页「预览另一套」开关：只影响界面预览，不写入磁盘。
        /// 与 TaskbarColorPreview 无关，这里只做运行期标记。
        /// </summary>
        [JsonIgnore] public bool TaskbarPreviewOtherScheme { get; set; } = false;

        // 双击动作配置
        public int MainFormDoubleClickAction { get; set; } = 0;
        public int TaskbarDoubleClickAction { get; set; } = 0;

        // ★★★ [新增] 电池文本项显示开关 ★★★
        // 两个开关只控制 BAT.Remain / BAT.Wh 是否出现在面板，默认关闭；
        // 老配置缺这两个键时按 false（关闭）处理，不影响已有显示。
        public bool BatteryShowRemain { get; set; } = false;
        public bool BatteryShowWh { get; set; } = false;

        // ★ [新增] 剩余时间按「可用区间」计算（下限=系统关键电量，上限=满充容量 100%）
        // 关闭时沿用旧算法（剩余容量一直倒数到 0 Wh，即真正关机）；
        // 打开后只算到系统关键电量阈值，更贴近「电量低到该充电了」的直觉。默认关闭，老配置行为不变。
        public bool BatteryRemainUsableRange { get; set; } = false;

        // 内存/显存显示模式
        public int MemoryDisplayMode { get; set; } = 1;

        // ★ 2. 运行时缓存：存储探测到的总容量 (GB)
        [JsonIgnore] public static float DetectedRamTotalGB { get; set; } = 0;
        [JsonIgnore] public static float DetectedGpuVramTotalGB { get; set; } = 0;

        // 开启后：CPU使用率、CPU频率、内存占用、磁盘读写 将优先从 Windows 计数器读取
        public bool UseWinPerCounters { get; set; } = true;

        // ★★★ [新增] 忽略 SMB (局域网文件传输) 流量 ★★★
        public bool IgnoreSmbTraffic { get; set; } = true;
        
        // ====== 记录与报警 ======
        public float RecordedMaxCpuPower { get; set; } = 65.0f;
        public float RecordedMaxCpuClock { get; set; } = 4200.0f;
        public float RecordedMaxGpuPower { get; set; } = 100.0f;
        public float RecordedMaxGpuClock { get; set; } = 1800.0f;
        
        // ★★★ [新增] FPS 固定最大值 (用于进度条上限，推荐 144) ★★★
        public float RecordedMaxFps { get; set; } = 144.0f;

        // ★★★ [新增] 风扇最大值记录 ★★★
        public float RecordedMaxCpuFan { get; set; } = 4000;
        public float RecordedMaxCpuPump { get; set; } = 5000; // 水冷最大转速 (用于百分比计算)
        public float RecordedMaxGpuFan { get; set; } = 3500;
        public float RecordedMaxChassisFan { get; set; } = 3000;

        // ★★★ [新增] 电压 / 电流 / 电池功率上限 ★★★
        // 这四项此前在 MetricUtils.GetAdaptivePercentage 里写死（1.6V / 100W / 20V / 5A），
        // 无法按实际机型调整。改为可配置后由设置页「硬件参数校准」手动指定。
        public float RecordedMaxCpuVoltage { get; set; } = 1.6f;
        public float RecordedMaxBatPower { get; set; } = 100.0f;
        public float RecordedMaxBatVoltage { get; set; } = 20.0f;
        public float RecordedMaxBatCurrent { get; set; } = 5.0f;

        // ★★★ [新增] 上限学习总开关 ★★★
        // true（默认）= 允许按实测峰值自动上调上限；false = 只用手动填写/历史值，不再学习。
        public bool MaxLearnEnabled { get; set; } = true;

        // ★★★ [新增] 逐项锁定清单 ★★★
        // 列在这里的键（如 "CPU.Power"）不参与自动学习，只用用户手填的上限。
        // 手动在校准卡里改过数值即自动加入本表，避免下次开机被学习值覆盖。
        public List<string> LockedMaxKeys { get; set; } = new List<string>();

        public bool MaxLimitTipShown { get; set; } = false;

        /// <summary>
        /// 存储（磁盘 SMART）监控总开关。默认开。
        /// 关掉后 LHM 不再初始化 storage 节点，磁盘温度/SMART 相关指标失效，
        /// 但能避免 DiskInfoToolkit 在设备插拔监听线程里空引用崩溃（上游 #664/#582/#579），
        /// 也避免外接硬盘盒/Raid 柜在开机时被反复重连（上游 #455）。
        /// </summary>
        public bool StorageMonitorEnabled { get; set; } = true;

        /// <summary>
        /// 曾经因为存储监控崩溃过、已自动降级的标记。
        /// 为 true 时设置页把 StorageMonitorEnabled 显示成「已自动关闭」，用户可手动重新打开。
        /// </summary>
        public bool StorageMonitorAutoDisabled { get; set; } = false;
        
        public bool AlertTempEnabled { get; set; } = true;
        public int AlertTempThreshold { get; set; } = 80;

        public bool WebServerEnabled { get; set; } = false;
        public int WebServerPort { get; set; } = 5000; // 默认端口
        public string WebServerPassword { get; set; } = ""; // 访问密码

        /// <summary>
        /// 允许局域网（非本机）修改网页外观，默认关闭。
        /// 关闭时与历史版本一致：没设网页密码就只有本机（回环地址）能 POST /api/webui 保存外观，
        /// 局域网设备点「保存」会收到 403 loopback_only。
        /// 打开后即使没设网页密码，局域网设备也能保存外观。
        /// 设了网页密码时始终按密码校验，本开关不参与。
        /// </summary>
        public bool WebUiAllowRemoteEdit { get; set; } = false;

        // 网页端自定义（外观 / 显示项 / 整页模板）；旧配置没有该节点时由 Load() 补默认值
        public WebUiConfig WebUi { get; set; } = new WebUiConfig();

        // ====== 多硬件同时显示（上游 #667 第 4 条）======
        // 开关打开后，除「首选设备」外的第二台及之后的显卡/网卡/硬盘会生成独立监控项
        // （GPU2.Load、NET2.Up、DISK2.Read …），默认全部隐藏，用户可在「监控项显示」页手动勾选。
        // 任务栏不显示这些项；主面板与网页端支持。关掉时行为与旧版完全一致。
        public bool MultiDeviceEnabled { get; set; } = true;
        // 最多为每类设备额外生成多少个监控项，避免多盘阵列把列表撑爆（1..8）。
        public int MultiDeviceMaxExtra { get; set; } = 4;

        /// <summary>
        /// 各类指标的默认着色阈值（开发者给的默认值，设置页可改）。
        /// </summary>
        public ThresholdsSet Thresholds { get; set; } = new ThresholdsSet();

        /// <summary>
        /// 单项着色覆盖，key 为监控项 Key（与 MonitorItems 的 Key 同源，如 "CPU.Power"、"BAT.Voltage"）。
        /// 没出现在字典里的项全部跟随 Thresholds 的类别默认；出现在字典里的项按
        /// StatusColorRule 的「null/空 = 跟随上级」规则逐字段合并（见 StatusColorPolicy.Merge）。
        /// 老配置没有该字段时反序列化保留空字典，向后兼容，不需要迁移。
        /// </summary>
        public Dictionary<string, StatusColorRule> StatusColorOverrides { get; set; } = new Dictionary<string, StatusColorRule>();

        [JsonIgnore] public DateTime LastAlertTime { get; set; } = DateTime.MinValue;
        [JsonIgnore] public long SessionUploadBytes { get; set; } = 0;
        [JsonIgnore] public long SessionDownloadBytes { get; set; } = 0;
        [JsonIgnore] public DateTime LastAutoSaveTime { get; set; } = DateTime.MinValue;

        public Dictionary<string, string> GroupAliases { get; set; } = new Dictionary<string, string>();
        public List<MonitorItemConfig> MonitorItems { get; set; } = new List<MonitorItemConfig>();
        public List<PluginInstanceConfig> PluginInstances { get; set; } = new List<PluginInstanceConfig>();

        // ★★★ [新增] 极简样式封装（复制到 Settings 类里） ★★★
        public struct TBStyle { 
            public string Font; public float Size; public bool Bold; 
            public int Gap; public int Inner; public int VOff; 
        }

        // ★★★ 核心修复：添加全局保存锁，防止重置时被自动保存覆盖 ★★★
        [JsonIgnore]
        public static bool GlobalBlockSave 
        { 
            get => SettingsHelper.GlobalBlockSave; 
            set => SettingsHelper.GlobalBlockSave = value; 
        }

        // ★★★ 优化 2：全局单例引用 ★★★
        private static Settings _instance;

        // ★★★ 优化 3：改造 Load 方法为单例模式 ★★★
        public static Settings Load(bool forceReload = false)
        {
            // 如果单例已存在且不强制刷新，直接返回内存对象 (0 IO, 0 GC)
            if (_instance != null && !forceReload) return _instance;

            // 委托给 SettingsHelper 加载
            _instance = SettingsHelper.Load(forceReload);
            
            // 兼容旧配置：如果 WebServerPassword 为 null，初始化为空字符串
            if (_instance.WebServerPassword == null)
            {
                _instance.WebServerPassword = "";
            }

            // 兼容旧配置：WebUi 节点缺失时补默认值，保证网页端始终拿到完整配置
            if (_instance.WebUi == null)
            {
                _instance.WebUi = new WebUiConfig();
            }
            else
            {
                // 旧版默认色（#09090b / #71717a）迁移到新默认（#000000 / #a1a1aa），手改过的颜色不受影响。
                _instance.WebUi.MigrateLegacyDefaults();
            }

            // 兼容旧配置：色带颜色点缺失或为空时补默认 4 档（JSON 里显式写 null 也能兜底）
            if (_instance.CpuCoreGradientStops == null || _instance.CpuCoreGradientStops.Count == 0)
            {
                _instance.CpuCoreGradientStops = CpuCoreGradient.CreateDefault();
            }

            // 兼容旧配置：着色阈值节点缺失或被写成 null 时补默认值。
            // 老版本 settings.json 里 Thresholds 只有 8 项、且 ValueRange 没有 Enabled 字段，
            // System.Text.Json 反序列化时会保留属性初始化值 —— 于是新加的 Freq/Power/... 各自拿到
            // 构造器里写的默认值、Enabled 拿到 true，天然向后兼容，这里只需兜住「整块为 null」的情况。
            if (_instance.Thresholds == null)
            {
                _instance.Thresholds = new ThresholdsSet();
            }
            // 再兜一层：某个类别被显式写成 null（手改配置/旧工具写坏）时补回默认，
            // 否则 Merge 会用 Warn=Crit=0 兜底，导致该类别「只要不为 0 就变红」。
            StatusColorPolicy.Normalize(_instance.Thresholds);

            if (_instance.StatusColorOverrides == null)
            {
                _instance.StatusColorOverrides = new Dictionary<string, StatusColorRule>();
            }

            // 清理所有字段都为空的覆盖项：设置页把某行恢复默认时会删 key，
            // 但手改 settings.json / 旧版本写入的残留可能还留着空对象，
            // 留着不影响判定（全 null = 完全跟随类别），只是让配置文件更难读。
            if (_instance.StatusColorOverrides.Count > 0)
            {
                var emptyKeys = new List<string>();
                foreach (var kv in _instance.StatusColorOverrides)
                {
                    if (kv.Value == null || kv.Value.IsEmpty) emptyKeys.Add(kv.Key);
                }
                foreach (var k in emptyKeys) _instance.StatusColorOverrides.Remove(k);
            }

            // 电池文本项：两个开关只是 MonitorItems 可见性的便捷入口，
            // 加载时必须以「显示项」页保存的可见性为准反推开关，
            // 否则用户在显示项里手动勾选/取消会在下次启动被开关静默覆盖。
            _instance.SyncBatteryTextSwitchesFromItems();

            // 锁定清单兼容清理：旧版本设置页误把界面标签键（Items.CPU.Power 等）
            // 当成上限键写进 LockedMaxKeys，而 UpdateMaxRecord 判的是 CPU.Power，
            // 于是「锁定」没生效、上限仍被学习值覆盖。这里丢弃所有非上限键。
            if (_instance.LockedMaxKeys != null && _instance.LockedMaxKeys.Count > 0)
            {
                for (int i = _instance.LockedMaxKeys.Count - 1; i >= 0; i--)
                {
                    string k = _instance.LockedMaxKeys[i];
                    if (string.IsNullOrWhiteSpace(k) || k.StartsWith("Items.", StringComparison.OrdinalIgnoreCase))
                        _instance.LockedMaxKeys.RemoveAt(i);
                }
            }

            return _instance;
        }

        // Helper method to get taskbar style moved to SettingsHelper

        public Settings DeepClone()
        {
            var json = System.Text.Json.JsonSerializer.Serialize(this);
            return System.Text.Json.JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
        }
    }

    public class MonitorItemConfig
    {
        // ★★★ 核心优化：使用字符串驻留池解决内存浪费 ★★★
        private string _key = "";

        // 极简缓存：复用首个实例作为原型 (0 GC)
        private static readonly ConcurrentDictionary<string, MonitorItemConfig> _protoCache = new ConcurrentDictionary<string, MonitorItemConfig>();

        // [Optimization] Cache keys to avoid string concatenation in hot paths
        [JsonIgnore] public string CachedPropLabelKey { get; private set; } = "";
        [JsonIgnore] public string CachedPropShortLabelKey { get; private set; } = "";
        [JsonIgnore] public string CachedUIGroup { get; private set; } = "";
        [JsonIgnore] public string CachedItemsKey { get; private set; } = ""; // Items.Key
        [JsonIgnore] public string CachedGroupsKey { get; private set; } = ""; // Groups.UIGroup
        [JsonIgnore] public string CachedDashColorKey { get; private set; } = "";
        [JsonIgnore] public string CachedDashUnitKey { get; private set; } = "";

        public string Key 
        { 
            get => _key; 
            set 
            {
                string k = UIUtils.Intern(value ?? "");
                if (_key == k) return;
                _key = k;

                // 极简模式：直接从缓存的原型对象拷贝所有属性，无需额外对象分配
                if (_protoCache.TryGetValue(k, out var p))
                {
                    CachedPropLabelKey = p.CachedPropLabelKey;
                    CachedPropShortLabelKey = p.CachedPropShortLabelKey;
                    CachedItemsKey = p.CachedItemsKey;
                    CachedUIGroup = p.CachedUIGroup;
                    CachedGroupsKey = p.CachedGroupsKey;
                    CachedDashColorKey = p.CachedDashColorKey;
                    CachedDashUnitKey = p.CachedDashUnitKey;
                    return;
                }

                // 首次计算
                CachedPropLabelKey = UIUtils.Intern("PROP.Label." + _key);
                CachedPropShortLabelKey = UIUtils.Intern("PROP.ShortLabel." + _key);
                CachedItemsKey = UIUtils.Intern("Items." + _key);

                if (_key == "MEM.Load" || _key == "MOBO.Temp" || _key == "DISK.Temp" || _key == "CASE.Fan"|| _key == "FPS"
                    || _key == TextMetrics.KeyMemCommitted || _key == TextMetrics.KeyMemVirtual) 
                    CachedUIGroup = "HOST"; 
                else if (_key.StartsWith("DASH."))
                {
                    CachedUIGroup = "DASH";
                    string sub = _key.Substring(5);
                    CachedDashColorKey = UIUtils.Intern(sub + ".Color");
                    CachedDashUnitKey = UIUtils.Intern(sub + ".Unit");
                }
                else
                    CachedUIGroup = UIUtils.Intern(_key.Split('.')[0]); 
                
                CachedGroupsKey = UIUtils.Intern("Groups." + CachedUIGroup);
                
                // 存入缓存
                _protoCache[k] = this;
            }
        }
        // ★★★ [优化] 分离用户配置与系统动态值 ★★★
        // UserLabel: 用户手动设置的名称 (持久化)。为空表示跟随系统。
        public string UserLabel { get; set; } = ""; 
        public string TaskbarLabel { get; set; } = "";

        // DynamicLabel: 插件运行时计算的名称 (不持久化)。
        [JsonIgnore]
        public string DynamicLabel { get; set; } = "";
        
        [JsonIgnore]
        public string DynamicTaskbarLabel { get; set; } = "";

        // DisplayLabel: 最终显示名称 (优先显示用户设置，否则显示动态值)
        [JsonIgnore]
        public string DisplayLabel => !string.IsNullOrEmpty(UserLabel) ? UserLabel : DynamicLabel;
        
        [JsonIgnore]
        public string DisplayTaskbarLabel => !string.IsNullOrEmpty(TaskbarLabel) ? TaskbarLabel : DynamicTaskbarLabel;

        // ★★★ [新增] 自定义单位配置 ★★★
        // null/"Auto" = 自动(默认), "" = 不显示, "{u}/s" = 自定义格式
        public string UnitPanel { get; set; } = null; 
        public string UnitTaskbar { get; set; } = null;
        public bool VisibleInPanel { get; set; } = true;
        public bool VisibleInTaskbar { get; set; } = false;
        
        public int SortIndex { get; set; } = 0;
        // ★★★ 新增：任务栏独立排序索引 ★★★
        public int TaskbarSortIndex { get; set; } = 0;

        // ★★★ 新增：任务栏双行模式下，本项之后立刻换列 ★★★
        // 任务栏双行时勾选项按顺序两两并成一列（上、下各一）。
        // 打开本开关表示该项之后另起一列，于是它所在列的另一半留空，
        // 视觉上就是「在两项之间插入一个空位」。默认 false，老配置行为不变。
        public bool TaskbarBreakAfter { get; set; } = false;
       

        // ★★★ 新增：统一的分组属性 ★★★
        // 所有界面（主界面、设置页、菜单）都统一调用这个属性来决定它属于哪个组
        // 从而避免了在 UI 代码里到处写 if else
        [JsonIgnore]
        public string UIGroup 
        {
            get 
            {
                // [Optimization] Return cached value if available
                if (!string.IsNullOrEmpty(CachedUIGroup)) return CachedUIGroup;

                // Fallback for uninitialized state (should be rare)
                if (Key == "MEM.Load" || 
                    Key == "MOBO.Temp" || 
                    Key == "DISK.Temp" || 
                    Key == "CASE.Fan"|| 
                    Key == "FPS" ||
                    Key == TextMetrics.KeyMemCommitted ||
                    Key == TextMetrics.KeyMemVirtual) 
                { 
                    return "HOST"; 
                } 
                
                if (Key.StartsWith("DASH."))
                {
                    return "DASH";
                }

                return Key.Split('.')[0]; 
            }
        }
    }

    // ThresholdsSet / ValueRange / StatusColorRule 已移到 src/Core/StatusColorPolicy.cs。
    // 移出去的原因：test/着色规则回归 要直接编译那一份纯逻辑（零依赖），
    // 而 Settings.cs 依赖 UIUtils / TextMetrics / Plugins，拖不进测试工程。

    public class PluginInstanceConfig
    {
        public string Id { get; set; } = "";
        public string TemplateId { get; set; } = "";
        public bool Enabled { get; set; } = false;
        public int CustomInterval { get; set; } = 0; // 自定义刷新频率 (0 = 使用模版默认)
        
        // 全局参数 (Scope="global")
        public Dictionary<string, string> InputValues { get; set; } = new Dictionary<string, string>();
        
        // 目标列表 (Scope="target")
        // 每个元素是一个 Dictionary，存储该目标的所有 target 参数
        public List<Dictionary<string, string>> Targets { get; set; } = new List<Dictionary<string, string>>();

        // [Optimization] Runtime key cache to avoid redundant string generation in PluginExecutor
        // Map: TargetIndex_OutputKey -> KeysBundle
        [JsonIgnore] 
        public ConcurrentDictionary<string, PluginOutputKeys> KeyCache { get; } = new ConcurrentDictionary<string, PluginOutputKeys>();
    }
}
