using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// 睡眠唤醒后的阶段。完全由 <see cref="PowerResumeMonitor.Evaluate"/> 按毫秒差现算，不存枚举字段。
    /// </summary>
    public enum PowerResumeState
    {
        /// <summary>正常运行（冷静期已过）。</summary>
        Running,

        /// <summary>硬冷静期：零跨进程窗口调用（不 FindWindow / 不 SetParent / 不 MoveWindow / 不 SetWindowPos）。</summary>
        HardCooldown,

        /// <summary>软冷静期：允许本地计算与只读探测，每秒最多放行一次真实 tick。</summary>
        SoftCooldown,

        /// <summary>慢速期：完整逻辑但降频，重活继续延后。</summary>
        SlowMode
    }

    /// <summary>
    /// 电源唤醒冷静期状态机（纯静态 + 纯状态判定）。
    ///
    /// 背景：睡眠唤醒瞬间 explorer 正在重建任务栏，而我们对它的窗口做的是**跨进程同步**调用
    /// （SetParent / SetWindowPos / MoveWindow）。这段时间里每调一次都可能让 explorer 的 UI 线程
    /// 等在我们的窗口过程上（AppHangXProcB1）。所以唤醒后要有一段时间「少碰、晚碰」它。
    ///
    /// 三条设计约束（改之前先读）：
    /// 1. **只用静态**：TaskbarCreated 会 ToggleTaskbar(false/true) 重建 TaskbarForm，实例字段会丢。
    /// 2. **OnBroadcast 里绝不做 I/O 与跨进程窗口调用**：WM_POWERBROADCAST 是系统同步广播，
    ///    一个慢窗口会拖慢广播链上所有应用。这里只写时间戳（<1us）。
    /// 3. **必须有硬上限**：任何状态机都不能把面板永久钉在降级态（见 CooldownMaxMs）。
    ///
    /// 幂等：WndProc 与 SystemEvents 的隐藏窗口会先后送来同一次唤醒，重复事件只刷新 ResumeTick，
    /// 不重复 ResumeEpoch+1（否则恢复流程会跑两遍）。判据是「距上次唤醒小于 ResumeDuplicateWindowMs」。
    /// </summary>
    public static class PowerResumeMonitor
    {
        // ---- 电源广播消息与 wParam ----
        public const int WM_POWERBROADCAST = 0x0218;
        public const int PBT_APMSUSPEND = 0x0004;
        public const int PBT_APMRESUMECRITICAL = 0x0006;
        public const int PBT_APMRESUMESUSPEND = 0x0007;
        public const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        /// <summary>PBT_POWERSETTINGCHANGE：本状态机不处理（只是电池/亮度类设置变化）。</summary>
        public const int PBT_POWERSETTINGCHANGE = 0x8013;

        // ---- 阶段时长（毫秒）----
        /// <summary>硬冷静期：绝对静默，零跨进程调用。</summary>
        public const int CooldownHardMs = 4000;
        /// <summary>软冷静期结束点：只读探测，每秒最多一次真实 tick。</summary>
        public const int CooldownSoftMs = 10000;
        /// <summary>硬上限：距唤醒超过这个时间一律视为正常，防止状态机卡死永不恢复。</summary>
        public const int CooldownMaxMs = 30000;
        /// <summary>慢速期总长（受 CooldownMaxMs 截断，见 Evaluate）。</summary>
        public const int SlowModeMs = 60000;
        /// <summary>软冷静期内的探测配额间隔。</summary>
        public const int ProbeIntervalMs = 1000;
        /// <summary>关键唤醒（PBT_APMRESUMECRITICAL）给每个阶段追加的时长。</summary>
        public const int CriticalExtraMs = 5000;

        /// <summary>
        /// 同一次唤醒的重复广播判据（毫秒）。WndProc 与 SystemEvents 隐藏窗口、
        /// 以及 AUTOMATIC / RESUMESUSPEND 两条广播都在毫秒级先后到达。
        /// </summary>
        private const int ResumeDuplicateWindowMs = 2000;

        /// <summary>
        /// 用户输入唤醒（PBT_APMRESUMESUSPEND）时的软期结束点。
        /// 用户就坐在机器旁，面板要尽快恢复完整逻辑，所以软期从 10s 缩到 5s；
        /// 但仍保留 1s 的软期探测窗口（不低于硬期 4s，Evaluate 里有夹取兜底）。
        /// </summary>
        private const int UserInputSoftCooldownMs = 5000;

        private const long NotSetTick = 0;
        private const string ShellTrayWndClass = "Shell_TrayWnd";
        /// <summary>任务栏最小可信高度：比这个还矮说明 explorer 还没重建好（或读到了残影）。</summary>
        private const int MinTaskbarHeight = 24;

        // ---- 状态（全部用 Interlocked / Volatile 访问）----
        /// <summary>最后一次「唤醒」的时刻（Environment.TickCount64）。0 = 从未唤醒过。</summary>
        public static long ResumeTick;

        /// <summary>每进入一轮冷静期 +1。恢复流程按它去重（同一个 epoch 只跑一次）。</summary>
        public static int ResumeEpoch;

        /// <summary>最后一次 PBT_APMSUSPEND 的时刻，仅用于诊断（睡眠时长 = 唤醒时刻 - 它）。</summary>
        public static long SuspendTick;

        /// <summary>本轮冷静期是否来自关键唤醒（阶段时长追加 CriticalExtraMs）。</summary>
        public static bool FromCritical;

        /// <summary>本轮冷静期是否来自用户输入唤醒（PBT_APMRESUMESUSPEND，软期被缩短）。</summary>
        public static bool FromUserInput;

        /// <summary>本轮冷静期实际的软期结束点（默认 CooldownSoftMs，用户输入唤醒时被缩短）。</summary>
        private static int _softEndMs = CooldownSoftMs;

        /// <summary>上一次成功放行探测的时刻（Interlocked，ProbeDue 的配额）。</summary>
        private static long _lastProbeTick = NotSetTick;

        private static long NowMs => Environment.TickCount64;

        /// <summary>是否处于冷静期（硬 / 软 / 慢速都算）。</summary>
        public static bool IsInCooldown => Evaluate(NowMs) != PowerResumeState.Running;

        /// <summary>是否处于慢速期。</summary>
        public static bool IsSlowMode => Evaluate(NowMs) == PowerResumeState.SlowMode;

        /// <summary>
        /// 重活（右键菜单、双击新建设置窗、NOTOPMOST→TOPMOST 重排）是否要延后。
        /// 慢速期**不算**：那时 explorer 已经缓过来了，只是我们自己降频。
        /// </summary>
        public static bool ShouldDeferHeavyUi
        {
            get
            {
                PowerResumeState state = Evaluate(NowMs);
                return state == PowerResumeState.HardCooldown || state == PowerResumeState.SoftCooldown;
            }
        }

        /// <summary>
        /// 按毫秒差算出当前阶段。纯函数（只读几个静态字段），不做任何系统调用之外的 I/O。
        ///
        /// 阶梯：HardCooldown → SoftCooldown → SlowMode → Running，
        /// FromCritical 时每个边界加 CriticalExtraMs。
        /// </summary>
        public static PowerResumeState Evaluate(long nowMs)
        {
            long resumeTick = Interlocked.Read(ref ResumeTick);
            if (resumeTick == NotSetTick) return PowerResumeState.Running; // 从未唤醒：永远正常

            long elapsed = nowMs - resumeTick;
            // 时钟不单调（TickCount64 不会回退，这里只防御测试传入的异常值）
            if (elapsed < 0) return PowerResumeState.Running;

            int extra = Volatile.Read(ref FromCritical) ? CriticalExtraMs : 0;

            long hardEnd = CooldownHardMs + extra;
            // 软期结束点允许被 RESUMESUSPEND 缩短；无论如何不能早于硬期结束
            long softEnd = Volatile.Read(ref _softEndMs) + extra;
            if (softEnd < hardEnd) softEnd = hardEnd;
            long slowEnd = SlowModeMs + (long)extra;

            if (elapsed < hardEnd) return PowerResumeState.HardCooldown;
            if (elapsed < softEnd) return PowerResumeState.SoftCooldown;

            // [硬上限] 无论阶梯算到多长，距最后一次唤醒超过 CooldownMaxMs 一律返回 Running。
            // 这是「防永不恢复」的唯一保险：状态机一旦卡住，最多 30s 后自己回到正常运行。
            // 注意当前配置 CooldownMaxMs(30s) < SlowModeMs(60s)，所以慢速期的实际区间是
            // [softEnd, 30s)；30s 之后无条件 Running。
            if (elapsed >= CooldownMaxMs) return PowerResumeState.Running;

            if (elapsed < slowEnd) return PowerResumeState.SlowMode;
            return PowerResumeState.Running;
        }

        /// <summary>
        /// 软冷静期的探测配额：每 ProbeIntervalMs 最多放行一次。
        /// 只用 Interlocked 记录「上次放行时刻」，抢不到配额的一律返回 false（调用方继续早退）。
        /// </summary>
        public static bool ProbeDue(long nowMs)
        {
            if (Evaluate(nowMs) != PowerResumeState.SoftCooldown) return false;

            long last = Interlocked.Read(ref _lastProbeTick);
            if (nowMs - last < ProbeIntervalMs) return false;

            // 只有 CAS 成功的那一个调用者拿到本次配额
            return Interlocked.CompareExchange(ref _lastProbeTick, nowMs, last) == last;
        }

        /// <summary>
        /// 处理 WM_POWERBROADCAST 的 wParam（以及 SystemEvents.PowerModeChanged 的等价事件）。
        /// **只写时间戳与几个 int 字段**：系统同步广播，任何耗时操作都会拖慢同机其它应用。
        /// </summary>
        public static void OnBroadcast(int wParam)
        {
            switch (wParam)
            {
                case PBT_APMRESUMEAUTOMATIC:
                case PBT_APMRESUMECRITICAL:
                    // 每次恢复都会发 AUTOMATIC（含 remote wake）；CRITICAL 表示是异常掉电之类恢复，
                    // explorer 更要时间，各阶段都加 CriticalExtraMs。
                    EnterCooldown(NowMs, wParam == PBT_APMRESUMECRITICAL);
                    break;

                case PBT_APMRESUMESUSPEND:
                    // 用户按键/鼠标唤醒：用户就在机器旁，软期要缩短。远程唤醒不发它，所以它只能是补充信息。
                    OnUserInputResume(NowMs);
                    break;

                case PBT_APMSUSPEND:
                    // 开始睡眠：此刻 explorer 也在挂起，什么都不做，只留时间戳供诊断。
                    Interlocked.Exchange(ref SuspendTick, NowMs);
                    break;

                default:
                    // PBT_POWERSETTINGCHANGE(0x8013) 及其它与唤醒无关的广播：不处理
                    break;
            }
        }

        private static void EnterCooldown(long now, bool critical)
        {
            bool newEpoch = TryBeginEpoch(now);

            if (critical)
            {
                // 关键唤醒：同一个 epoch 内只「升级」，重复广播不会把 Critical 清掉
                Volatile.Write(ref FromCritical, true);
            }
            else if (newEpoch)
            {
                // 新的一轮唤醒按普通恢复算；同一 epoch 内的重复 AUTOMATIC 保持已有标记
                Volatile.Write(ref FromCritical, false);
            }

            if (newEpoch)
            {
                // 新纪元：软期与探测配额都复位
                Interlocked.Exchange(ref _softEndMs, CooldownSoftMs);
                Interlocked.Exchange(ref _lastProbeTick, NotSetTick);
            }

            Interlocked.Exchange(ref ResumeTick, now);
        }

        private static void OnUserInputResume(long now)
        {
            bool newEpoch = TryBeginEpoch(now);

            Volatile.Write(ref FromUserInput, true);

            // 「把软期缩短」：用户按键唤醒说明用户就在机器旁，面板要尽快恢复完整逻辑。
            // 只改本轮 epoch 的值，下一轮 AUTOMATIC/CRITICAL 开新纪元时复位为 CooldownSoftMs。
            int shortened = UserInputSoftCooldownMs;
            if (newEpoch)
            {
                Interlocked.Exchange(ref _softEndMs, shortened);
                Interlocked.Exchange(ref _lastProbeTick, NotSetTick);
            }
            else
            {
                // 已在冷静期（通常是刚刚的 AUTOMATIC 开的）：只缩短剩余软期，不 +1 epoch。
                // 用 CAS 只降不升，避免与并发的 AUTOMATIC 分支互相覆盖。
                int current = Volatile.Read(ref _softEndMs);
                if (current > shortened) Interlocked.CompareExchange(ref _softEndMs, shortened, current);
            }

            Interlocked.Exchange(ref ResumeTick, now);
        }

        /// <summary>
        /// 判断这次唤醒是不是「新的一轮」，是就 ResumeEpoch+1 并返回 true。
        /// 同一次唤醒的多路广播（WndProc / SystemEvents / AUTOMATIC+SUSPEND）只刷新 ResumeTick。
        /// </summary>
        private static bool TryBeginEpoch(long now)
        {
            long last = Interlocked.Read(ref ResumeTick);
            if (last != NotSetTick && now - last < ResumeDuplicateWindowMs) return false;

            // 抢占「开新纪元」的权利：CompareExchange 失败说明另一线程刚刚先开了纪元，
            // 这次就是重复广播（否则两路广播会让 ResumeEpoch 跳两次、恢复流程跑两遍）。
            if (Interlocked.CompareExchange(ref ResumeTick, now, last) != last) return false;

            Interlocked.Increment(ref ResumeEpoch);
            return true;
        }

        /// <summary>
        /// 等 explorer 的任务栏窗口重建完成：Shell_TrayWnd 存在、尺寸合理、DPI 可读。
        /// 全部 try/catch，任何异常都只返回 false（调用方按失败重试）。
        /// </summary>
        public static bool WaitShellReady()
        {
            try
            {
                IntPtr hTray = FindWindow(ShellTrayWndClass, null);
                if (hTray == IntPtr.Zero) return false;

                if (!GetWindowRect(hTray, out RECT rect)) return false;
                if (rect.right - rect.left <= 0) return false;
                if (rect.bottom - rect.top < MinTaskbarHeight) return false;

                return GetDpiForWindow(hTray) > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>复位全部静态状态（仅供测试/诊断使用）。</summary>
        public static void Reset()
        {
            Interlocked.Exchange(ref ResumeTick, NotSetTick);
            Interlocked.Exchange(ref SuspendTick, NotSetTick);
            Interlocked.Exchange(ref ResumeEpoch, 0);
            Interlocked.Exchange(ref _lastProbeTick, NotSetTick);
            Interlocked.Exchange(ref _softEndMs, CooldownSoftMs);
            Volatile.Write(ref FromCritical, false);
            Volatile.Write(ref FromUserInput, false);
        }

        // ---- P/Invoke（本状态机自己用，只读探测，绝不写窗口）----
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hWnd);
    }
}
