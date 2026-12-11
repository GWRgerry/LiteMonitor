using System;
using System.Collections.Generic;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏双行模式的「分列」规则。
    ///
    /// 任务栏双行时，勾选的监控项按顺序两两并成一列：第 1 项排上格、第 2 项排下格。
    /// 用户可以在某一项上勾「换列」，表示这一项之后立刻开始新的一列——
    /// 于是它所在列的下半格就空了出来，后面的项重新两两配对。
    /// 设置页和绘制层都调用这里，避免两边各写一套判断。
    ///
    /// 纯函数，不接触 Settings / WinForms，方便回归测试。
    /// </summary>
    public static class TaskbarPairing
    {
        /// <summary>一列最多容纳的项数（双行：上下各一个）。</summary>
        public const int ItemsPerColumn = 2;

        /// <summary>
        /// 计算每一项落在第几列（从 0 开始，连续无空洞）。
        /// <paramref name="breakAfter"/> 与 <paramref name="keys"/> 等长，true 表示该项之后换列。
        /// 两者都为 null 或空时返回空数组。
        /// </summary>
        public static int[] BuildColumnIndex(IReadOnlyList<string>? keys, IReadOnlyList<bool>? breakAfter)
        {
            if (keys == null || keys.Count == 0) return Array.Empty<int>();

            var result = new int[keys.Count];
            int col = 0;
            int inCol = 0;

            for (int i = 0; i < keys.Count; i++)
            {
                result[i] = col;
                inCol++;

                bool doBreak = breakAfter != null && i < breakAfter.Count && breakAfter[i];
                if (doBreak || inCol >= ItemsPerColumn)
                {
                    col++;
                    inCol = 0;
                }
            }

            return result;
        }

        /// <summary>
        /// 标记哪些项是它所在列的最后一个。设置页在这些行下面画分组横线，
        /// 让「两个一组」的分组边界看得见。
        /// </summary>
        public static bool[] BuildColumnLastFlags(int[] columnIndex)
        {
            if (columnIndex == null || columnIndex.Length == 0) return Array.Empty<bool>();

            var last = new bool[columnIndex.Length];
            for (int i = 0; i < columnIndex.Length; i++)
            {
                bool isLast = i == columnIndex.Length - 1 || columnIndex[i + 1] != columnIndex[i];
                last[i] = isLast;
            }
            return last;
        }

        /// <summary>
        /// 标记哪些项是「由上一条换列指令强制结束的单列」的最后一项。
        /// 这种列只有上格有内容，下格留给空位，绘制时不能按整列居中。
        /// </summary>
        public static bool[] BuildHalfTopFlags(int[] columnIndex, IReadOnlyList<bool>? breakAfter)
        {
            if (columnIndex == null || columnIndex.Length == 0) return Array.Empty<bool>();

            var half = new bool[columnIndex.Length];
            for (int i = 0; i < columnIndex.Length; i++)
            {
                bool isLast = i == columnIndex.Length - 1 || columnIndex[i + 1] != columnIndex[i];
                if (!isLast) continue;

                // 该列只有一项（即上一项已经属于别的列），且是被换列指令结束的
                bool single = i == 0 || columnIndex[i - 1] != columnIndex[i];
                bool forced = breakAfter != null && i < breakAfter.Count && breakAfter[i];
                half[i] = single && forced;
            }
            return half;
        }

        /// <summary>
        /// 把「只按已勾选项算出的」标记数组按同样的映射摊回原始长度，
        /// 未勾选项一律 false —— 设置页对它们不画任何分隔线。
        /// 用于设置页：分组横线必须与任务栏实际列序（只看已勾选项）保持一致。
        /// </summary>
        public static bool[] ExpandFlags(bool[]? packed, IReadOnlyList<bool>? visible, int total)
        {
            var result = new bool[Math.Max(0, total)];
            if (packed == null || packed.Length == 0 || total <= 0) return result;

            int p = 0;
            for (int i = 0; i < total; i++)
            {
                if (visible != null && i < visible.Count && !visible[i]) continue;
                if (p >= packed.Length) break;
                result[i] = packed[p++];
            }
            return result;
        }
    }
}
