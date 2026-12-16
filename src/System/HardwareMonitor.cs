using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.InteropServices; // ★★★ 新增：引用用于内存修剪的库
using System.Reflection; // ★★★ 新增：用于反射关闭历史记录
using LibreHardwareMonitor.Hardware;
using LiteMonitor.src.Core;
using System.Linq;
using System.Threading;

namespace LiteMonitor.src.SystemServices
{
    public sealed class HardwareMonitor : IDisposable
    {
        #region Singleton & Events
        public static HardwareMonitor? Instance { get; private set; }
        public event Action? OnValuesUpdated;
        #endregion

        #region Private Fields
        private readonly Settings _cfg;
        private readonly Computer _computer;
        private readonly object _lock = new object();

        // 拆分出的子服务
        private readonly SensorMap _sensorMap;
        private readonly NetworkManager _networkManager;
        private readonly DiskManager _diskManager;
        private readonly FpsCounter _fpsCounter;
        private readonly DriverInstaller _driverInstaller;
        private readonly HardwareValueProvider _valueProvider;

        // 性能计数器管理器
        private readonly PerformanceCounterManager _perfCounterManager;

        private readonly Dictionary<string, float> _lastValidMap = new();
        
        // 状态标记 (防止并发重载)
        private volatile bool _isReloading = false;
        private volatile bool _isOpening = false;
        private bool _gpuMapRepairAttempted = false;
        // [渐进刷新] 正在后台采样的通道位掩码（访问须持 _lock）；采样轮互斥门；GPU 传感器映射待修复。
        // 这些都是值类型字段：部分回归用未初始化对象反射构造 HardwareMonitor，不能新增引用类型字段。
        private int _activeLanes;
        private int _updateCycleGate;
        private bool _gpuMapRepairPending;

        // 计时器相关
        private long _tickCounter = 0;
        private double _secondAccumulator = 0;
        private long _secondsCounter = 0;
        private DateTime _lastTrafficTime = DateTime.Now;
        #endregion

        #region Public Properties
        // [新增] 允许 UI 层访问原始硬件树（用于硬件信息面板）
        public IComputer ComputerInstance => _computer;
        public object SyncLock => _lock;
        #endregion

        #region Constructor
        public HardwareMonitor(Settings cfg)
        {
            _cfg = cfg;
            Instance = this;

            // 1. 初始化 Computer
            _computer = new Computer()
            {
                // ★★★ 修正：强制开启 CPU ★★★
                // 必须始终为 true。如果依赖 IsAnyEnabled("")，当用户未开启任何 CPU 监控项时，
                // LHM 将不会初始化 CPU 节点。后续即使通过热切换开启了风扇监控，
                // 由于 RefreshHardwareConfig 仅切换 IsControllerEnabled 而不更新 IsCpuEnabled，
                // 依然无法读取到依赖 CPU 节点的传感器数据。
                IsCpuEnabled = true, 
                
                IsGpuEnabled = true,
                IsMemoryEnabled = true,
                IsNetworkEnabled = true,
                // 存储节点按设置开关决定：第三方 DiskInfoToolkit 的设备监听线程
                // 会在非常规 SMART 属性上空引用崩溃（上游 #664/#582/#579），
                // 关掉后不再初始化 storage，磁盘温度/SMART 指标随之失效。
                IsStorageEnabled = _cfg.StorageMonitorEnabled,
                IsMotherboardEnabled = true,
                
                // ★★★ 优化 T0：动态开启控制器扫描 ★★★
                // 默认关闭以避免 USB 冲突，仅当需要风扇/水泵时开启
                IsControllerEnabled = ShouldEnableController(), 

                // 开启电池监控
                IsBatteryEnabled = true,

                // 顺便确保 PSU 也关闭（通常不需要监控电源模块，除非是高端 Corsair 电源）
                IsPsuEnabled = false
            };

            // ★★★ [新增] 1. 初始化计数器管理器 (必须在 ValueProvider 之前) ★★★
            _perfCounterManager = new PerformanceCounterManager();

            // 2. 初始化服务
            _sensorMap = new SensorMap();
            _networkManager = new NetworkManager(_perfCounterManager);
            _diskManager = new DiskManager();
            _driverInstaller = new DriverInstaller(cfg, ReloadComputerSafe, ReleaseComputerForDriverInstall);
            _fpsCounter = new FpsCounter(_driverInstaller); // <--- 新增

            // ★★★ [修改] 2. 将 Manager 注入给 ValueProvider ★★★
            _valueProvider = new HardwareValueProvider(
                _computer, 
                cfg, 
                _sensorMap, 
                _networkManager, 
                _diskManager, 
                _fpsCounter, 
                _perfCounterManager, 
                _lock, 
                _lastValidMap
                , IsLaneActive
            );

            // 3. 异步启动 (唯一优化：不卡UI)
            InitializeAsync();
        }
        #endregion

