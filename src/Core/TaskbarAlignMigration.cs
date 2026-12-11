using System;

namespace LiteMonitor
{
    /// <summary>
    /// 任务栏面板显示位置的配置迁移（一次性）。
    ///
    /// 背景：TaskbarAlignLeft 的历史默认值是 true（左侧），但历史版本的渲染路径并不看这个值
    /// （Win11 策略固定贴托盘左边、Win10 挤占按居中处理），用户实际看到的都是右侧。
    /// 修好策略探测后这个设置才真正生效，老配置里的 true 会把面板推到左侧。
    ///
    /// 规则：尚未迁移过的配置一律按新默认（右侧）处理并标记已迁移；
    /// 迁移之后用户主动选择的左侧会被原样保留，不会每次启动都被改回去。
    /// </summary>
    public static class TaskbarAlignMigration
    {
        /// <summary>迁移是否已完成。已完成时按用户存的选择走。</summary>
        public static bool IsMigrated(bool migratedFlag) => migratedFlag;

        /// <summary>
        /// 解析最终生效的「是否居左」。
        /// 未迁移：忽略存档值，一律返回 false（右侧，新默认）。
        /// 已迁移：原样返回存档值。
        /// </summary>
        public static bool ResolveAlignLeft(bool storedAlignLeft, bool migratedFlag)
        {
            if (migratedFlag) return storedAlignLeft;
            return false;
        }
    }
}
