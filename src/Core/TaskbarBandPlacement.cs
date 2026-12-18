using System;
using System.Drawing;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏窗口分层（window band）遮挡时的避让计算（纯函数，不碰 UI，便于回归测试）。
    ///
    /// 背景：Windows 11 打开开始菜单时，Explorer 会把 Shell_TrayWnd 的 window band
    /// 从桌面层抬到沉浸层（本机实测 6），而普通应用（含本程序的任务栏置顶浮层）
    /// 只能待在默认层（1）。band 更高的一层整体压在上面，无论 WS_EX_TOPMOST、
    /// 提权还是重排 Z 序都穿不过去；表现为任务栏小窗在开始菜单展开期间完全消失。
    ///
    /// 唯一可行的规避是把浮层临时移到任务栏窗口矩形之外（贴着任务栏内侧），
    /// 等任务栏 band 回落后再摆回原位。这里只负责几何：
    /// - 底部/顶部水平任务栏：纵向移出（向上/向下），水平位置不变；
    /// - 左侧/右侧垂直任务栏：横向移出（向右/向左），纵向位置不变；
    /// - 正常 band、空矩形、或本来就不与任务栏相交：原样返回。
    /// </summary>
    public static class TaskbarBandPlacement
    {
        /// <summary>普通应用窗口默认所在的桌面 band。</summary>
        public const uint DesktopBand = 1;

        /// <summary>任务栏 band 严格高于面板自身（且面板 band 有效）时才需要避让。</summary>
        public static bool NeedsEscape(uint taskbarBand, uint panelBand)
        {
            return panelBand > 0 && taskbarBand > panelBand;
        }

        /// <summary>
        /// 根据任务栏矩形、屏幕矩形与两侧 band，算出面板应处的矩形。
        /// 面板不在任务栏窗口范围内、或任务栏 band 不高于面板时不做任何改动。
        /// </summary>
        public static Rectangle AvoidOcclusion(
            Rectangle proposed, Rectangle taskbarRect, Rectangle screenBounds,
            uint taskbarBand, uint panelBand)
        {
            if (proposed.IsEmpty || taskbarRect.IsEmpty || screenBounds.IsEmpty) return proposed;
            if (!NeedsEscape(taskbarBand, panelBand)) return proposed;
            if (!proposed.IntersectsWith(taskbarRect)) return proposed;

            int x = proposed.X;
            int y = proposed.Y;
            int w = proposed.Width;
            int h = proposed.Height;

            bool vertical = taskbarRect.Height > taskbarRect.Width;
            if (vertical)
            {
                long taskbarMidX = (long)taskbarRect.Left + taskbarRect.Width / 2;
                long screenMidX = (long)screenBounds.Left + screenBounds.Width / 2;
                bool onLeft = taskbarMidX <= screenMidX;
                x = onLeft ? taskbarRect.Right : taskbarRect.Left - w;
            }
            else
            {
                long taskbarMidY = (long)taskbarRect.Top + taskbarRect.Height / 2;
                long screenMidY = (long)screenBounds.Top + screenBounds.Height / 2;
                bool onTop = taskbarMidY < screenMidY;
                y = onTop ? taskbarRect.Bottom : taskbarRect.Top - h;
            }

            return new Rectangle(x, y, w, h);
        }
    }
}