        #region Public Methods

        public float? Get(string key)
        {
            return _isOpening ? _valueProvider.GetStartupValue(key) : _valueProvider.GetValue(key);
        }

        public string GetNetworkIP() => _networkManager.GetCurrentIP();

        /// <summary>
        /// 获取每核心 CPU 负载（0-100，按核心顺序）。无数据返回 null。
        /// </summary>
        public float[]? GetCpuCoreLoads() => _valueProvider.GetCpuCoreLoads();

        /// <summary>
        /// 读取系统内存状态快照（物理 / 提交 / 虚拟），供「已提交」「虚拟内存」文本指标使用。
        /// 每次调用直接查询系统接口，不持有监控锁，失败返回 IsValid == false 的快照。
        /// </summary>
        public MemoryStatusSnapshot GetMemoryStatus() => _perfCounterManager.GetMemoryStatus();

        // ★★★ 新增：允许主程序手动触发驱动检查 (用于解决启动弹窗冲突) ★★★
        public Task SmartCheckDriver() => _driverInstaller.SmartCheckDriver();

        // ★★★ [新增] 动态刷新硬件配置 (热切换) ★★★
        public void RefreshHardwareConfig()
        {
            // 1. 计算期望状态
            bool targetState = ShouldEnableController();

            // 2. 检查当前状态 (无需加锁，bool读写原子且 IsControllerEnabled 只是个属性)
            bool currentState = _computer.IsControllerEnabled;

            // 3. 如果状态一致，无需操作
            if (targetState == currentState) return;

            // ★★★ [需求变更] 关闭风扇/水泵不需要重载，仅首次开启时重载 ★★★
            // 避免关闭监控项时触发重载导致软件短暂卡顿或设备重连
            // 如果当前已开启 (true) 且目标是关闭 (false)，则保持开启状态，不执行重载
            if (currentState && !targetState)
            {
                System.Diagnostics.Debug.WriteLine($"[HotSwap] Controller disable requested but ignored to avoid reload (Latch Mode).");
                return;
            }

            // 4. 状态变更 (False -> True)，触发异步重载
            System.Diagnostics.Debug.WriteLine($"[HotSwap] Controller State Change: {currentState} -> {targetState}");

            // Fire-and-forget 异步任务，避免阻塞 UI
            Task.Run(() =>
            {
                // 更新配置属性
                _computer.IsControllerEnabled = targetState;

                // 触发安全重载
                // 由于 ReloadComputerSafe 全程持有 _lock，
                // 而 UpdateAll 和 GetValue 都改用了 TryEnter，
                // 所以这里会独占 _lock 几秒钟，期间 UI 不会卡死（只会显示空数据）。
                ReloadComputerSafe();
            });
        }

        /// <summary>某个采样通道是否正在后台采样。取值层据此返回上一帧有效值，避免读到半更新传感器。</summary>
        public bool IsLaneActive(HardwareUpdateLane lane)
        {
            int bit = 1 << (int)lane;
            return (Volatile.Read(ref _activeLanes) & bit) != 0;
        }

        /// <summary>同步全量刷新（测试/启动兜底用），等待所有采样通道完成后再返回并通知一次。</summary>
        public void UpdateAll() => RunUpdateAll(waitForLanes: true);

        /// <summary>
        /// [渐进刷新] 启动一轮后台采样后立即返回：7 条通道各自在独立 Task 更新，
        /// 任一通道完成（或异常）就立刻触发 OnValuesUpdated，界面无需等所有硬件返回。
        /// </summary>
        public void UpdateAllProgressive() => RunUpdateAll(waitForLanes: false);

