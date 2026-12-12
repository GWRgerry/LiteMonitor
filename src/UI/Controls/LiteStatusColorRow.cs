using System;
using System.Drawing;
using System.Windows.Forms;
using LiteMonitor.src.Core;

namespace LiteMonitor.src.UI.Controls
{
    // =========================================================================
    // 状态着色设置页专用的三个控件：
    //   1) LiteOptionalNumberInput —— 允许留空的小数输入框（留空 = 跟随上级）
    //   2) LiteOptionalColorPicker —— 允许「跟随主题色」的颜色块
    //   3) LiteStatusOverrideRow   —— 「单项着色覆盖」的一行
    // 放在独立文件里，避免继续把 LiteUI.cs 撑大，也方便单独阅读这套语义。
    // =========================================================================

    /// <summary>
    /// 允许留空的小数输入框。
    ///
    /// 与 <see cref="LiteNumberInput"/> 的区别：后者在 Leave 时会把空串强制改成 "0"，
    /// 而单项覆盖里「留空」有明确含义（= 跟随类别的阈值），不能被改写成 0。
    /// 因此这里自己处理：留空 → <see cref="Value"/> 为 null。
    /// </summary>
    public class LiteOptionalNumberInput : LiteUnderlineInput
    {
        // 回填时抑制 TextChanged，避免「程序改文本」触发「用户改数值」的回写
        private bool _suppress;

        /// <summary>文本变化（用户输入或回填）后触发，调用方据此把值写回配置。</summary>
        public event EventHandler? ValueChanged;

        public LiteOptionalNumberInput(string unit = "", int width = 70, Color? color = null)
            : base("", unit, "", width, color, HorizontalAlignment.Center)
        {
            this.Inner.MaxLength = 8;

            // 只允许数字、一个小数点和开头的负号（电池电压/电流可能出现负值）
            this.Inner.KeyPress += (s, e) =>
            {
                if (char.IsControl(e.KeyChar) || char.IsDigit(e.KeyChar)) return;
                if (e.KeyChar == '.' && !this.Inner.Text.Contains('.')) return;
                if (e.KeyChar == '-' && this.Inner.SelectionStart == 0 && !this.Inner.Text.Contains('-')) return;
                e.Handled = true;
            };

            this.Inner.TextChanged += (s, e) =>
            {
                if (_suppress) return;
                ValueChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        /// <summary>当前值；文本为空/只有负号或小数点时返回 null（= 跟随上级）。</summary>
        public double? Value
        {
            get
            {
                string t = this.Inner.Text?.Trim() ?? "";
                if (t.Length == 0 || t == "-" || t == "." || t == "-.") return null;
                // 固定用 InvariantCulture 解析：输入框里的小数点始终是 '.'
                return double.TryParse(t, System.Globalization.NumberStyles.Float,
                                       System.Globalization.CultureInfo.InvariantCulture, out double v)
                       ? v : (double?)null;
            }
        }

        /// <summary>回填值；null 显示为空串。数字格式化统一走 UIUtils.FormatNumber，避免浮点尾巴。</summary>
        public void SetValue(double? v)
        {
            _suppress = true;
            try
            {
                this.Inner.Text = v.HasValue ? UIUtils.FormatNumber(v.Value) : "";
            }
            finally
            {
                _suppress = false;
            }
        }
    }

    /// <summary>
    /// 允许「不使用自定义色」的颜色块。
    ///
    /// 与 <see cref="LiteColorPicker"/> 的区别：那个控件必须有一个颜色；
    /// 单项覆盖里「不填颜色」= 跟随主题色（ValueSafe/ValueWarn/ValueCrit），
    /// 所以这里多了一个空态：画一个空心方框加一条斜线。
    /// 左键点色块 → 取色对话框；右键 → 「使用主题色」清空。
    /// </summary>
    public class LiteOptionalColorPicker : Control
    {
        private static ToolTip? _sharedTip;

        private string _hex = "";

        /// <summary>颜色 hex（如 "#10B981"）；空串表示跟随主题色。</summary>
        public string Hex => _hex;

        public event EventHandler? HexChanged;

        public LiteOptionalColorPicker(string hex, int size = 20)
        {
            this.Size = new Size(UIUtils.S(size), UIUtils.S(size));
            this.Cursor = Cursors.Hand;
            this.DoubleBuffered = true;
            SetHex(hex, notify: false);

            // 右键菜单：清空为「跟随主题色」
            var menu = new ContextMenuStrip();
            var miReset = new ToolStripMenuItem(LanguageManager.T("Menu.StatusColorUseTheme"));
            miReset.Click += (s, e) => SetHex("", notify: true);
            menu.Items.Add(miReset);
            LiteMenuRenderer.Apply(menu); // 深色主题下菜单也跟随
            this.ContextMenuStrip = menu;

            this.Click += (s, e) => PickColor();
        }

        public static void AttachTip(Control c, string text)
        {
            _sharedTip ??= new ToolTip();
            _sharedTip.SetToolTip(c, text);
        }

        /// <summary>设置颜色；notify=false 用于初始化回填，不触发事件。</summary>
        public void SetHex(string hex, bool notify = true)
        {
            _hex = (hex ?? "").Trim();
            Invalidate();
            if (notify) HexChanged?.Invoke(this, EventArgs.Empty);
        }

        private void PickColor()
        {
            using var cd = new ColorDialog();
            if (!string.IsNullOrEmpty(_hex))
            {
                try { cd.Color = ColorTranslator.FromHtml(_hex); } catch { }
            }
            cd.FullOpen = true;
            if (cd.ShowDialog() != DialogResult.OK) return;

            SetHex($"#{cd.Color.R:X2}{cd.Color.G:X2}{cd.Color.B:X2}");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);

            if (string.IsNullOrEmpty(_hex))
            {
                // 空态：跟随主题的底色 + 灰边 + 斜线，表示「跟随主题色」
                using var bg = new SolidBrush(UIColors.CardBg);
                g.FillRectangle(bg, rect);
                using var penBorder = new Pen(UIColors.IsLight ? Color.Gray : UIColors.TextSub);
                g.DrawRectangle(penBorder, rect);
                using var penSlash = new Pen(UIColors.IsLight ? Color.Silver : UIColors.Border);
                g.DrawLine(penSlash, rect.Left + 2, rect.Bottom - 2, rect.Right - 2, rect.Top + 2);
                return;
            }

            Color c;
            try { c = ColorTranslator.FromHtml(_hex); }
            catch { c = UIColors.CardBg; }

            using (var b = new SolidBrush(c)) g.FillRectangle(b, rect);
            using (var p = new Pen(UIColors.IsLight ? Color.Gray : UIColors.TextSub)) g.DrawRectangle(p, rect);
        }
    }

