using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using LiteMonitor.src.Core;
using LiteMonitor.src.UI.Controls;

namespace LiteMonitor
{
    /// <summary>
    /// 每核心条带渐变的实时预览：左侧是 0→100% 的竖直色带（标出各颜色点位置），
    /// 右侧用一排不同负载的示例柱子演示「按百分比截取」的真实效果。
    /// 只负责绘制，颜色点由设置页传入。
    /// </summary>
    public class CpuCoreGradientPreview : Control
    {
        private GradientStop[] _stops = CpuCoreGradient.Parse(CpuCoreGradient.DefaultStops);
        private bool _enabled = true;

        // 示例柱的数量跟随本机 CPU 核心数（任务栏上的条带是多少核就画多少根），
        // 负载则从低到高等距排列，一眼就能看出「越往右负载越高、颜色越往色带顶端走」。
        private static readonly float[] SampleLoads = BuildSampleLoads(Environment.ProcessorCount);

        /// <summary>
        /// 生成 <paramref name="cores"/> 根示例柱的负载：从 <see cref="MinLoad"/> 等距升到 100%。
        /// 核心数异常（0、超大）时夹到 [4, 64]，避免预览被压成看不见的针或者撑爆宽度。
        /// </summary>
        private static float[] BuildSampleLoads(int cores)
        {
            int count = cores <= 0 ? 8 : Math.Min(64, Math.Max(4, cores));
            var loads = new float[count];
            for (int i = 0; i < count; i++)
            {
                // 只有一根时直接给满值，否则从 MinLoad 线性升到 100
                loads[i] = count == 1 ? 100f : MinLoad + (100f - MinLoad) * i / (count - 1);
            }
            return loads;
        }

        private const float MinLoad = 8f;

        public CpuCoreGradientPreview()
        {
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                          ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.BackColor = UIColors.IsLight ? Color.White : UIColors.CardBg;
            this.Height = UIUtils.S(104);
            this.Margin = new Padding(0);
        }

        public void SetStops(IEnumerable<string>? raw)
        {
            _stops = CpuCoreGradient.Normalize(raw);
            Invalidate();
        }

        public void SetEnabledState(bool enabled)
        {
            _enabled = enabled;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;

            var client = ClientRectangle;
            if (client.Width <= 40 || client.Height <= 20) return;

            int pad = UIUtils.S(10);
            int bandW = UIUtils.S(18);            // 左侧色带宽度
            int labelW = UIUtils.S(34);           // 100% / 0% 标注宽度
            int gapBandLabel = UIUtils.S(6);      // 色带与标注的间距
            int gapBandSamples = UIUtils.S(18);   // 色带区与示例柱区的间距
            int labelH = UIUtils.S(14);           // 底部百分比文字高度
            int innerTop = pad;
            int innerH = client.Height - pad * 2 - labelH;
            if (innerH <= 6) return;

            // 1) 左侧主色带：顶部＝100%，底部＝0%
            int bandX = pad;
            var band = new Rectangle(bandX, innerTop, bandW, innerH);
            if (_enabled)
            {
                DrawVerticalBand(g, band);
            }
            else
            {
                using (var b = new SolidBrush(UIColors.IsLight ? Color.FromArgb(235, 235, 235) : UIColors.GroupHeader))
                    g.FillRectangle(b, band);
                using (var p = new Pen(UIColors.IsLight ? Color.FromArgb(210, 210, 210) : UIColors.Border))
                    g.DrawRectangle(p, band);
            }

            // 2) 色带右侧的 100% / 0% 标注
            using (var f = UIFonts.Regular(7.5f))
            using (var b = new SolidBrush(UIColors.IsLight ? Color.Gray : UIColors.TextSub))
            {
                g.DrawString("100%", f, b, new PointF(band.Right + gapBandLabel, innerTop - 2));
                g.DrawString("0%", f, b, new PointF(band.Right + gapBandLabel, innerTop + innerH - 12));
            }

            // 3) 右侧示例柱：用剩余宽度尽量铺开
            int samplesX = band.Right + gapBandLabel + labelW + gapBandSamples;
            int samplesW = client.Width - pad - samplesX;
            if (samplesW < UIUtils.S(40)) return;

            int count = SampleLoads.Length;
            // 核心多时柱子和间距一起收窄，保证整排始终落在预览区宽度内
            int sampleGap = UIUtils.S(2);
            int sampleW = Math.Min(UIUtils.S(12), (samplesW - (count - 1) * sampleGap) / count);
            if (sampleW < 2)
            {
                sampleGap = Math.Max(0, UIUtils.S(2) / Math.Max(1, count / 8));
                sampleW = Math.Min(UIUtils.S(12), (samplesW - (count - 1) * sampleGap) / count);
            }
            if (sampleW < 1) sampleW = 1;
            int usedW = count * sampleW + (count - 1) * sampleGap;
            // 左对齐，模拟任务栏里条带紧跟在文字后面的位置
            int samplesStart = samplesX;

            // 示例区的底色，表示「任务栏面板」，跟随主题
            using (var bg = new SolidBrush(UIColors.IsLight ? Color.FromArgb(248, 248, 250) : UIColors.GroupHeader))
                g.FillRectangle(bg, new Rectangle(samplesStart - UIUtils.S(8), innerTop, usedW + UIUtils.S(16), innerH));

            for (int i = 0; i < count; i++)
            {
                float pct = SampleLoads[i];
                int h = (int)Math.Round(innerH * (pct / 100f));
                if (h < 1) h = 1;
                int x = samplesStart + i * (sampleW + sampleGap);
                int y = innerTop + innerH - h;
                var dst = new Rectangle(x, y, sampleW, h);

                if (_enabled && _stops.Length >= 2)
                {
                    // 关键：渐变始终覆盖整个绘制区高度，柱子只截取自己那一段，
                    // 这样才和任务栏上的真实效果一致（短柱偏冷色，满柱才见顶端色）。
                    var full = new Rectangle(dst.X, innerTop, sampleW, innerH);
                    var saved = g.Save();
                    try
                    {
                        g.SetClip(dst);
                        using (var lb = new LinearGradientBrush(full, Color.Black, Color.White, LinearGradientMode.Vertical))
                        {
                            lb.InterpolationColors = BuildBlend();
                            g.FillRectangle(lb, full);
                        }
                    }
                    finally { g.Restore(saved); }
                }
                else if (_enabled)
                {
                    // 单色点：整条纯色，GDI+ 的 ColorBlend 至少要 2 个元素，这里单独走纯色分支
                    using (var b = new SolidBrush(BandColor(0)))
                        g.FillRectangle(b, dst);
                }
                else
                {
                    using (var b = new SolidBrush(StateColor(pct)))
                        g.FillRectangle(b, dst);
                }
            }

            // 4) 关闭时给出说明
            if (!_enabled)
            {
                using (var f = UIFonts.Regular(8f))
                using (var b = new SolidBrush(UIColors.IsLight ? Color.Gray : UIColors.TextSub))
                    g.DrawString("渐变已关闭：柱子按占用状态用纯色", f, b, new PointF(band.Right + gapBandLabel, innerTop + 4));
            }
        }