        private void RunUpdateAll(bool waitForLanes)
        {
            if (_isOpening) return;
            if (Interlocked.Exchange(ref _updateCycleGate, 1) == 1) return;
            try
            {
                // 1. 更新时间与需求
                double timeDelta = UpdateTiming();
                var requirements = CheckUpdateRequirements();
                bool isSlowScanTick = (_secondsCounter % 3 == 0); // 3秒一次 (慢速扫描)
                bool needDiskBgScan = (_secondsCounter % 10 == 0); // 10秒一次 (磁盘后台扫描)
                var tasks = new List<Task>(8);

                lock (_lock)
                {
                    if (_activeLanes == 0)
                    {
                        _valueProvider.OnUpdateTickStarted();
                        // 每十分钟兜底重建后，同步取值缓存，避免继续使用旧传感器对象。
                        if (_sensorMap.EnsureFresh(_computer, _cfg))
                            _valueProvider.PreCacheAllSensors(_sensorMap);
                        if (_gpuMapRepairPending)
                        {
                            _gpuMapRepairPending = false;
                            try { RepairGpuSensorMap(); } catch { }
                        }
                    }
                    else
                    {
                        // 有通道还在上一轮采样：只清本帧缓存，不重建映射/预热，避免和正在写的传感器打架。
                        _valueProvider.OnUpdateTickStarted(allowRebuild: false);
                    }

                    var cpuDevices = new List<IHardware>();
                    var gpuDevices = new List<IHardware>();
                    var memDevices = new List<IHardware>();
                    var batDevices = new List<IHardware>();
                    var netDevices = new List<IHardware>();
                    var diskDevices = new List<IHardware>();
                    var moboDevices = new List<IHardware>();

                    foreach (var hw in _computer.Hardware)
                    {
                        if (hw.HardwareType == HardwareType.Cpu && requirements.NeedCpu) { cpuDevices.Add(hw); continue; }

                        // [Fix #290] 显卡防闪退保护：双显卡切换时 Update 可能抛出异常
                        if (IsGpu(hw) && requirements.NeedGpu)
                        {
                            if (requirements.ForceAll || ShouldUpdateGpuHardware(hw)) gpuDevices.Add(hw);
                            continue;
                        }

                        if (hw.HardwareType == HardwareType.Memory && requirements.NeedMem) { memDevices.Add(hw); continue; }
                        if (hw.HardwareType == HardwareType.Battery && requirements.NeedBat) { batDevices.Add(hw); continue; }
                        if (hw.HardwareType == HardwareType.Network && requirements.NeedNet) { netDevices.Add(hw); continue; }
                        if (hw.HardwareType == HardwareType.Storage && requirements.NeedDisk) { diskDevices.Add(hw); continue; }

                        // 递归更新主板 (Motherboard / SuperIO)：每 3 秒一次，减少 I/O 阻塞
                        if (IsMoboOrCooler(hw) && requirements.NeedMobo)
                        {
                            if (isSlowScanTick) moboDevices.Add(hw);
                            continue;
                        }
                    }

                    void StartLane(HardwareUpdateLane lane, List<IHardware> devices)
                    {
                        if (devices.Count == 0) return;
                        int bit = 1 << (int)lane;
                        // 同一通道上一轮还没结束：跳过，避免同一硬件被并发 Update
                        if ((_activeLanes & bit) != 0) return;
                        _activeLanes |= bit;
                        tasks.Add(Task.Run(() => RunLane(lane, devices, timeDelta, isSlowScanTick, needDiskBgScan)));
                    }

                    StartLane(HardwareUpdateLane.Cpu, cpuDevices);
                    StartLane(HardwareUpdateLane.Gpu, gpuDevices);
                    StartLane(HardwareUpdateLane.Memory, memDevices);
                    StartLane(HardwareUpdateLane.Battery, batDevices);
                    StartLane(HardwareUpdateLane.Network, netDevices);
                    StartLane(HardwareUpdateLane.Storage, diskDevices);
                    StartLane(HardwareUpdateLane.Mobo, moboDevices);
                }

                // 任务错峰执行 (调用 SystemOptimizer)
                SystemOptimizer.RunMaintenanceTasks(_secondsCounter);

                if (waitForLanes && tasks.Count > 0)
                {
                    try { Task.WaitAll(tasks.ToArray()); } catch { }
                }
                else if (tasks.Count == 0)
                {
                    InvokeValuesUpdated();
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _updateCycleGate, 0);
            }
        }

