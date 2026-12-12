using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Controls;

namespace LiteMonitor.src.UI.SettingsPage
{
    /// <summary>
    /// 告警阈值设置页。
    ///
    /// 分七组（自上而下）：
    ///   1. 高温报警弹窗
    ///   2. 通用硬件      —— 负载 / 温度 / FPS（绝对值，越大越坏，FPS 反向）
    ///   3. 自适应指标    —— 频率 / 功耗 / 转速 / CPU与GPU电压 / 电流（相对学习上限的百分比）
    ///   4. 电池          —— 电池电压（V，反向）、电池电量（%，反向）
    ///   5. 网络与磁盘速率
    ///   6. 每日流量
    ///   7. 单项着色覆盖  —— 为单个监控项单独设阈值与配色
    ///
    /// 除「单项着色覆盖」外，每组每行行首都有一个「启用」勾选框（绑定 ValueRange.Enabled）：
    /// 取消勾选表示该类别始终显示正常色，已填阈值保留在配置里。
    ///
    /// 所有阈值最终都由 Core 层 MetricUtils.GetState 统一判定，桌面主面板 / 任务栏 / 网页端
    /// 共用同一套规则，本页只负责把用户的输入写回 Settings。
    /// </summary>
    public class ThresholdPage : SettingsPageBase
    {
        private Panel _container;
        private bool _isLoaded = false;

