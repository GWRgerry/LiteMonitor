using System;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Controls;
using System.Diagnostics;
using LiteMonitor.src.SystemServices;

namespace LiteMonitor.src.UI.SettingsPage
{
    public class MainPanelPage : SettingsPageBase
    {
        private Panel _container;
        private bool _isLoaded = false;

        public MainPanelPage()
        {
            this.BackColor = UIColors.MainBg;
            this.Dock = DockStyle.Fill;
            this.Padding = new Padding(0);
            _container = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(20) };
            this.Controls.Add(_container);
        }

        public override void OnShow()
        {
            base.OnShow();
            if (Config == null || _isLoaded) return;

            _container.SuspendLayout();
            ClearAndDispose(_container.Controls);

            CreateBehaviorCard();
            CreateAppearanceCard();
            CreateHorizontalModeGroup();
            CreateWebCard();

            _container.ResumeLayout();
            _isLoaded = true;
        }

        private void CreateBehaviorCard()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.MainFormSettings"));

            // 1. Hide Main Form (with logic)
            var chkHide = group.AddToggle(this, "Menu.HideMainForm", 
                () => Config.HideMainForm, 
                v => Config.HideMainForm = v);
            
            chkHide.CheckedChanged += (s, e) => EnsureSafeVisibility(chkHide, null, null);

            // 2. Toggles
            group.AddToggle(this, "Menu.TopMost", () => Config.TopMost, v => Config.TopMost = v);
            group.AddToggle(this, "Menu.ClampToScreen", () => Config.ClampToScreen, v => Config.ClampToScreen = v);
            group.AddToggle(this, "Menu.AutoHide", () => Config.AutoHide, v => Config.AutoHide = v);
            group.AddToggle(this, "Menu.ClickThrough", () => Config.ClickThrough, v => Config.ClickThrough = v);

            // [新增] 每核心 CPU 占用条带开关（竖版主面板）
            group.AddToggle(this, "Menu.PanelCpuCores",
                () => Config.PanelShowCpuCores,
                v => { if (Config != null) Config.PanelShowCpuCores = v; });

            // 3. Double Click Action
            string[] actions = { 
                LanguageManager.T("Menu.ActionSwitchLayout"),
                LanguageManager.T("Menu.ActionTaskMgr"),
                LanguageManager.T("Menu.ActionSettings"),
                LanguageManager.T("Menu.ActionTrafficHistory"),
                LanguageManager.T("Menu.CleanMemory"),
                LanguageManager.T("Menu.OpenWeb")
            };
            group.AddComboIndex(this, "Menu.DoubleClickAction", actions,
                () => Config.MainFormDoubleClickAction,
                idx => Config.MainFormDoubleClickAction = idx
            );