    /// <summary>
    /// 「单项着色覆盖」的一行：名称 + 三态下拉 + 警告值 + 严重值 + 三色块。
    ///
    /// 三态下拉对应 <see cref="StatusColorRule.Enabled"/> 的三值语义：
    ///   跟随类别 → null（用类别的启用开关）
    ///   启用     → true
    ///   不变色   → false（该项始终正常色）
    /// 警告/严重留空、三色留空同样表示跟随类别/主题。
    /// 整行没有任何实际设置时，回调传 null，调用方据此把该 key 从配置里删掉。
    /// </summary>
    public class LiteStatusOverrideRow : Panel
    {
        private readonly StatusColorRule _rule;
        private readonly Action<StatusColorRule?> _apply;
        private readonly LiteComboBox _cboMode;
        private readonly LiteOptionalNumberInput _inputWarn;
        private readonly LiteOptionalNumberInput _inputCrit;
        private readonly LiteOptionalColorPicker _pickNormal;
        private readonly LiteOptionalColorPicker _pickWarn;
        private readonly LiteOptionalColorPicker _pickCrit;
        // 构造期即为 true：LiteComboBox.AddItem 后 DropDownList 会自动选中首项，
        // 那时若 _loading 还是 false 就会触发一次 Commit，把 initial 里的设置抹掉。
        private bool _loading = true;

        private const int ModeFollow = 0;
        private const int ModeOn = 1;
        private const int ModeOff = 2;

        public LiteStatusOverrideRow(
            string displayName,
            StatusColorRule? initial,
            Action<StatusColorRule?> apply,
            string followText,
            string onText,
            string offText,
            string normalTip,
            string warnTip,
            string critTip)
        {
            this.Height = UIUtils.S(40);
            this.Margin = new Padding(0);
            this.Padding = new Padding(0);

            _apply = apply ?? (_ => { });

            // 复制一份：行内编辑先落在副本上，确认不是空对象再回写配置，
            // 避免用户点开设置页就凭空生成一堆空覆盖节点。
            var src = initial ?? new StatusColorRule();
            _rule = new StatusColorRule
            {
                Enabled = src.Enabled,
                Warn = src.Warn,
                Crit = src.Crit,
                NormalColor = src.NormalColor ?? "",
                WarnColor = src.WarnColor ?? "",
                CritColor = src.CritColor ?? ""
            };

            var lblTitle = new Label
            {
                Text = displayName, AutoSize = false,
                Font = new Font("Microsoft YaHei UI", 9F), ForeColor = UIColors.TextMain,
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
                UseMnemonic = false, BackColor = Color.Transparent
            };
            this.Controls.Add(lblTitle);

            var rightBox = new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
                BackColor = Color.Transparent, Padding = new Padding(0)
            };

            _cboMode = new LiteComboBox { Margin = UIUtils.S(new Padding(0, 4, 6, 4)) };
            _cboMode.AddItem(followText, "follow");
            _cboMode.AddItem(onText, "on");
            _cboMode.AddItem(offText, "off");
            _cboMode.Padding = new Padding(0);

            _inputWarn = new LiteOptionalNumberInput("", 66, UIColors.TextWarn);
            _inputWarn.Padding = UIUtils.S(new Padding(0, 5, 0, 1));