        /// <summary>单条采样通道：不持全局 _lock 执行硬件更新，完成后清位并立即通知界面重绘。</summary>
        private void RunLane(HardwareUpdateLane lane, List<IHardware> devices, double timeDelta, bool isSlowScanTick, bool needDiskBgScan)
        {
            bool repairGpu = false;
            bool needReload = false;
            try
            {
                switch (lane)
                {
                    case HardwareUpdateLane.Cpu:
                    case HardwareUpdateLane.Memory:
                    case HardwareUpdateLane.Battery:
                        foreach (var hw in devices)
                        {
                            try { hw.Update(); }
                            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[{lane} Error] Update failed: {ex.Message}"); }
                        }
                        break;

                    case HardwareUpdateLane.Gpu:
                        foreach (var hw in devices)
                        {
                            try
                            {
                                hw.Update();
                                if (ShouldRepairGpuSensorMap()) repairGpu = true;
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine($"[GPU Error] Update failed: {ex.Message}");
                                needReload = true;
                            }
                        }
                        break;

                    case HardwareUpdateLane.Network:
                        foreach (var hw in devices)
                        {
                            try { _networkManager.ProcessUpdate(hw, _cfg, timeDelta, isSlowScanTick); }
                            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Network Error] Update failed: {ex.Message}"); }
                        }
                        break;

                    case HardwareUpdateLane.Storage:
                        foreach (var hw in devices)
                        {
                            try { _diskManager.ProcessUpdate(hw, _cfg, isSlowScanTick, needDiskBgScan); }
                            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Disk Error] Update failed: {ex.Message}"); }
                        }
                        break;

                    case HardwareUpdateLane.Mobo:
                        foreach (var hw in devices)
                        {
                            try { UpdateWithSubHardware(hw); }
                            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Mobo Error] Update failed: {ex.Message}"); }
                        }
                        break;
                }
            }
            finally
            {
                lock (_lock)
                {
                    _activeLanes &= ~(1 << (int)lane);
                    if (repairGpu && !needReload)
                    {
                        // 所有通道都空闲时才能安全重建/预热传感器映射；否则延后到下一轮空闲时处理。
                        if (_activeLanes == 0)
                        {
                            try { RepairGpuSensorMap(); } catch { }
                        }
                        else
                        {
                            _gpuMapRepairPending = true;
                        }
                    }
                }
                if (needReload) ScheduleHardwareReload();
                InvokeValuesUpdated();
            }
        }

        private void InvokeValuesUpdated()
        {
            try { OnValuesUpdated?.Invoke(); } catch { }
        }

        /// <summary>[Fix #290] 硬件故障自动恢复：延迟 2 秒重载，给硬件切换留出缓冲时间。</summary>
        private void ScheduleHardwareReload()
        {
            if (_isReloading) return;
            _isReloading = true;
            System.Diagnostics.Debug.WriteLine("[HardwareMonitor] Hardware change detected, triggering reload...");
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(2000);
                    ReloadComputerSafe();
                }
                finally
                {
                    _isReloading = false;
                }
            });
        }

        /// <summary>等待所有采样通道结束（关闭/重载/释放硬件前调用），超时返回 false。</summary>
        private bool WaitForLanesIdle(int timeoutMs)
        {
            int waited = 0;
            while (true)
            {
                lock (_lock)
                {
                    if (_activeLanes == 0) return true;
                }
                if (waited >= timeoutMs) return false;
                Thread.Sleep(10);
                waited += 10;
            }
        }

        public void CleanMemory(Action<int>? onProgress = null) => SystemOptimizer.CleanMemory(onProgress);

        public void Dispose()
        {
            // 先等后台采样通道结束，避免在硬件库 Update 未返回时 Close 造成崩溃。
            WaitForLanesIdle(5000);
            // ★★★ 核心修复：加锁！防止与正在运行的 UpdateAll() 冲突 ★★★
            lock (_lock)
            {
                try 
                {
                    // 将 Close 操作放入锁内，确保此时 UpdateAll 不在运行
                    _computer.Close(); 
                }
                catch (Exception ex)
                {
                    // 吞掉关闭时的异常，防止弹窗报错困扰用户
                    System.Diagnostics.Debug.WriteLine($"Dispose Error: {ex.Message}");
                }
            }

            _valueProvider.Dispose();
            _perfCounterManager.Dispose(); // ★★★ [新增] 释放计数器资源 ★★★
            _fpsCounter.Dispose(); // <--- 新增
            _networkManager.ClearCache();
            _diskManager.ClearCache(); // 漏掉的，补上
        }
        #endregion

        #region Private Helpers (Logic)

        private void InitializeAsync()
        {
            Task.Run(async () =>
            {
                _isOpening = true;
                try
                {
                    // ★★★ [新增] 启动计数器预热 (不阻塞主 UI) ★★★
                    _perfCounterManager.InitializeAsync();

                    lock (_lock)
                    {
                        // LHM 打开双 Nvidia 显卡时可能很慢。启动阶段 Get() 已改走性能计数器兜底，
                        // 这里继续加锁只会让设置页等硬件树稳定，不会拖住 CPU/MEM/DISK 首屏数据。
                        _computer.Open();
                        WarmUpMotherboardSensors();
                        WarmUpBatterySensors();

                        // 仅在启用 GPU 监控或网页服务时预热显卡，确保延迟出现的传感器能进入映射。
                        _sensorMap.Rebuild(_computer, _cfg);
                        
                        // ★★★ [新增] 静态化预热：将所有传感器对象存入 Provider 缓存 ★★★
                        _valueProvider.PreCacheAllSensors(_sensorMap);
                    }

                    _isOpening = false;

                    // 首轮缓存就绪后再做历史记录禁用和内存整理，避免延后第一屏数据。
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(3000);

                        lock (_lock)
                        {
                            DisableSensorHistory();
                        }

                        // 优化 T1：启动后大扫除
                        GC.Collect(2, GCCollectionMode.Forced, true, true);
                        SystemOptimizer.TrimWorkingSet();
                    });
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Init Error: {ex.Message}");
                }
                finally
                {
                    _isOpening = false;
                }
            });
        }

        // ★★★ [新增] 动态判断是否需要开启控制器 ★★★
        private bool ShouldEnableController()
        {
            // 检查是否开启了任何需要读取外部控制器的监控项。
            // 主板温度走 Motherboard/SuperIO 硬件树，不应该因此打开 Controller 扫描。
            if (_cfg.IsAnyEnabled("CPU.Fan")) return true;
            if (_cfg.IsAnyEnabled("CPU.Pump")) return true;
            if (_cfg.IsAnyEnabled("CASE.Fan")) return true;
            return false;
        }

        private void WarmUpMotherboardSensors()
        {
            // 主板硬件树本来就是常开。启动时预热一次，保证主板温度即使暂未显示，
            // 也能在 SensorMap.Rebuild 阶段完成有效映射，后续打开显示项可直接读缓存。
            foreach (var hw in _computer.Hardware)
            {
                if (IsMotherboardSensorHardware(hw))
                {
                    try { UpdateWithSubHardware(hw); }
                    catch { }
                }
            }
        }

        private void WarmUpBatterySensors()
        {
            // 电池传感器在新版硬件库中可能需要先 Update 才会稳定暴露数值。
            // 只预热 Battery，避免恢复启动时全硬件 Update 带来的多显卡/磁盘卡顿。
            foreach (var hw in _computer.Hardware)
            {
                if (hw.HardwareType == HardwareType.Battery)
                {
                    try { hw.Update(); }
                    catch { }
                }
            }
        }

        private double UpdateTiming()
        {
            // 1. 统一心跳计数 (假设 UpdateAll 约 1秒调用一次)
            _tickCounter++;
            
            // 2. 计算精确时间差 (仅用于网速计算)
            DateTime now = DateTime.Now;
            double timeDelta = (now - _lastTrafficTime).TotalSeconds;
            _lastTrafficTime = now;
            if (timeDelta > 5.0) timeDelta = 0; // 防止休眠唤醒后的数据突刺

            // ★★★ [智能处理] 刷新率自适应逻辑 ★★★
            // 无论 UpdateAll 是 300ms 调一次还是 2s 调一次，
            // 我们都将时间累加，直到凑满 1秒，才增加 _secondsCounter。
            // 这样后续的 % 60, % 600 逻辑就是基于"真实时间"，而非"调用次数"。
            _secondAccumulator += timeDelta;
            while (_secondAccumulator >= 1.0)
            {
                _secondAccumulator -= 1.0;
                _secondsCounter++;
            }

            return timeDelta;
        }

        private (bool ForceAll, bool NeedCpu, bool NeedGpu, bool NeedMem, bool NeedNet, bool NeedDisk, bool NeedBat, bool NeedMobo, double TimeDelta) CheckUpdateRequirements()
        {
            // === [优化开始] 精细化判断更新需求 ===
        
            // 1. 获取计数器状态
            bool useCounter = _cfg.UseWinPerCounters && _perfCounterManager.IsInitialized;
            
            // ★★★ [优化] 全量更新判断 ★★★
            // 如果开启了 WebServer，则需要强制更新所有硬件，因为网页端可能会查看主界面未开启的项目
            bool forceAll = _cfg.WebServerEnabled;

            // 2. CPU: 总是需要 (因为 LHM 要读温度)
            bool needCpu = forceAll || _cfg.IsAnyEnabled("CPU");
            
            // 3. 显卡: 总是需要
            bool needGpu = forceAll || _cfg.IsAnyEnabled("GPU");
            
            // 4. ★★★ [优化 1] 内存: 如果走了计数器，就不需要 LHM 轮询了 ★★★
            bool needMem = forceAll || (_cfg.IsAnyEnabled("MEM") && !useCounter);
            
            // 5. 网络: 保持不变
            bool needNet = forceAll || _cfg.IsAnyEnabled("NET") || _cfg.IsAnyEnabled("DATA");
            
            // 7. 电池: 只有在开启时才更新
            bool needBat = forceAll || _cfg.IsAnyEnabled("BAT");

            // 6. ★★★ [优化 2] 磁盘: 智能判断 ★★★
            // 只有当 (没开计数器 OR 指定了特定盘 OR 需要看温度) 时，才需要 LHM 介入
            bool needDiskTemp = _cfg.IsAnyEnabled("DISK.Temp");
            bool hasSpecificDisk = !string.IsNullOrEmpty(_cfg.PreferredDisk);
            bool needDiskSpeed = _cfg.IsAnyEnabled("DISK") && (!useCounter || hasSpecificDisk);
            // [多硬盘] 勾选了 DISK2.* 之类的额外盘项时，即使走性能计数器也必须让 LHM 采集，
            // 否则 ProcessUpdate 根本不会被调用，额外盘永远没有读数。
            bool needExtraDisk = MultiDeviceKeys.HasEnabledExtraItems(_cfg, "DISK");
            bool needDisk = forceAll || needDiskSpeed || needDiskTemp || needExtraDisk;

            // 判断主板更新需求
            bool needMobo = forceAll ||
                _cfg.IsAnyEnabled("MOBO") ||
                _cfg.IsAnyEnabled("CPU.Fan") ||
                _cfg.IsAnyEnabled("CPU.Pump") ||
                _cfg.IsAnyEnabled("CASE.Fan");
            
            return (forceAll, needCpu, needGpu, needMem, needNet, needDisk, needBat, needMobo, 0);
        }

        private void ReloadComputerSafe()
        {
            try
            {
                // 必须在没有采样通道运行时才能关闭并重开硬件树。
                if (!WaitForLanesIdle(5000)) return;
                lock (_lock)
                {
                    // 1. 清理业务缓存
                    _networkManager.ClearCache();
                    _diskManager.ClearCache();
                    _sensorMap.Clear();
                    _gpuMapRepairAttempted = false;
                    
                    _valueProvider.ClearCache();
                    
                    // 清理扫描器缓存
                    HardwareScanner.ClearCache();

                    // 2. 清理字符串池
                    UIUtils.ClearStringPool();

                    // 3. 关闭旧硬件服务
                    if (_computer != null)
                    {
                        _computer.Accept(new HardwareVisitor(h => { }));
                        _computer.Close();
                        // ★★★ 核心修复：手动清空硬件列表 ★★★
                        // LHM 的 Close() 不会清空列表，必须手动 Clear，否则再次 Open 会追加重复硬件
                        _computer.Hardware.Clear();
                    }
                    
                    _computer.Open();
                    WarmUpMotherboardSensors();
                    WarmUpBatterySensors();

                    DisableSensorHistory();

                    // 建图包含显卡更新，必须与正常采集、硬件关闭保持在同一把锁内。
                    _sensorMap.Rebuild(_computer, _cfg);
                    _valueProvider.PreCacheAllSensors(_sensorMap);
                }

                // 4. 优化 T1：重置后再次修剪内存
                GC.Collect();
                SystemOptimizer.TrimWorkingSet();
            }
            catch { }
        }

        private void ReleaseComputerForDriverInstall()
        {
            try
            {
                if (!WaitForLanesIdle(5000)) return;
                lock (_lock)
                {
                    _networkManager.ClearCache();
                    _diskManager.ClearCache();
                    _sensorMap.Clear();
                    _gpuMapRepairAttempted = false;
                    _valueProvider.ClearCache();
                    HardwareScanner.ClearCache();

                    try
                    {
                        _computer.Accept(new HardwareVisitor(h => { }));
                        _computer.Close();
                        _computer.Hardware.Clear();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[DriverInstaller] 释放硬件监控失败: {ex.Message}");
                    }
                }
            }
            catch { }
        }

        // =========================================================
        // ★★★ 核心修复：禁用所有传感器的历史记录 ★★★
        // 这将阻止 LibreHardwareMonitor 在内存中保留 24 小时的数据缓存
        // =========================================================
        private void DisableSensorHistory()
        {
            try { _computer.Accept(new DisableHistoryVisitor()); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MemoryFix] Failed: {ex.Message}"); }
        }

        // 递归更新子硬件，确保 SuperIO 刷新
        private void UpdateWithSubHardware(IHardware hw)
        {
            hw.Update();
            foreach (var sub in hw.SubHardware) UpdateWithSubHardware(sub);
        }

        private static bool IsGpu(IHardware hw)
        {
            return hw.HardwareType == HardwareType.GpuNvidia || 
                   hw.HardwareType == HardwareType.GpuAmd || 
                   hw.HardwareType == HardwareType.GpuIntel;
        }

        private bool ShouldUpdateGpuHardware(IHardware hw)
        {
            var activeGpu = _sensorMap.CachedGpu;
            if (activeGpu == null) return true;

            // 用户手动选择首选显卡时，严格只刷新该显卡，避免改变既有行为。
            if (_sensorMap.HasExplicitGpuSelection)
            {
                // [多显卡] 例外：用户勾选了 GPU2.* 之类的额外显卡项时，那几张卡也要刷新。
                return ReferenceEquals(hw, activeGpu) || IsExtraGpuEnabled(hw);
            }

            // 自动模式下，除默认显卡外，也刷新实际承载 GPU.* / GPU2.* 指标的硬件。
            return ReferenceEquals(hw, activeGpu) ||
                   _sensorMap.IsMappedGpuSensorHardware(hw) ||
                   IsExtraGpuEnabled(hw);
        }

        /// <summary>
        /// [多显卡] 该显卡是否属于「已勾选」的额外显卡（GPU2 / GPU3 …）。
        /// 未勾选时一律返回 false，默认配置下不产生任何额外刷新开销。
        /// </summary>
        private bool IsExtraGpuEnabled(IHardware hw)
        {
            var enabled = MultiDeviceKeys.GetEnabledDeviceIndexes(_cfg, "GPU");
            if (enabled.Count == 0) return false;

            var extras = _sensorMap.ExtraGpus;
            for (int i = 0; i < extras.Count; i++)
            {
                if (ReferenceEquals(extras[i], hw)) return enabled.Contains(i + 1);
            }
            return false;
        }

        private bool ShouldRepairGpuSensorMap()
        {
            if (_gpuMapRepairAttempted || !_cfg.IsAnyEnabled("GPU")) return false;

            if (IsEnabledGpuSensorMissing("GPU.Load")) return true;
            if (IsEnabledGpuSensorMissing("GPU.Temp")) return true;
            if (IsEnabledGpuSensorMissing("GPU.Fan")) return true;

            if (_cfg.IsAnyEnabled("GPU.VRAM") &&
                !HasMappedSensor("GPU.VRAM.Used") &&
                !HasMappedSensor("GPU.VRAM.Total") &&
                !HasMappedSensor("GPU.VRAM.Load"))
            {
                return true;
            }

            return false;
        }

        private bool IsEnabledGpuSensorMissing(string key)
        {
            return _cfg.IsAnyEnabled(key) && !HasMappedSensor(key);
        }

        private bool HasMappedSensor(string key)
        {
            return _sensorMap.TryGetSensor(key, out var sensor) && sensor != null;
        }

        private void RepairGpuSensorMap()
        {
            if (_gpuMapRepairAttempted) return;

            _gpuMapRepairAttempted = true;
            _sensorMap.Rebuild(_computer, _cfg);
            _valueProvider.PreCacheAllSensors(_sensorMap);
        }

        private static bool IsMoboOrCooler(IHardware hw)
        {
            return hw.HardwareType == HardwareType.Motherboard || 
                   hw.HardwareType == HardwareType.SuperIO || 
                   hw.HardwareType == HardwareType.Cooler;
        }

        private static bool IsMotherboardSensorHardware(IHardware hw)
        {
            return hw.HardwareType == HardwareType.Motherboard ||
                   hw.HardwareType == HardwareType.SuperIO;
        }
        #endregion

        #region Static UI Helpers (Delegated to HardwareScanner)
        public static string GenerateSmartName(ISensor sensor, IHardware hardware) => 
            HardwareScanner.GenerateSmartName(sensor, hardware, Instance!._computer);

        public static List<string> ListAllNetworks() => HardwareScanner.ListAllNetworks(Instance!._computer);

        public static List<string> ListAllDisks() => HardwareScanner.ListAllDisks(Instance!._computer);

        public static List<string> ListAllGpus()
        {
            lock (Instance!._lock)
                return HardwareScanner.ListAllGpus(Instance!._computer);
        }

        public static List<HardwareScanner.GpuOption> ListAllGpuOptions()
        {
            lock (Instance!._lock)
                return HardwareScanner.ListAllGpuOptions(Instance!._computer);
        }

        public static List<string> ListAllFans() => HardwareScanner.ListAllFans(Instance!._computer, Instance!._lock);

        public static List<string> ListAllMoboTemps() => HardwareScanner.ListAllMoboTemps(Instance!._computer, Instance!._lock);
        #endregion

        #region Inner Visitors
        // ★★★ 核心修复：禁用所有传感器的历史记录 ★★★
        /// <summary>
        /// 专用访问器：将所有 Sensor 的 ValuesTimeWindow 设为 0
        /// </summary>
        private class DisableHistoryVisitor : IVisitor
        {
            public void VisitComputer(IComputer computer) => computer.Traverse(this);
            public void VisitHardware(IHardware hardware)
            {
                foreach (var sub in hardware.SubHardware) sub.Accept(this);
                foreach (var sensor in hardware.Sensors) VisitSensor(sensor);
            }
            public void VisitSensor(ISensor sensor)
            {
                // ★ 关键：通过反射设置 ValuesTimeWindow = TimeSpan.Zero
                // 因为 ISensor 接口通常不暴露这个属性，它属于具体的 Sensor 类
                try
                {
                    var prop = sensor.GetType().GetProperty("ValuesTimeWindow");
                    if (prop != null && prop.CanWrite) prop.SetValue(sensor, TimeSpan.Zero);
                }
                catch { }
            }
            public void VisitParameter(IParameter parameter) { }
        }

        // 内部 Visitor 类，用于触发 LHM 清理逻辑
        private class HardwareVisitor : IVisitor
        {
            private readonly Action<IHardware> _action;
            public HardwareVisitor(Action<IHardware> action) { _action = action; }
            public void VisitComputer(IComputer computer) => computer.Traverse(this);
            public void VisitHardware(IHardware hardware)
            {
                _action(hardware);
                foreach (var sub in hardware.SubHardware) sub.Accept(this);
            }
            public void VisitSensor(ISensor sensor) { }
            public void VisitParameter(IParameter parameter) { }
        }
        #endregion
    }
}