        /// <summary>单色点（或空配置）时整条色带的纯色：取该颜色点的 RGB。</summary>
        private Color BandColor(int index)
        {
            if (_stops.Length == 0) return Color.FromArgb(0x3B, 0x82, 0xF6);
            int i = index < 0 ? 0 : (index >= _stops.Length ? _stops.Length - 1 : index);
            var s = _stops[i];
            return Color.FromArgb(s.R, s.G, s.B);
        }

        /// <summary>关闭渐变时的回退色：与任务栏状态色一致（50% 以下绿、85% 以下黄、其余红）。</summary>
        private static Color StateColor(float pct)
        {
            if (pct >= 85f) return ColorTranslator.FromHtml("#FF6666");
            if (pct >= 60f) return ColorTranslator.FromHtml("#FFD666");
            return ColorTranslator.FromHtml("#66FF99");
        }

        private void DrawVerticalBand(Graphics g, Rectangle rc)
        {
            if (_stops.Length <= 1)
            {
                var c = _stops.Length == 1
                    ? Color.FromArgb(_stops[0].R, _stops[0].G, _stops[0].B)
                    : Color.FromArgb(0x3B, 0x82, 0xF6);
                using (var b = new SolidBrush(c)) g.FillRectangle(b, rc);
            }
            else
            {
                using (var lb = new LinearGradientBrush(rc, Color.Black, Color.White, LinearGradientMode.Vertical))
                {
                    lb.InterpolationColors = BuildBlend();
                    g.FillRectangle(lb, rc);
                }
            }

            using (var p = new Pen(UIColors.IsLight ? Color.FromArgb(215, 215, 215) : UIColors.Border))
                g.DrawRectangle(p, rc);

            // 关键点刻度：色带左侧画小方块，方便看出各颜色点位置
            foreach (var s in _stops)
            {
                int y = rc.Top + (int)Math.Round(rc.Height * (1f - s.Position / 100f));
                if (y < rc.Top) y = rc.Top;
                if (y > rc.Bottom) y = rc.Bottom;
                using (var b = new SolidBrush(Color.FromArgb(s.R, s.G, s.B)))
                    g.FillRectangle(b, rc.Left - UIUtils.S(4), y - 1, UIUtils.S(3), 3);
            }
        }

        private ColorBlend BuildBlend()
        {
            var positions = CpuCoreGradient.BuildBlendPositions(_stops, true);
            var colors = CpuCoreGradient.BuildBlendColors(_stops, true);
            var arr = new Color[colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                int v = colors[i];
                arr[i] = Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
            }
            return new ColorBlend(positions.Length) { Positions = positions, Colors = arr };
        }
    }
}