            var arrow = new Label
            {
                Text = "➜", AutoSize = true, ForeColor = UIColors.IsLight ? Color.LightGray : UIColors.TextSub,
                Font = new Font("Microsoft YaHei UI", 9F),
                Margin = UIUtils.S(new Padding(4, 4, 4, 0))
            };

            _inputCrit = new LiteOptionalNumberInput("", 66, UIColors.TextCrit);
            _inputCrit.Padding = UIUtils.S(new Padding(0, 5, 0, 1));

            _pickNormal = new LiteOptionalColorPicker(_rule.NormalColor);
            _pickWarn = new LiteOptionalColorPicker(_rule.WarnColor);
            _pickCrit = new LiteOptionalColorPicker(_rule.CritColor);
            _pickNormal.Margin = UIUtils.S(new Padding(6, 8, 2, 0));
            _pickWarn.Margin = UIUtils.S(new Padding(2, 8, 2, 0));
            _pickCrit.Margin = UIUtils.S(new Padding(2, 8, 2, 0));
            LiteOptionalColorPicker.AttachTip(_pickNormal, normalTip);
            LiteOptionalColorPicker.AttachTip(_pickWarn, warnTip);
            LiteOptionalColorPicker.AttachTip(_pickCrit, critTip);

            // 三态下拉：跟随 / 启用 / 不变色
            _cboMode.Inner.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                _rule.Enabled = _cboMode.SelectedIndex switch
                {
                    ModeOn => true,
                    ModeOff => false,
                    _ => (bool?)null
                };
                ApplyFollowVisual();
                Commit();
            };

            _inputWarn.ValueChanged += (s, e) => { if (!_loading) { _rule.Warn = _inputWarn.Value; Commit(); } };
            _inputCrit.ValueChanged += (s, e) => { if (!_loading) { _rule.Crit = _inputCrit.Value; Commit(); } };

            _pickNormal.HexChanged += (s, e) => { _rule.NormalColor = _pickNormal.Hex; Commit(); };
            _pickWarn.HexChanged += (s, e) => { _rule.WarnColor = _pickWarn.Hex; Commit(); };
            _pickCrit.HexChanged += (s, e) => { _rule.CritColor = _pickCrit.Hex; Commit(); };

            rightBox.Controls.Add(_cboMode);
            rightBox.Controls.Add(_inputWarn);
            rightBox.Controls.Add(arrow);
            rightBox.Controls.Add(_inputCrit);
            rightBox.Controls.Add(_pickNormal);
            rightBox.Controls.Add(_pickWarn);
            rightBox.Controls.Add(_pickCrit);
            this.Controls.Add(rightBox);

            // 回填（_loading 期间不触发任何写回）
            try
            {
                _cboMode.SelectedIndex = _rule.Enabled switch
                {
                    true => ModeOn,
                    false => ModeOff,
                    _ => ModeFollow
                };
                _inputWarn.SetValue(_rule.Warn);
                _inputCrit.SetValue(_rule.Crit);
            }
            finally { _loading = false; }

            ApplyFollowVisual();

            this.Layout += (s, e) =>
            {
                int mid = this.Height / 2;
                lblTitle.Height = lblTitle.Font.Height;
                lblTitle.Width = Math.Max(0, this.Width - rightBox.Width - UIUtils.S(10));
                lblTitle.Location = new Point(UIUtils.S(5), mid - lblTitle.Height / 2);
                rightBox.Location = new Point(this.Width - rightBox.Width - UIUtils.S(5), mid - rightBox.Height / 2);
            };

            this.Paint += (s, e) =>
            {
                using var p = new Pen(UIColors.IsLight ? Color.FromArgb(240, 240, 240) : UIColors.Border);
                e.Graphics.DrawLine(p, 0, Height - 1, Width, Height - 1);
            };
        }

        /// <summary>
        /// 只有「不变色」（Enabled == false）时才把阈值与颜色控件灰掉：
        /// 那时该项永远显示正常色，填阈值和警告/严重色都不生效。
        ///
        /// 注意「跟随类别」（Enabled == null）**不能**置灰 —— 跟随的是类别的启用开关，
        /// 用户最常见的用法就是「类别怎么启用我不管，我只把这一项的阈值改低一点」，
        /// 那时候阈值与颜色都要能填。所以这里只对明确关掉的情况置灰。
        /// 置灰只是 UI，不会清空已填的值（用户切回来时还在）。
        /// </summary>
        private void ApplyFollowVisual()
        {
            bool selectable = _rule.Enabled != false;
            _inputWarn.Enabled = selectable;
            _inputCrit.Enabled = selectable;
            _pickNormal.Enabled = selectable;
            _pickWarn.Enabled = selectable;
            _pickCrit.Enabled = selectable;
        }

        /// <summary>把当前编辑结果回写配置；整行都是「跟随」时传 null（调用方删 key）。</summary>
        private void Commit()
        {
            _apply(_rule.IsEmpty ? null : _rule);
        }
    }
}
