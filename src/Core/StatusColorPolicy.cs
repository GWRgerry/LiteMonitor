using System;

namespace LiteMonitor
{
    // =========================================================================
    // 状态着色（变色）规则的「纯」数据与判定逻辑。
    //
    // 【重要约束】本文件必须保持零依赖（只用 System）：
    //   test/着色规则回归 直接编译这一个文件做纯函数回归，
    //   不希望把 WinForms / UIUtils / 硬件层拖进测试工程。
    //   需要读配置（Settings）、读主题色（ThemeManager）的地方一律留在
    //   MetricUtils / UIUtils 里，这里只做「给定规则 + 给定数值 → 状态」的判定，
    //   以及「类别默认 + 单项覆盖 → 生效规则」的合并。
    // =========================================================================

    /// <summary>
    /// 单个阈值的值域定义（一类指标的默认阈值，或某个监控项的覆盖阈值）。
    /// </summary>
    public class ValueRange
    {
        public double Warn { get; set; } = 0;
        public double Crit { get; set; } = 0;

        /// <summary>
        /// 是否允许该类指标参与变色判定。
        /// 为 false 时，该类别（或该项）始终显示正常色，阈值填什么都不生效。
        /// 默认 true：老 settings.json 里没有该字段，反序列化后保持 true，行为与历史版本一致。
        /// </summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>
    /// 单个监控项的着色覆盖（放在 Settings.StatusColorOverrides 里，key 为监控项 Key，如 "CPU.Power"）。
    ///
    /// 全部字段的「空值 = 跟随上级」约定：
    ///   Enabled / Warn / Crit 为 null  → 该项沿用所属类别的设置；
    ///   NormalColor / WarnColor / CritColor 为空串 → 该项沿用主题色（ValueSafe / ValueWarn / ValueCrit）。
    /// 因此一个空对象等于「什么都不覆盖」，设置页在用户把该行清空时会直接删掉这个 key，
    /// 避免 settings.json 里堆满空节点。
    /// </summary>
    public class StatusColorRule
    {
        /// <summary>null = 跟随类别默认的启用开关；true/false = 强制启用/禁用本项。</summary>
        public bool? Enabled { get; set; } = null;

        /// <summary>null = 跟随类别默认的警告阈值；否则用本项的值。</summary>
        public double? Warn { get; set; } = null;

        /// <summary>null = 跟随类别默认的严重阈值；否则用本项的值。</summary>
        public double? Crit { get; set; } = null;

        /// <summary>正常色（hex，如 "#10B981"）。空串 = 用主题色 ValueSafe。</summary>
        public string NormalColor { get; set; } = "";

        /// <summary>警告色（hex）。空串 = 用主题色 ValueWarn。</summary>
        public string WarnColor { get; set; } = "";

        /// <summary>严重色（hex）。空串 = 用主题色 ValueCrit。</summary>
        public string CritColor { get; set; } = "";

        /// <summary>所有字段都为空 = 该覆盖没有任何实际作用，可以安全地从配置里删掉。</summary>
        public bool IsEmpty =>
            Enabled == null && Warn == null && Crit == null &&
            string.IsNullOrWhiteSpace(NormalColor) &&
            string.IsNullOrWhiteSpace(WarnColor) &&
            string.IsNullOrWhiteSpace(CritColor);
    }

    /// <summary>
    /// 各类指标的默认阈值集合。全部是「开发者给的默认值」，用户可在设置页逐个改。
    /// 单位/方向见每个属性的注释。
    /// </summary>
    public class ThresholdsSet
    {
        /// <summary>CPU/内存/GPU 占用率（%），越大越坏。</summary>
        public ValueRange Load { get; set; } = new ValueRange { Warn = 60, Crit = 85 };

        /// <summary>温度（°C），越大越坏。</summary>
        public ValueRange Temp { get; set; } = new ValueRange { Warn = 50, Crit = 70 };

        /// <summary>磁盘读写速率（MB/s），越大越坏。</summary>
        public ValueRange DiskIOMB { get; set; } = new ValueRange { Warn = 2, Crit = 8 };