        public ThresholdPage()
        {
            this.BackColor = UIColors.MainBg;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);
            _container = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = UIUtils.S(new Padding(20)) }; 
            this.Controls.Add(_container);
        }

        public override void OnShow()
        {
            base.OnShow();
            if (Config == null || _isLoaded) return;

            _container.SuspendLayout();
            ClearAndDispose(_container.Controls);

            if (Config.Thresholds == null) Config.Thresholds = new ThresholdsSet();
            if (Config.StatusColorOverrides == null)
                Config.StatusColorOverrides = new Dictionary<string, StatusColorRule>();

            string enableText = LanguageManager.T("Menu.Enable");

            // === 1. Alert Temp ===
            var grpAlert = new LiteSettingsGroup(LanguageManager.T("Menu.AlertTemp"));
            
            grpAlert.AddToggle(this, "Menu.AlertTemp", 
                () => Config.AlertTempEnabled, 
                v => Config.AlertTempEnabled = v);

            grpAlert.AddInt(this, "Menu.AlertThreshold", "°C", 
                () => Config.AlertTempThreshold, 
                v => Config.AlertTempThreshold = v, 
                width: 80, color: UIColors.TextCrit);

            AddGroupToPage(grpAlert);

            // === 2. Hardware（绝对值类）===
            var grpHardware = new LiteSettingsGroup(LanguageManager.T("Menu.GeneralHardware"));
            grpHardware.AddHint(LanguageManager.T("Menu.ThresholdsTips"));
            
            grpHardware.AddThreshold(this, LanguageManager.T("Menu.HardwareLoad"), "%", Config.Thresholds.Load, enableText);
            grpHardware.AddThreshold(this, LanguageManager.T("Menu.HardwareTemp"), "°C", Config.Thresholds.Temp, enableText);

            // FPS 反向阈值：帧率越高越好，低于临界值判红、低于警戒值判黄
            // 注意与上面两项方向相反，因此单独加一行说明，避免误读。
            grpHardware.AddThreshold(this, LanguageManager.T("Items.FPS"), "FPS", Config.Thresholds.Fps, enableText);
            grpHardware.AddHint("FPS 与其他项相反：帧率低于临界值显示红色、低于警戒值显示黄色（数值越高越好）");

            AddGroupToPage(grpHardware);

            // === 3. 自适应指标（相对学习上限的百分比 %）===
            // 频率 / 功耗 / 转速 / CPU与GPU电压 / 电流：这些量没有固定上限，
            // 所以阈值含义是「占学习上限的百分比」，100% 即硬件参数校准里的上限值。
            var grpAdaptive = new LiteSettingsGroup(LanguageManager.T("Menu.AdaptiveMetrics"));
            grpAdaptive.AddHint(LanguageManager.T("Menu.AdaptiveMetricsTips"));

            grpAdaptive.AddThreshold(this, LanguageManager.T("Menu.MetricFrequency"), "%", Config.Thresholds.Freq, enableText);
            grpAdaptive.AddThreshold(this, LanguageManager.T("Menu.MetricPower"), "%", Config.Thresholds.Power, enableText);
            grpAdaptive.AddThreshold(this, LanguageManager.T("Menu.MetricRpm"), "%", Config.Thresholds.Rpm, enableText);
            grpAdaptive.AddThreshold(this, LanguageManager.T("Menu.MetricVoltage"), "%", Config.Thresholds.Voltage, enableText);
            grpAdaptive.AddThreshold(this, LanguageManager.T("Menu.MetricCurrent"), "%", Config.Thresholds.Current, enableText);

            AddGroupToPage(grpAdaptive);

            // === 4. 电池（反向：越低越坏）===
            var grpBattery = new LiteSettingsGroup(LanguageManager.T("Menu.Battery"));
            grpBattery.AddHint(LanguageManager.T("Menu.BatteryTips"));

            // 电池电压是绝对值（V），不是百分比；电池电量是 %。
            grpBattery.AddThreshold(this, LanguageManager.T("Menu.BatVoltage"), "V", Config.Thresholds.BatVoltage, enableText);
            grpBattery.AddThreshold(this, LanguageManager.T("Menu.BatPercent"), "%", Config.Thresholds.BatPercent, enableText);

            AddGroupToPage(grpBattery);

            // === 5. Network & Disk ===
            var grpNet = new LiteSettingsGroup(LanguageManager.T("Menu.NetworkDiskSpeed"));
            
            grpNet.AddThreshold(this, LanguageManager.T("Menu.DiskIOSpeed"), "MB/s", Config.Thresholds.DiskIOMB, enableText);
            grpNet.AddThreshold(this, LanguageManager.T("Menu.UploadSpeed"), "MB/s", Config.Thresholds.NetUpMB, enableText);
            grpNet.AddThreshold(this, LanguageManager.T("Menu.DownloadSpeed"), "MB/s", Config.Thresholds.NetDownMB, enableText);

            AddGroupToPage(grpNet);

            // === 6. Data Usage ===
            var grpData = new LiteSettingsGroup(LanguageManager.T("Menu.DailyTraffic"));

            grpData.AddThreshold(this, LanguageManager.T("Items.DATA.DayUp"), "MB", Config.Thresholds.DataUpMB, enableText);
            grpData.AddThreshold(this, LanguageManager.T("Items.DATA.DayDown"), "MB", Config.Thresholds.DataDownMB, enableText);

            AddGroupToPage(grpData);

            // === 7. 单项着色覆盖 ===
            AddGroupToPage(BuildOverrideGroup());

            _container.ResumeLayout();
            _isLoaded = true;
        }

        /// <summary>
        /// 构造「单项着色覆盖」分组：为配置里每个非文本监控项列一行，
        /// 可单独设「跟随类别 / 启用 / 不变色」、警告值与严重值、三色。
        /// 留空 = 跟随上一层的类别默认值 / 主题色。
        /// </summary>
        private LiteSettingsGroup BuildOverrideGroup()
        {
            var grpColor = new LiteSettingsGroup(LanguageManager.T("Menu.StatusColorOverrides"));
            grpColor.AddHint(LanguageManager.T("Menu.StatusColorOverridesTips"));

            string followText = LanguageManager.T("Menu.StatusColorFollow");
            string onText = LanguageManager.T("Menu.Enable");
            string offText = LanguageManager.T("Menu.StatusColorOff");
            string normalTip = LanguageManager.T("Menu.StatusColorNormalTip");
            string warnTip = LanguageManager.T("Menu.StatusColorWarnTip");
            string critTip = LanguageManager.T("Menu.StatusColorCritTip");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in Config.MonitorItems)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Key)) continue;

                string key = item.Key;
                if (!seen.Add(key)) continue;

                // 文本类（剩余时间/Wh/已提交内存…）没有数值阈值语义，不列出来；
                // Unknown 是用户手填了无法识别的 key，同样跳过。
                var type = MetricUtils.GetType(key);
                if (type == MetricType.Text || type == MetricType.Unknown) continue;

                // [多设备] 额外设备的项默认全部隐藏，列出来只会让列表长一倍；只有用户真的
                // 勾选了这台设备（任意一项可见）才把它放进列表。
                if (LiteMonitor.src.Core.MultiDeviceKeys.IsMultiDeviceKey(key) &&
                    !LiteMonitor.src.Core.MultiDeviceKeys.IsDeviceItemEnabled(Config, key)) continue;

                Config.StatusColorOverrides.TryGetValue(key, out var initial);

                // 显示名与监控项列表同源：Items.<key>，缺失时 LanguageManager 会退回 key 尾部
                string display = LanguageManager.T(UIUtils.Intern("Items." + key));

                string capturedKey = key;
                grpColor.AddStatusOverride(display, initial,
                    rule => ApplyOverride(capturedKey, rule),
                    followText, onText, offText, normalTip, warnTip, critTip);
            }

            return grpColor;
        }

        /// <summary>把某一项的覆盖写回配置；整行清空时删掉该 key，避免配置里堆空节点。</summary>
        private void ApplyOverride(string key, StatusColorRule? rule)
        {
            if (Config.StatusColorOverrides == null)
                Config.StatusColorOverrides = new Dictionary<string, StatusColorRule>();

            if (rule == null) Config.StatusColorOverrides.Remove(key);
            else Config.StatusColorOverrides[key] = rule;
        }

        private void AddGroupToPage(LiteSettingsGroup group)
        {
            var wrapper = new Panel { Dock = DockStyle.Top, AutoSize = true, Padding = UIUtils.S(new Padding(0, 0, 0, 20)) };
            wrapper.Controls.Add(group);
            _container.Controls.Add(wrapper);
            _container.Controls.SetChildIndex(wrapper, 0);
        }
    }
}
