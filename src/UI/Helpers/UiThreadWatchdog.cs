using System;
using System.Threading;

namespace LiteMonitor.src.UI.Helpers
{
    /// <summary>
    /// UI 线程看门狗：在线程池上低频采样「UI 线程的 tick 戳」与墙钟，用来干两件事。
    ///
    /// 一、识别系统睡眠（广播丢失的兜底）。<see cref="Environment.TickCount64"/> 睡眠期间不增长，
    ///     <see cref="DateTime.UtcNow"/> 照走。所以「墙钟走了很久、但 tick 戳几乎没动」就是刚睡过。
    ///     这时补发一次 PBT_APMRESUMEAUTOMATIC，让冷静期状态机补上错过的唤醒。
    ///
    /// 二、识别 UI 线程卡死并按级降级。降级 = 只把 <see cref="ThrottleMs"/> 调成 2000，让
    ///     TaskbarForm.Tick 早退；**绝不 Stop 定时器**（停了就没人恢复，见规格 F7 的理由）。
    ///
    /// 必须用线程池定时器：WinForms Timer 跑在被监视的 UI 线程上，UI 一卡它自己也不跑，
    /// 等于用被监视者去监视自己。
    /// </summary>
    public static class UiThreadWatchdog
    {
        // ---- 采样与阈值 ----
        /// <summary>线程池采样间隔。</summary>
        public const int PollMs = 1000;
        /// <summary>超过这个滞后只记日志，不降级（偶发一次大 GC 很正常）。</summary>
        public const int WarnMs = 1000;
        /// <summary>超过这个滞后开始计「卡顿次数」。</summary>
        public const int DegradeMs = 3000;
        /// <summary>连续这么多次超 DegradeMs 才真正降级（单次抖动不降）。</summary>
        public const int DegradeStrikes = 2;
        /// <summary>超过这个滞后直接强制降级，不等次数。</summary>
        public const int CriticalMs = 10000;
        /// <summary>连续这么多次采样正常才解除降级。</summary>
        public const int RecoverProbes = 10;
        /// <summary>降级期间的 Tick 节流间隔（由调用方读 ThrottleMs 自行早退）。</summary>
        public const int ThrottleValueMs = 2000;

        /// <summary>墙钟比 tick 戳多走这么多，才考虑「是不是睡过了」。</summary>
        private const long SleepWallThresholdMs = 5000;
        /// <summary>睡眠判据的另一半：tick 戳的推进必须小于这个值。</summary>
        private const long SleepRunThresholdMs = 500;

        /// <summary>
        /// UI 线程最后一次 tick 的时刻（Environment.TickCount64）。
        /// 由 TaskbarForm.Tick 每帧 <c>Interlocked.Exchange(ref UiThreadWatchdog.LastTickStamp, now)</c> 写入。
        /// 0 表示还没跑过 tick（例如任务栏面板未开启），此时不做卡顿判定。
        /// </summary>
        public static long LastTickStamp;

        private static readonly object _sync = new();

        private static System.Threading.Timer? _timer;

        // 上一次采样值（run = TickCount64，wall = UTC 毫秒）
        private static long _prevRun;
        private static long _prevWall;
        private static bool _hasPrev;

        // 连续超 DegradeMs 的次数 / 降级后连续正常的次数
        private static int _degradeStrikes;
        private static int _goodProbes;

        private static volatile bool _degraded;

        /// <summary>是否处于降级状态（Tick 应节流）。</summary>
        public static bool IsDegraded => _degraded;

        /// <summary>降级时返回 2000，正常时返回 0。调用方据此决定是否早退，不要自己判断间隔。</summary>
        public static int ThrottleMs => _degraded ? ThrottleValueMs : 0;

        /// <summary>
        /// 惰性启动。重复调用无副作用。订阅/创建失败只吞掉，绝不影响主流程。
        /// </summary>
        public static void Start()
        {
            try
            {
                lock (_sync)
                {
                    if (_timer != null) return;

                    // 首帧只建基线，所以第一次回调不做任何判定（见 ProbeOnce）
                    _hasPrev = false;
                    _timer = new System.Threading.Timer(OnTimer, null, PollMs, PollMs);
                }
            }
            catch
            {
                _timer = null;
            }
        }

        /// <summary>停止并释放定时器（退出清理用）。</summary>
        public static void Stop()
        {
            try
            {
                System.Threading.Timer? timer;
                lock (_sync)
                {
                    timer = _timer;
                    _timer = null;
                    _hasPrev = false;
                }
                timer?.Dispose();
            }
            catch { }
        }

        private static void OnTimer(object? state)
        {
            // 线程池回调里绝不能让异常冒出去：未捕获异常会直接结束进程
            try
            {
                ProbeOnce(Environment.TickCount64, NowWallMs());
            }
            catch { }
        }

        private static long NowWallMs() => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;