        /// <summary>上传速率（MB/s）。</summary>
        public ValueRange NetUpMB { get; set; } = new ValueRange { Warn = 1, Crit = 2 };

        /// <summary>下载速率（MB/s）。</summary>
        public ValueRange NetDownMB { get; set; } = new ValueRange { Warn = 2, Crit = 8 };

        /// <summary>每日上传量（MB）。</summary>
        public ValueRange DataUpMB { get; set; } = new ValueRange { Warn = 512, Crit = 1024 };

        /// <summary>每日下载量（MB）。</summary>
        public ValueRange DataDownMB { get; set; } = new ValueRange { Warn = 2048, Crit = 5096 };

        /// <summary>FPS 反向阈值：低于 Crit 判红、低于 Warn 判黄（越高越好）。</summary>
        public ValueRange Fps { get; set; } = new ValueRange { Warn = 45, Crit = 30 };

        // ---------------------------------------------------------------------
        // 自适应指标：数值本身没有固定上限（频率随 CPU 型号、功耗随整机配置变化），
        // 因此这里的 Warn/Crit 是「相对学习上限的百分比」——100% 即
        // Settings.RecordedMaxXxx（硬件参数校准页里可手填/锁定，默认自动学习历史最大值）。
        // ---------------------------------------------------------------------

        /// <summary>
        /// CPU/GPU 频率：相对学习上限的百分比（%）。
        /// 默认禁用——用户确认「频率默认不变色」，因为跑满睿频是常态、变色只会变成噪音。
        /// 想让它变色时在设置页勾选启用，再填「超过多少显示金色/红色」。
        /// </summary>
        public ValueRange Freq { get; set; } = new ValueRange { Warn = 80, Crit = 90, Enabled = false };

        /// <summary>
        /// 功耗：相对学习上限的百分比（%）。默认 95 黄 / 100 红——
        /// 只有真正顶到历史最高功耗才变色，避免 80% 就泛黄。
        /// </summary>
        public ValueRange Power { get; set; } = new ValueRange { Warn = 95, Crit = 100, Enabled = true };

        /// <summary>转速：相对学习上限的百分比（%）。默认 95 黄 / 100 红，理由同功耗。</summary>
        public ValueRange Rpm { get; set; } = new ValueRange { Warn = 95, Crit = 100, Enabled = true };

        /// <summary>
        /// CPU/GPU 电压：相对学习上限的百分比（%）。
        /// 默认禁用——电压高低本身不代表好坏（降压反而更好），默认不变色。
        /// </summary>
        public ValueRange Voltage { get; set; } = new ValueRange { Warn = 80, Crit = 90, Enabled = false };

        /// <summary>电流：相对学习上限的百分比（%）。默认禁用，理由同电压。</summary>
        public ValueRange Current { get; set; } = new ValueRange { Warn = 80, Crit = 90, Enabled = false };

        /// <summary>
        /// 电池电压：**绝对值（V）且反向**——低于 Warn 判黄、低于 Crit 判红（越低越坏）。
        /// 默认 11.7 / 11.2：笔记本电池组满电上限约 12.6V（3 串锂电 4.2V×3），
        /// 11.7V ≈ 额定上限的 93%，11.2V ≈ 89%，是「该找充电器」与「快关机了」的常见分界。
        /// 铅酸 12V 电池组同样落在这一区间。与 CPU/GPU 电压的百分比语义无关，不要合并。
        /// </summary>
        public ValueRange BatVoltage { get; set; } = new ValueRange { Warn = 11.7, Crit = 11.2, Enabled = true };

        /// <summary>
        /// 电池电量（%）反向：低于 Warn 判黄、低于 Crit 判红。
        /// 这两个值原来写死在 MetricUtils.GetState 里（60/20），现在移到这里交给用户改。
        /// </summary>
        public ValueRange BatPercent { get; set; } = new ValueRange { Warn = 60, Crit = 20, Enabled = true };
    }

