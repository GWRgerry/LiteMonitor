using System.Drawing;
using System.Windows.Forms;

namespace LiteMonitor.src.UI.Controls
{
    /// <summary>
    /// 右键菜单 / 托盘菜单的主题化渲染器。
    /// 浅色主题下完全不接管绘制（保持系统默认观感），只有深色主题才按 UIColors 自绘，
    /// 这样 UiFollowTheme=false 时菜单外观与旧版本一致。
    /// </summary>
    public class LiteMenuRenderer : ToolStripProfessionalRenderer
    {
        public LiteMenuRenderer() : base(new LiteMenuColorTable())
        {
            // 深色下用纯色块，不要圆角渐变
            this.RoundedEdges = false;
        }

        /// <summary>把一个菜单（含所有子菜单）刷成当前主题外观；浅色主题下不做任何改动。</summary>
        public static void Apply(ContextMenuStrip menu)
        {
            if (menu == null) return;
            if (UIColors.IsLight) return; // 浅色主题保持系统默认菜单外观

            menu.Renderer = new LiteMenuRenderer();
            menu.BackColor = UIColors.CardBg;
            menu.ForeColor = UIColors.TextMain;
            Recolor(menu.Items);
        }

        // 递归刷新所有菜单项的文字色，避免深色底上出现系统黑字
        private static void Recolor(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripMenuItem mi)
                {
                    // 更新提示项自带 RoyalBlue 高亮，保留它的语义色
                    if (mi.ForeColor != Color.RoyalBlue)
                        mi.ForeColor = mi.Enabled ? UIColors.TextMain : UIColors.TextSub;
                    mi.BackColor = Color.Transparent;
                    if (mi.HasDropDownItems) Recolor(mi.DropDownItems);
                }
            }
        }

        // 颜色表全部取自 UIColors，深色/浅色只差在这一处
        private class LiteMenuColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => UIColors.CardBg;
            public override Color ImageMarginGradientBegin => UIColors.CardBg;
            public override Color ImageMarginGradientMiddle => UIColors.CardBg;
            public override Color ImageMarginGradientEnd => UIColors.CardBg;
            public override Color MenuBorder => UIColors.Border;
            public override Color MenuItemBorder => UIColors.Primary;
            public override Color MenuItemSelected => UIColors.NavHover;
            public override Color MenuItemSelectedGradientBegin => UIColors.NavHover;
            public override Color MenuItemSelectedGradientEnd => UIColors.NavHover;
            public override Color MenuItemPressedGradientBegin => UIColors.NavSelected;
            public override Color MenuItemPressedGradientMiddle => UIColors.NavSelected;
            public override Color MenuItemPressedGradientEnd => UIColors.NavSelected;
            public override Color SeparatorDark => UIColors.Border;
            public override Color SeparatorLight => UIColors.Border;
            public override Color CheckBackground => UIColors.CardBg;
            public override Color CheckSelectedBackground => UIColors.NavHover;
            public override Color CheckPressedBackground => UIColors.NavSelected;
        }
    }
}