            AddGroupToPage(group);
        }

        private void CreateAppearanceCard()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.Appearance"));

            // [新增] 主题模式相关控件（上游 #667 第 3 条）
            LiteComboBox? cmbTheme = null;
            LiteComboBox? cmbDark = null;
            LiteComboBox? cmbLight = null;
            LiteHintRow? hintFollow = null;

            // 只在「跟随系统」模式下才允许编辑深浅两套主题；固定模式下置灰但仍可见。
            // 跟随系统时主题下拉显示当前生效的那个主题，并禁用（改它没有意义）。
            Action<LiteComboBox, bool> setComboEnabled = (cmb, enabled) =>
            {
                // LiteComboBox 是 Panel 包着内层 ComboBox，两层都要设，视觉上才是灰掉的
                cmb.Enabled = enabled;
                cmb.Inner.Enabled = enabled;
            };

            Action syncModeState = () =>
            {
                bool follow = ThemeManager.IsFollowSystem(Config);

                if (cmbTheme != null)
                {
                    setComboEnabled(cmbTheme, !follow);

                    // 始终让下拉指向「当前真正生效的主题」：跟随时是系统深浅色对应的那个，
                    // 固定时就是 Config.Skin。这样刚关掉「跟随系统」也不会残留跟随主题。
                    // 大小写不敏感匹配（Items 是文件名列表，配置里可能有大小写差异）。
                    string active = ThemeManager.ResolveActiveSkin(Config);
                    for (int i = 0; i < cmbTheme.Items.Count; i++)
                    {
                        if (string.Equals(cmbTheme.Items[i]?.ToString(), active, StringComparison.OrdinalIgnoreCase))
                        {
                            cmbTheme.SelectedIndex = i;
                            break;
                        }
                    }
                }
                if (cmbDark != null) setComboEnabled(cmbDark, follow);
                if (cmbLight != null) setComboEnabled(cmbLight, follow);
                if (hintFollow != null) hintFollow.Visible = follow;
            };

            // 0. [新增] 跟随系统开关（与固定模式互斥，只写草稿 Config）
            group.AddToggle(this, "Menu.ThemeModeFollow",
                () => ThemeManager.IsFollowSystem(Config),
                v =>
                {
                    if (Config == null) return;
                    Config.SkinMode = v ? "follow" : "fixed";
                    syncModeState();
                });

            // 1. Theme
            cmbTheme = group.AddCombo(this, "Menu.Theme", ThemeManager.GetAvailableThemes(), 
                () => ThemeManager.ResolveActiveSkin(Config), 
                // 跟随系统时不要写回 Skin，免得把用户原来的固定主题记忆冲掉
                v => { if (Config != null && !ThemeManager.IsFollowSystem(Config)) Config.Skin = v; });

            // 1.1 [新增] 跟随深色用 / 跟随浅色用
            cmbDark = group.AddCombo(this, "Menu.ThemeDark", ThemeManager.GetAvailableThemes(),
                () => Config.SkinDark,
                v => { if (Config != null) Config.SkinDark = v; });

            cmbLight = group.AddCombo(this, "Menu.ThemeLight", ThemeManager.GetAvailableThemes(),
                () => Config.SkinLight,
                v => { if (Config != null) Config.SkinLight = v; });

            // 1.2 [新增] 跟随模式提示（只在跟随系统时显示）
            hintFollow = group.AddHint(LanguageManager.T("Menu.ThemeFollowTip"));

            // 1.3 [新增] 设置页与菜单是否跟随主题（上游 #667 第 1 条）
            // 只写草稿 Config：UIColors 在设置页构造时按该值套色，因此保存后
            // 下次打开设置页即生效，不需要重启程序（主面板/任务栏本来就是随主题的）。
            group.AddToggle(this, "Menu.UiFollowTheme",
                () => Config?.UiFollowTheme ?? true,
                v => { if (Config != null) Config.UiFollowTheme = v; });
            group.AddHint(LanguageManager.T("Menu.UiFollowThemeTip"));

            // 2. Orientation
            group.AddComboIndex(this, "Menu.DisplayMode", 
                new[] { LanguageManager.T("Menu.Vertical"), LanguageManager.T("Menu.Horizontal") },
                () => Config.HorizontalMode ? 1 : 0, 
                idx => Config.HorizontalMode = (idx == 1));

            // 3. Width
            int[] widths = { 180, 200, 220, 240, 260, 280, 300, 360, 420, 480, 540, 600, 660, 720, 780, 840, 900, 960, 1020, 1080, 1140, 1200 };
            group.AddCombo(this, "Menu.Width", 
                widths.Select(w => w + " px"), 
                () => Config.PanelWidth + " px",
                s => Config.PanelWidth = MetricUtils.ParseInt(s));

            // 4. Opacity
            double[] opacities = { 1.0, 0.95, 0.9, 0.85, 0.8, 0.75, 0.7, 0.6, 0.5, 0.4, 0.3 };
            group.AddCombo(this, "Menu.Opacity",
                opacities.Select(o => Math.Round(o * 100) + "%"),
                () => Math.Round(Config.Opacity * 100) + "%",
                s => Config.Opacity = MetricUtils.ParseDouble(s) / 100.0);

            // 5. Scale
            double[] scales = { 2.0, 1.75, 1.5, 1.25, 1.0, 0.9, 0.85, 0.8, 0.75, 0.7, 0.6, 0.5 };
            group.AddCombo(this, "Menu.Scale",
                scales.Select(s => (s * 100) + "%"),
                () => (Config.UIScale * 100) + "%",
                s => Config.UIScale = MetricUtils.ParseDouble(s) / 100.0);

            // 刷新/打开页面时同步三个下拉的可用状态（Config 是草稿，见 SettingsForm）
            RegisterRefresh(syncModeState);
            syncModeState();

            AddGroupToPage(group);

        }

        private void CreateHorizontalModeGroup()
        {
            // --- Group: Horizontal Mode ---
            var groupHorz = new LiteSettingsGroup(LanguageManager.T("Menu.Horizontal"));

          

            // 1. Follow Taskbar
            groupHorz.AddToggle(this, "Menu.HorizontalFollowsTaskbar", 
                () => Config.HorizontalFollowsTaskbar, 
                v => Config.HorizontalFollowsTaskbar = v);
                
            // 2. Single Line
            groupHorz.AddToggle(this, "Menu.TaskbarSingleLine",
                () => Config.HorizontalSingleLine,
                v => Config.HorizontalSingleLine = v);

            // 3. Spacing
            groupHorz.AddInt(this, "Menu.TaskbarItemSpacing", "px",
                () => Config.HorizontalItemSpacing,
                v => Config.HorizontalItemSpacing = v);

            groupHorz.AddInt(this, "Menu.TaskbarInnerSpacing", "px",
                () => Config.HorizontalInnerSpacing,
                v => Config.HorizontalInnerSpacing = v);
            
            AddGroupToPage(groupHorz);
        }

        private void CreateWebCard()
        {
            var group = new LiteSettingsGroup(LanguageManager.T("Menu.WebServer")); 

            // A. Header with Action Button
            group.AddButton(LanguageManager.T("Menu.WebServerTip"), LanguageManager.T("Menu.OpenWeb"), () => 
            {
                Core.Actions.WebActions.OpenWebMonitor(Config);
            });

            // B. Settings
            group.AddToggle(this, "Menu.WebServer", 
                () => Config.WebServerEnabled, 
                v => Config.WebServerEnabled = v
            );

            group.AddInt(this, "Menu.WebServerPort", "", 
                () => Config.WebServerPort, 
                v => Config.WebServerPort = v,
                60
            );

            // [新增] 每核心 CPU 占用条带开关（网页端）
            group.AddToggle(this, "Menu.WebCpuCores",
                () => Config.WebShowCpuCores,
                v => { if (Config != null) Config.WebShowCpuCores = v; });

            // 网页卡片样式：0=圆环+数值行（classic），1=历史曲线+指标行（chart，对应上游 #626 的样式）
            // 用索引下拉而不是按文本绑定，配置里仍存 'classic' / 'chart' 两个稳定字符串。
            group.AddComboIndex(this, "Menu.WebCardStyle",
                new[] { LanguageManager.T("Menu.WebCardClassic"), LanguageManager.T("Menu.WebCardChart") },
                () => string.Equals(Config?.WebUi?.CardStyle, "chart", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                v => { if (Config?.WebUi != null) { Config.WebUi.CardStyle = v == 1 ? "chart" : "classic"; } });

            // 网页配色跟随主程序主题（默认关闭，保持老外观）
            group.AddToggle(this, "Menu.WebFollowTheme",
                () => Config?.WebUi?.FollowDesktopTheme ?? false,
                v => { if (Config?.WebUi != null) Config.WebUi.FollowDesktopTheme = v; });

            

            // Password
            group.AddInput(this, "Menu.WebServerPassword",
                () => Config.WebServerPassword,
                v => Config.WebServerPassword = v,
                LanguageManager.T("Menu.WebServerPasswordTip"),
                100, HorizontalAlignment.Center);

            // [新增] 允许局域网修改网页外观，默认关闭。
            // 关闭时未设密码只有本机能保存；开启后局域网设备也能保存（设了密码仍按密码校验）。
            group.AddToggle(this, "Menu.WebUiAllowRemoteEdit",
                () => Config?.WebUiAllowRemoteEdit ?? false,
                v => { if (Config != null) Config.WebUiAllowRemoteEdit = v; });

            // C. API Link
            bool isChinese = !string.IsNullOrEmpty(Config.Language) && 
                                     Config.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            
            group.AddLink("API (JSON): http://<IP>:<Port>/api/snapshot?pwd=123456 ", 
                isChinese ? "内网无法连接？" : "Connection Issue?", 
                () => ShowFirewallHelp(isChinese));

            // D. Web UI customization
            group.AddLink(LanguageManager.T("Menu.WebUiTip"), LanguageManager.T("Menu.WebUiReset"), () =>
            {
                Config.WebUi = new WebUiConfig();
            });

            AddGroupToPage(group);
        }

        private void ShowFirewallHelp(bool isChinese)
        {
            try
            {
                Process.Start(new ProcessStartInfo("firewall.cpl") { UseShellExecute = true });

                string msg;
                if (isChinese)
                {
                    msg = "如果您在首次启动时的【Windows 防火墙授权弹窗】中点击了“取消”，\n" +
                          "或者是直接关闭了弹窗，会导致手机无法内网访问网页。\n\n" +
                          "已为你打开防火墙设置，请按以下步骤手动“解封”：\n" +
                          "------------------------------\n" +
                          "1. 【关键】请点击新窗口左上侧的【允许应用或功能通过 Windows Defender 防火墙】。\n" +
                          "2. 点击右上角的【更改设置】按钮（如果是灰色的）。\n" +
                          "3. 在列表中找到【LiteMonitor】。\n" +
                          "4. ★ 必须打三个勾（缺一不可）：\n" +
                          "   ✅ 左侧名字【LiteMonitor】\n" +
                          "   ✅ 右侧【专用】\n" +
                          "   ✅ 右侧【公用】\n" +
                          "5. 点击底部的【确定】保存。";
                }
                else
                {
                    msg = "If you clicked 'Cancel' or closed the firewall permission dialog on the first launch,\n" +
                          "your mobile device will not be able to connect to the web page.\n\n" +
                          "The firewall settings have been opened for you. Please follow these steps:\n" +
                          "------------------------------\n" +
                          "1. [Critical] Click 'Allow an app or feature through Windows Defender Firewall' on the top-left.\n" +
                          "2. Click the 'Change settings' button (if greyed out).\n" +
                          "3. Find 'LiteMonitor' in the list.\n" +
                          "4. ★ You MUST check all three boxes:\n" +
                          "   ✅ Left Name [LiteMonitor]\n" +
                          "   ✅ Right [Private]\n" +
                          "   ✅ Right [Public]\n" +
                          "5. Click [OK] at the bottom to save.";
                }
                MessageBox.Show(msg, isChinese ? "内网连接修复指引" : "Connection Fix Guide", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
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
