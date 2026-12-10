using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using LiteMonitor.src.Core;
using LiteMonitor.src.SystemServices;
using LiteMonitor.src.UI.Controls;

namespace LiteMonitor.src.UI.SettingsPage
{
    public class SystemHardwarPage : SettingsPageBase
    {
        private Panel _container;
        
        // ★★★ 修复：类型更正为 LiteComboBox ★★★
        private LiteComboBox _cbDisk, _cbNet, _cbGpu, _cbMobo;
        private LiteComboBox _cbFanCpu, _cbFanPump, _cbFanCase;

        public SystemHardwarPage()
        {
            this.BackColor = UIColors.MainBg;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);
            _container = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20) }; 
            this.Controls.Add(_container);

            InitializeUI();
        }

        private void InitializeUI()
        {
            CreateSourceCard();
            CreateCalibrationCard();
            CreateSystemCard();
        }

        public override void OnShow()
        {
            base.OnShow();
            if (Config == null) return;
            PopulateAsyncData();
        }

        // 将 PopulateAsyncData 改为“批量处理”模式
        private async void PopulateAsyncData()
        {
            try 
            {
                string strAuto = LanguageManager.T("Menu.Auto");

                // 1. 并行等待所有数据返回 (使用 HardwareScanner)
                var taskDisks = Task.Run(() => HardwareScanner.ListAllDisks(HardwareMonitor.Instance.ComputerInstance));
                var taskNets  = Task.Run(() => HardwareScanner.ListAllNetworks(HardwareMonitor.Instance.ComputerInstance));
                var taskGpus  = Task.Run(() => HardwareMonitor.ListAllGpuOptions());
                var taskFans  = Task.Run(() => HardwareScanner.ListAllFans(HardwareMonitor.Instance.ComputerInstance, HardwareMonitor.Instance.SyncLock));
                var taskMobo  = Task.Run(() => HardwareScanner.ListAllMoboTemps(HardwareMonitor.Instance.ComputerInstance, HardwareMonitor.Instance.SyncLock));

                await Task.WhenAll(taskDisks, taskNets, taskGpus, taskFans, taskMobo);

                // 2. ★★★ 锁定全局布局 (防止每填一个框就重绘一次) ★★★
                this.SuspendLayout();
                
            
                // 定义一个同步填充的 Action，避免重复代码
                void FillSync(LiteComboBox combo, List<string> data, string currentVal)
                {
                    if (combo == null || combo.Inner.Items.Count > 2) return;

                    var fullList = new List<string>(data);
                    fullList.Insert(0, strAuto);

                    combo.Inner.BeginUpdate(); // 锁定 ComboBox 自身
                    combo.Inner.Items.Clear();
                    foreach (var item in fullList) combo.Inner.Items.Add(item);

                    if (!string.IsNullOrEmpty(currentVal) && fullList.Contains(currentVal))
                        combo.Inner.SelectedItem = currentVal;
                    else
                        combo.Inner.SelectedIndex = 0;
                    
                    combo.Inner.EndUpdate(); // 解锁 ComboBox
                }

                void FillGpuSync(LiteComboBox combo, List<HardwareScanner.GpuOption> data, string currentVal)
                {
                    if (combo == null || combo.Inner.Items.Count > 2) return;

                    HardwareScanner.GpuOption? ResolveCurrent()
                    {
                        if (string.IsNullOrWhiteSpace(currentVal)) return null;

                        var byValue = data.FirstOrDefault(x =>
                            string.Equals(x.Value, currentVal, StringComparison.OrdinalIgnoreCase));
                        if (byValue != null) return byValue;

                        var byName = data.Where(x =>
                            string.Equals(x.Name, currentVal, StringComparison.OrdinalIgnoreCase)).ToList();
                        return byName.Count == 1 ? byName[0] : null;
                    }

                    combo.Inner.BeginUpdate();
                    combo.Inner.Items.Clear();
                    combo.AddItem(strAuto, "");
                    foreach (var item in data) combo.AddItem(item.Label, item.Value);

                    var selected = ResolveCurrent();
                    combo.SelectValue(selected?.Value ?? "");
                    combo.Inner.EndUpdate();
                }

                // 3. 瞬间填入所有数据 (因为布局被挂起，用户看不见中间过程)
                FillSync(_cbDisk, taskDisks.Result, Config.PreferredDisk);
                FillSync(_cbNet, taskNets.Result, Config.PreferredNetwork);
                FillGpuSync(_cbGpu, taskGpus.Result, Config.PreferredGpu);
                FillSync(_cbMobo, taskMobo.Result, Config.PreferredMoboTemp);
                
                // Fan 的数据是复用的
                FillSync(_cbFanCpu, taskFans.Result, Config.PreferredCpuFan);
                FillSync(_cbFanPump, taskFans.Result, Config.PreferredCpuPump);
                FillSync(_cbFanCase, taskFans.Result, Config.PreferredCaseFan);
            }
            catch (Exception ex)
            {
                // 记录日志，或者只是简单地忽略（硬件读取失败不应该影响用户进入设置）
                Console.WriteLine("硬件列表加载失败: " + ex.Message);
            }
            finally
            {
                // 4. 恢复布局 (此时所有控件已就绪，一次性渲染)
                this.ResumeLayout(true);
            }
        }

        private void CreateSourceCard()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.HardwareSettings"));
            string strAuto = LanguageManager.T("Menu.Auto");
            
            group.AddToggle(this, "Menu.UseWinPerCounters", () => Config?.UseWinPerCounters ?? false, v => { if(Config!=null) Config.UseWinPerCounters = v; });
            
            // ★★★ [新增] 忽略 SMB 流量开关 ★★★
            // 直接使用中文作为 Key，如果 LanguageManager 找不到 Key 会原样返回
            group.AddToggle(this, LanguageManager.T("Menu.IgnoreSMBTraffic"),
                () => Config?.IgnoreSmbTraffic ?? false, 
                v => { if(Config!=null) Config.IgnoreSmbTraffic = v; }
            );

            // 内存/显存显示模式 (从主界面设置移来)
            string[] memOptions = { LanguageManager.T("Menu.Percent"), LanguageManager.T("Menu.UsedSize") };
            group.AddComboIndex(this, "Menu.MemoryDisplayMode", memOptions,
                () => Config?.MemoryDisplayMode ?? 0,
                idx => { if (Config != null) Config.MemoryDisplayMode = idx; }
            );

            // 刷新率：可手动输入任意毫秒数（旧的固定档位颗粒度太粗），取值统一由 RefreshRate 约束
            var refreshInput = group.AddInt(this, "Menu.Refresh", "ms",
                () => Config?.RefreshMs ?? RefreshRate.DefaultMs,
                v => { if (Config != null) Config.RefreshMs = RefreshRate.Clamp(v); },
                70
            );
            // 输入越界（如 50）或清空时，模型里存的是夹取后的值，但输入框还留着原始文本。
            // 离开输入框时按模型回填，保证界面显示与实际生效值一致。
            refreshInput.Inner.Leave += (s, e) =>
            {
                string applied = (Config?.RefreshMs ?? RefreshRate.DefaultMs).ToString();
                if (refreshInput.Inner.Text != applied) refreshInput.Inner.Text = applied;
            };

            // ★★★ 修复：强制转换为 LiteComboBox ★★★
            _cbDisk = (LiteComboBox)group.AddCombo(this, "Menu.DiskSource", new List<string> { strAuto }, 
                () => Config?.PreferredDisk ?? strAuto, 
                v => { if(Config!=null) Config.PreferredDisk = (v == strAuto ? "" : v); });

            _cbNet = (LiteComboBox)group.AddCombo(this, "Menu.NetworkSource", new List<string> { strAuto },
                () => Config?.PreferredNetwork ?? strAuto,
                v => { if (Config != null) Config.PreferredNetwork = (v == strAuto ? "" : v); });

            _cbGpu = (LiteComboBox)group.AddComboPair(this, LanguageManager.T("Menu.GpuSource"),
                new[] { new { Label = strAuto, Value = "" } },
                () => Config?.PreferredGpu ?? "",
                v => { if (Config != null) Config.PreferredGpu = v ?? ""; });

            _cbMobo = (LiteComboBox)group.AddCombo(this, "Items.MOBO.Temp", new List<string> { strAuto },
                () => Config?.PreferredMoboTemp ?? strAuto, v => { if (Config != null) Config.PreferredMoboTemp = (v == strAuto ? "" : v); });

            _cbFanCpu = (LiteComboBox)group.AddCombo(this, "Items.CPU.Fan", new List<string> { strAuto },
                () => Config?.PreferredCpuFan ?? strAuto, v => { if (Config != null) Config.PreferredCpuFan = (v == strAuto ? "" : v); });
            
            _cbFanPump = (LiteComboBox)group.AddCombo(this, "Items.CPU.Pump", new List<string> { strAuto },
                () => Config?.PreferredCpuPump ?? strAuto, v => { if (Config != null) Config.PreferredCpuPump = (v == strAuto ? "" : v); });

            _cbFanCase = (LiteComboBox)group.AddCombo(this, "Items.CASE.Fan", new List<string> { strAuto },
                () => Config?.PreferredCaseFan ?? strAuto, v => { if (Config != null) Config.PreferredCaseFan = (v == strAuto ? "" : v); });

            AddGroupToPage(group);

            // [新增] 电池文本项显示开关：剩余可用时间 / 剩余容量（Wh）
            // 两个开关只控制 BAT.Remain / BAT.Wh 是否出现在面板，默认关闭；
            // 勾选后由 SettingsHelper.SyncBatteryTextVisibility 回写 MonitorItems 的可见性，
            // 下一个刷新周期内即出现在面板上，配置随 settings.json 持久化。
            CreateBatteryTextCard();
        }

        private void CreateBatteryTextCard()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.BatteryText"));

            group.AddToggle(this, "Menu.BatteryShowRemain",
                () => IsItemVisible(TextMetrics.KeyBatRemain),
                v =>
                {
                    if (Config == null) return;
                    Config.BatteryShowRemain = v;
                    Config.SyncBatteryTextVisibility();
                });

            group.AddToggle(this, "Menu.BatteryShowWh",
                () => IsItemVisible(TextMetrics.KeyBatWh),
                v =>
                {
                    if (Config == null) return;
                    Config.BatteryShowWh = v;
                    Config.SyncBatteryTextVisibility();
                });

            // 开关状态始终从「显示项」的可见性读出，避免与显示项页不一致
            bool IsItemVisible(string key)
            {
                var item = Config?.MonitorItems?.FirstOrDefault(
                    x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                return item != null && (item.VisibleInPanel || item.VisibleInTaskbar);
            }

            // 剩余时间按「可用区间」算：下限取系统关键电量，上限取满充容量（100%）。
            // 关闭时沿用旧算法（一直倒数到 0 Wh，即真正关机）。
            group.AddToggle(this, "Menu.BatteryRemainRange",
                () => Config?.BatteryRemainUsableRange ?? false,
                v => { if (Config != null) Config.BatteryRemainUsableRange = v; });

            group.AddHint("Menu.BatteryTextTip");
            AddGroupToPage(group);
        }

        private void CreateCalibrationCard()
        {
            // 后缀放到分组标题：「(最大值)」每行都带会把标签撑长，在半列布局里压住数字输入框。
            var group = new LiteSettingsGroup(
                LanguageManager.T("Menu.Calibration") + " (" + LanguageManager.T("Menu.MaxLimits") + ")");

            // 上限学习总开关：关闭后所有上限都不再被硬件峰值自动改写，
            // 进度条的分母就固定在下面填写的值上。
            var chkLearn = group.AddToggle(this,
                "Menu.MaxLearn",
                () => Config?.MaxLearnEnabled ?? true,
                v => { if (Config != null) Config.MaxLearnEnabled = v; });

            // 单行布局：左标签 | 输入框 | 锁定按钮。
            // 填正数 = 手动指定上限并锁定，避免被峰值覆盖；
            // 填 0   = 恢复自动学习（相当于解锁，后续由硬件峰值自己长）。
            // 只有在用户真实输入时（_suppress 为 false）才改锁定状态，避免回填触发。
            void AddCalib(string key, string unit, string lockKey, Func<float> get, Action<float> set)
            {
                // 用 FormatNumber 而不是 (int) 强转：上限是 float，强转会吃掉小数（12.6 → 12、1.6 → 1），
                // 用户看到整数会以为自己填的小数被丢掉了。最多 2 位小数、去掉末尾 0。
                var input = new LiteNumberInput(UIUtils.FormatNumber(get?.Invoke() ?? 0), unit, "", 80);
                input.Padding = UIUtils.S(new Padding(0, 5, 0, 1));

                bool suppress = false;
                bool locked = Config?.IsMaxLocked(key) ?? false;

                var btnLock = new LiteButton(locked ? LanguageManager.T("Menu.MaxLocked") : LanguageManager.T("Menu.MaxLock"), false)
                {
                    Size = UIUtils.S(new Size(58, 26))
                };
                void ApplyLockVisual()
                {
                    btnLock.Text = locked ? LanguageManager.T("Menu.MaxLocked") : LanguageManager.T("Menu.MaxLock");
                    btnLock.ForeColor = locked ? UIColors.TextMain : UIColors.TextSub;
                }
                ApplyLockVisual();

                input.Inner.TextChanged += (s, e) =>
                {
                    if (!double.TryParse(input.Inner.Text, out double val)) return;
                    set?.Invoke((float)val);
                    if (suppress || Config == null) return;

                    // 填 0 表示「不设上限、交给自动学习」：解除锁定，
                    // 否则 0 会被锁死，进度条分母永远是 0（等于不画条且不再长）。
                    bool shouldLock = val > 0;
                    if (shouldLock == locked) return;

                    Config.SetMaxLocked(key, shouldLock);
                    locked = shouldLock;
                    ApplyLockVisual();
                };

                btnLock.Click += (s, e) =>
                {
                    if (Config == null) return;
                    locked = !locked;
                    Config.SetMaxLocked(key, locked);
                    ApplyLockVisual();
                };

                // 回填时不触发锁定
                RegisterRefresh(() =>
                {
                    suppress = true;
                    input.Inner.Text = UIUtils.FormatNumber(get?.Invoke() ?? 0);
                    locked = Config?.IsMaxLocked(key) ?? false;
                    ApplyLockVisual();
                    suppress = false;
                });

                var box = new FlowLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    FlowDirection = FlowDirection.LeftToRight,
                    WrapContents = false,
                    BackColor = Color.Transparent,
                    Padding = new Padding(0),
                    Margin = new Padding(0)
                };
                input.Margin = UIUtils.S(new Padding(0, 0, 6, 0));
                box.Controls.Add(input);
                box.Controls.Add(btnLock);

                var row = new LiteSettingsItem(LanguageManager.T(key), box);
                group.AddItem(row);
            }

            group.AddHint(LanguageManager.T("Menu.CalibrationTip"));
            AddCalib("Items.CPU.Power",   "W",   "CPU.Power",   () => Config?.RecordedMaxCpuPower ?? 100,  v => { if(Config!=null) Config.RecordedMaxCpuPower = v; });
            AddCalib("Items.CPU.Clock",   "MHz", "CPU.Clock",   () => Config?.RecordedMaxCpuClock ?? 5000, v => { if(Config!=null) Config.RecordedMaxCpuClock = v; });
            AddCalib("Items.CPU.Voltage", "V",   "CPU.Voltage", () => Config?.RecordedMaxCpuVoltage ?? 1.6f, v => { if(Config!=null) Config.RecordedMaxCpuVoltage = v; });
            AddCalib("Items.GPU.Power",   "W",   "GPU.Power",   () => Config?.RecordedMaxGpuPower ?? 300,  v => { if(Config!=null) Config.RecordedMaxGpuPower = v; });
            AddCalib("Items.GPU.Clock",   "MHz", "GPU.Clock",   () => Config?.RecordedMaxGpuClock ?? 2000, v => { if(Config!=null) Config.RecordedMaxGpuClock = v; });
            AddCalib("Items.CPU.Fan",     "RPM", "CPU.Fan",     () => Config?.RecordedMaxCpuFan ?? 2000,   v => { if(Config!=null) Config.RecordedMaxCpuFan = v; });
            AddCalib("Items.CPU.Pump",    "RPM", "CPU.Pump",    () => Config?.RecordedMaxCpuPump ?? 2000,  v => { if(Config!=null) Config.RecordedMaxCpuPump = v; });
            AddCalib("Items.GPU.Fan",     "RPM", "GPU.Fan",     () => Config?.RecordedMaxGpuFan ?? 2000,   v => { if(Config!=null) Config.RecordedMaxGpuFan = v; });
            AddCalib("Items.CASE.Fan",    "RPM", "CASE.Fan",    () => Config?.RecordedMaxChassisFan ?? 2000, v => { if(Config!=null) Config.RecordedMaxChassisFan = v; });
            AddCalib("Items.BAT.Power",   "W",   "BAT.Power",   () => Config?.RecordedMaxBatPower ?? 100,  v => { if(Config!=null) Config.RecordedMaxBatPower = v; });
            AddCalib("Items.BAT.Voltage", "V",   "BAT.Voltage", () => Config?.RecordedMaxBatVoltage ?? 20, v => { if(Config!=null) Config.RecordedMaxBatVoltage = v; });
            AddCalib("Items.BAT.Current", "A",   "BAT.Current", () => Config?.RecordedMaxBatCurrent ?? 5,  v => { if(Config!=null) Config.RecordedMaxBatCurrent = v; });

            AddGroupToPage(group);
        }

        private void CreateSystemCard()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.SystemSettings"));
            
            var langs = new List<string>();
            string langDir = Path.Combine(AppContext.BaseDirectory, "resources/lang");
            if (Directory.Exists(langDir))
                langs.AddRange(Directory.EnumerateFiles(langDir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f).ToUpper()));
            
            group.AddCombo(this, "Menu.Language", langs,
                () => string.IsNullOrEmpty(Config?.Language) ? LanguageManager.CurrentLang.ToUpper() : Config.Language.ToUpper(),
                v => { if(Config!=null) Config.Language = v.ToLower(); }
            );

            group.AddToggle(this, "Menu.AutoStart", () => Config?.AutoStart ?? false, v => { if(Config!=null) Config.AutoStart = v; });
            group.AddToggle(this, "Menu.AutoCheckUpdate", () => Config?.AutoCheckUpdate ?? true, v => { if(Config!=null) Config.AutoCheckUpdate = v; });

            var chkTray = group.AddToggle(this, "Menu.HideTrayIcon", 
                () => Config?.HideTrayIcon ?? false, 
                v => { if(Config!=null) Config.HideTrayIcon = v; });
            chkTray.CheckedChanged += (s, e) => { if(Config!=null) EnsureSafeVisibility(null, chkTray, null); };

            AddGroupToPage(group);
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