        /// <summary>
        /// 执行一次采样判定。**时间由调用方显式给出**，不读内部时钟，因此回归测试无需 sleep。
        ///
        /// 第一次调用只建立基线（返回后 IsDegraded 不变），从第二次起按两次采样的差值判定。
        /// 全程不抛异常。
        /// </summary>
        /// <param name="nowRunMs">当前 Environment.TickCount64（睡眠期间不增长）。</param>
        /// <param name="nowWallMs">当前 UTC 毫秒（睡眠期间照走）。</param>
        public static void ProbeOnce(long nowRunMs, long nowWallMs)
        {
            string? log = null;
            bool sleepDetected = false;

            try
            {
                lock (_sync)
                {
                    if (!_hasPrev)
                    {
                        // 基线帧：只记下本轮采样起点，不做任何判定
                        _prevRun = nowRunMs;
                        _prevWall = nowWallMs;
                        _hasPrev = true;
                        return;
                    }

                    long runDelta = nowRunMs - _prevRun;
                    long wallDelta = nowWallMs - _prevWall;

                    _prevRun = nowRunMs;
                    _prevWall = nowWallMs;

                    // 负差值只可能来自测试传入的乱序时间，直接当噪声忽略
                    if (runDelta < 0) runDelta = 0;
                    if (wallDelta < 0) wallDelta = 0;

                    // ---- 1. 先判睡眠：墙钟大幅前进、tick 戳几乎没动 ----
                    if (wallDelta > SleepWallThresholdMs && runDelta < SleepRunThresholdMs)
                    {
                        // 广播可能丢了（休眠/远程唤醒），补发一次唤醒，让冷静期重新计时
                        sleepDetected = true;
                        _degradeStrikes = 0;
                        _goodProbes = 0;
                        log = "[UI-STALL] 检测到系统睡眠 wallDelta=" + wallDelta + "ms runDelta=" + runDelta + "ms，补发 RESUME";
                    }
                    else
                    {
                        // ---- 2. UI 线程滞后 = 距最后一次 Tick 的时间 ----
                        long stamp = Interlocked.Read(ref LastTickStamp);
                        // 0 = 还没有任何 Tick（任务栏面板没开），此时不具备判定条件
                        long uiLag = stamp == 0 ? 0 : nowRunMs - stamp;
                        if (uiLag < 0) uiLag = 0;

                        if (stamp != 0)
                        {
                            if (uiLag > CriticalMs)
                            {
                                // 严重滞后：既记日志也立刻强制降级，不等连续次数
                                SetDegraded(true);
                                _degradeStrikes = 0;
                                _goodProbes = 0;
                                log = "[UI-STALL] UI 线程卡顿超过临界值 uiLag=" + uiLag + "ms，强制降级";
                            }
                            else if (uiLag > DegradeMs)
                            {
                                _degradeStrikes++;
                                _goodProbes = 0;
                                if (_degradeStrikes >= DegradeStrikes)
                                {
                                    SetDegraded(true);
                                    log = "[UI-STALL] UI 线程连续 " + _degradeStrikes + " 次滞后 uiLag=" + uiLag + "ms，降级节流";
                                }
                            }
                            else if (uiLag > WarnMs)
                            {
                                // 只记录，不降级，也不清掉已有的计次
                                log = "[UI-STALL] UI 线程滞后 uiLag=" + uiLag + "ms（仅警告）";
                            }
                            else
                            {
                                // 正常帧
                                log = OnHealthySample();
                            }
                        }
                    }
                }

                // ---- 3. 锁外做副作用：日志与广播都可能涉及 I/O / 跨线程，不要占着锁 ----
                if (sleepDetected)
                {
                    try { PowerResumeMonitor.OnBroadcast(PowerResumeMonitor.PBT_APMRESUMEAUTOMATIC); }
                    catch { }
                }

                if (log != null) UiWidthLog.Note(log);
            }
            catch
            {
                // 最后一道保险：任何意外都不外抛
            }
        }

        /// <summary>
        /// 一次「正常帧」的记账：清掉连续卡顿计次；降级期间攒够 RecoverProbes 次就解除。
        /// 返回需要写的日志文本（null 表示不用记）。
        /// **本方法在锁内被调用**，所以不在这里做文件 I/O，只把结果交给锁外的调用方写。
        /// </summary>
        private static string? OnHealthySample()
        {
            _degradeStrikes = 0;

            if (!_degraded)
            {
                _goodProbes = 0;
                return null;
            }

            _goodProbes++;
            if (_goodProbes < RecoverProbes) return null;

            SetDegraded(false);
            _goodProbes = 0;
            return "[UI-STALL] UI 线程连续 " + RecoverProbes + " 次正常，解除降级";
        }

        private static void SetDegraded(bool value)
        {
            if (_degraded == value) return;
            _degraded = value;
        }

        /// <summary>复位全部采样与降级状态（仅供测试/诊断）。</summary>
        public static void Reset()
        {
            try
            {
                lock (_sync)
                {
                    _hasPrev = false;
                    _prevRun = 0;
                    _prevWall = 0;
                    _degradeStrikes = 0;
                    _goodProbes = 0;
                    _degraded = false;
                    Interlocked.Exchange(ref LastTickStamp, 0);
                }
            }
            catch { }
        }
    }
}