    /// <summary>
    /// 状态判定的唯一实现：把「规则 + 数值 + 方向」翻译成 STATE_SAFE / STATE_WARN / STATE_CRIT。
    /// 桌面主面板、任务栏、网页端都走 MetricUtils.GetState，最终都落到这里，三端天然一致。
    /// </summary>
    public static class StatusColorPolicy
    {
        /// <summary>
        /// 判定单个数值的状态。
        /// </summary>
        /// <param name="range">
        /// 生效规则（已合并过单项覆盖）。为 null 视为「没有规则」→ 正常色。
        /// Enabled=false → 恒为正常色，阈值不参与判定。
        /// </param>
        /// <param name="value">参与判定的数值（已按类别换算：百分比类传 0-100，绝对值类传原始值）。</param>
        /// <param name="reverse">
        /// false = 越大越坏（占用率/温度/速率…）：≥Crit 红、≥Warn 黄；
        /// true  = 越小越坏（FPS、电池电量、电池电压）：≤Crit 红、≤Warn 黄。
        /// </param>
        public static int EvaluateRule(ValueRange? range, double value, bool reverse)
        {
            if (range == null) return MetricStates.Safe;
            if (!range.Enabled) return MetricStates.Safe;
            if (double.IsNaN(value)) return MetricStates.Safe;

            if (reverse)
            {
                if (value <= range.Crit) return MetricStates.Crit;
                if (value <= range.Warn) return MetricStates.Warn;
                return MetricStates.Safe;
            }

            if (value >= range.Crit) return MetricStates.Crit;
            if (value >= range.Warn) return MetricStates.Warn;
            return MetricStates.Safe;
        }

        /// <summary>
        /// 把单项覆盖合并到类别默认之上；覆盖里为 null 的字段回落到类别默认。
        /// 没有任何覆盖时直接返回类别对象本身（不分配新对象，热路径零开销）。
        /// </summary>
        public static ValueRange Merge(ValueRange? categoryDefault, StatusColorRule? ov)
        {
            if (categoryDefault == null) categoryDefault = new ValueRange();
            if (ov == null) return categoryDefault;
            if (ov.Warn == null && ov.Crit == null && ov.Enabled == null) return categoryDefault;

            var merged = new ValueRange
            {
                Warn = ov.Warn ?? categoryDefault.Warn,
                Crit = ov.Crit ?? categoryDefault.Crit,
                Enabled = ov.Enabled ?? categoryDefault.Enabled
            };
            return merged;
        }

        /// <summary>
        /// 把配置里被写成 null 的类别规则补回默认值。
        ///
        /// 为什么需要：System.Text.Json 只对「缺失字段」保留属性初始化值，
        /// 如果用户手改 settings.json 写下 "Power": null（或旧版本/其它工具写坏），
        /// 反序列化后该属性就是 null，Merge 只能拿 new ValueRange()（Warn=Crit=0）兜底，
        /// 于是任何非 0 数值都会被判成严重。这里在 Load 时统一补默认。
        /// </summary>
        public static void Normalize(ThresholdsSet? th)
        {
            if (th == null) return;

            var d = new ThresholdsSet();
            th.Load    ??= d.Load;
            th.Temp    ??= d.Temp;
            th.DiskIOMB ??= d.DiskIOMB;
            th.NetUpMB ??= d.NetUpMB;
            th.NetDownMB ??= d.NetDownMB;
            th.DataUpMB ??= d.DataUpMB;
            th.DataDownMB ??= d.DataDownMB;
            th.Fps     ??= d.Fps;
            th.Freq    ??= d.Freq;
            th.Power   ??= d.Power;
            th.Rpm     ??= d.Rpm;
            th.Voltage ??= d.Voltage;
            th.Current ??= d.Current;
            th.BatVoltage ??= d.BatVoltage;
            th.BatPercent ??= d.BatPercent;
        }
    }

    /// <summary>
    /// 状态常量。历史上这些常量写在 MetricUtils 里（STATE_SAFE 等），
    /// 为了让本文件能脱离 MetricUtils 独立编译/测试，这里保留一份等价常量，
    /// MetricUtils 的同名常量改为引用它们（保证两处数值永远一致）。
    /// </summary>
    public static class MetricStates
    {
        public const int Safe = 0;
        public const int Warn = 1;
        public const int Crit = 2;
    }
}
