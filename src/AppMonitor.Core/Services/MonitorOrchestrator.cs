using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppMonitor.Core.Services;

public sealed class MonitorOrchestrator : IHostedService, IDisposable
{
    private readonly IOptionsMonitor<MonitorOptions> _optionsMonitor;
    private readonly IProcessMonitorService _processService;
    private readonly IApiHealthCheckService _apiService;
    private readonly ITimeProvider _timeProvider;
    private readonly ILogger<MonitorOrchestrator> _logger;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _cycleLock = new(1, 1);
    private readonly Dictionary<string, TargetStateMachine> _machines = new(StringComparer.OrdinalIgnoreCase);

    private MonitorOptions _activeOptions;
    private IDisposable? _optionsChangeSubscription;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    private bool _isGloballyPaused;
    private DateTimeOffset? _pauseUntil;
    private DateTimeOffset _nextCheckAt;
    private bool _disposed;

    public event Action<MonitorOverviewSnapshot>? SnapshotUpdated;

    public MonitorOrchestrator(
        IOptionsMonitor<MonitorOptions> optionsMonitor,
        IProcessMonitorService processService,
        IApiHealthCheckService apiService,
        ITimeProvider timeProvider,
        ILogger<MonitorOrchestrator> logger)
    {
        _optionsMonitor = optionsMonitor;
        _processService = processService;
        _apiService = apiService;
        _timeProvider = timeProvider;
        _logger = logger;

        _activeOptions = new MonitorOptions();
        ApplyOptions(optionsMonitor.CurrentValue, isInitialLoad: true);
        _nextCheckAt = _timeProvider.UtcNow;
    }

    public MonitorOptions CurrentOptions
    {
        get
        {
            lock (_stateLock)
                return _activeOptions;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _optionsChangeSubscription = _optionsMonitor.OnChange(options =>
        {
            try
            {
                ApplyOptions(options, isInitialLoad: false);
                RaiseSnapshotUpdated();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "熱重載設定檔時發生錯誤，保留前一份有效設定繼續運作。");
            }
        });

        _loopCts = new CancellationTokenSource();
        _nextCheckAt = _timeProvider.UtcNow; // Run initial check immediately.
        _loopTask = Task.Run(() => RunLoopAsync(_loopCts.Token), CancellationToken.None);

        _logger.LogInformation("AppMonitor 監控排程已啟動（週期：{Interval} 秒，目標數：{Count}）。",
            CurrentOptions.MonitorSettings.CheckIntervalSeconds,
            GetTargetCount());

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("AppMonitor 正在停止監控排程...");
        _optionsChangeSubscription?.Dispose();
        _optionsChangeSubscription = null;

        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
        }

        if (_loopTask is not null)
        {
            try
            {
                await _loopTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }
    }

    public MonitorOverviewSnapshot GetSnapshot()
    {
        lock (_stateLock)
        {
            var snapshots = _activeOptions.Targets
                .Where(t => _machines.ContainsKey(t.Id))
                .Select(t => _machines[t.Id].ToSnapshot())
                .ToList();

            var healthy = 0;
            var degraded = 0;
            var problem = 0;
            var paused = 0;

            foreach (var s in snapshots)
            {
                switch (s.State)
                {
                    case TargetState.Healthy:
                        healthy++;
                        break;
                    case TargetState.Degraded:
                        degraded++;
                        break;
                    case TargetState.Failing:
                    case TargetState.CircuitOpen:
                        problem++;
                        break;
                    case TargetState.Paused:
                        paused++;
                        break;
                }
            }

            var overall = _isGloballyPaused
                ? TargetState.Paused
                : problem > 0
                    ? TargetState.Failing
                    : degraded > 0
                        ? TargetState.Degraded
                        : TargetState.Healthy;

            var countdown = _isGloballyPaused
                ? 0
                : Math.Max(0, (int)Math.Ceiling((_nextCheckAt - _timeProvider.UtcNow).TotalSeconds));

            return new MonitorOverviewSnapshot(
                Targets: snapshots,
                IsGloballyPaused: _isGloballyPaused,
                PauseUntil: _pauseUntil,
                SecondsUntilNextCheck: countdown,
                HealthyCount: healthy,
                DegradedCount: degraded,
                ProblemCount: problem,
                PausedCount: paused,
                OverallState: overall);
        }
    }

    public async Task CheckAllNowAsync(CancellationToken cancellationToken = default)
    {
        await RunCheckCycleAsync(ignorePause: false, cancellationToken).ConfigureAwait(false);
        ResetNextCheckSchedule();
        RaiseSnapshotUpdated();
    }

    public async Task CheckTargetNowAsync(string targetId, CancellationToken cancellationToken = default)
    {
        TargetStateMachine? machine;
        MonitorSettings settings;
        lock (_stateLock)
        {
            _machines.TryGetValue(targetId, out machine);
            settings = _activeOptions.MonitorSettings;
        }

        if (machine is null)
            return;

        _logger.LogInformation("使用者手動觸發立即檢查：[{Id}] {Name}", machine.Id, machine.Config.Name);
        await CheckSingleTargetAsync(machine, settings, cancellationToken).ConfigureAwait(false);
        RaiseSnapshotUpdated();
    }

    public async Task ForceRestartTargetAsync(string targetId, CancellationToken cancellationToken = default)
    {
        TargetStateMachine? machine;
        lock (_stateLock)
        {
            _machines.TryGetValue(targetId, out machine);
        }

        if (machine is null || machine.Config.Process is null || machine.Config.Type == TargetType.ApiOnly)
            return;

        _logger.LogInformation("使用者手動觸發強制重啟：[{Id}] {Name}", machine.Id, machine.Config.Name);
        ProcessTargetConfig procConfig;
        int killTimeout;
        lock (_stateLock)
        {
            procConfig = machine.Config.Process;
            killTimeout = machine.KillTimeoutSeconds;
            machine.BeginRestart("手動強制重啟中...");
        }
        RaiseSnapshotUpdated();

        var result = await _processService.RestartAsync(procConfig, killTimeout, cancellationToken).ConfigureAwait(false);
        lock (_stateLock)
        {
            machine.CompleteRestart(result.Success, result.NewPid, result.ErrorMessage);
        }

        if (result.Success)
            _logger.LogInformation("手動強制重啟成功：[{Id}] {Name}，新 PID {Pid}。", machine.Id, machine.Config.Name, result.NewPid);
        else
            _logger.LogError("手動強制重啟失敗：[{Id}] {Name}，原因：{Error}", machine.Id, machine.Config.Name, result.ErrorMessage);

        RaiseSnapshotUpdated();
    }

    public void ToggleTargetPause(string targetId)
    {
        lock (_stateLock)
        {
            if (!_machines.TryGetValue(targetId, out var machine))
                return;

            if (machine.State == TargetState.Paused)
            {
                machine.Resume();
                _logger.LogInformation("使用者手動恢復監控項目：[{Id}] {Name}", machine.Id, machine.Config.Name);
            }
            else
            {
                machine.Pause();
                _logger.LogInformation("使用者手動暫停監控項目：[{Id}] {Name}", machine.Id, machine.Config.Name);
            }
        }

        RaiseSnapshotUpdated();
    }

    public void ResetCircuit(string targetId)
    {
        lock (_stateLock)
        {
            if (!_machines.TryGetValue(targetId, out var machine))
                return;

            machine.ResetCircuit();
            _logger.LogInformation("使用者手動重置熔斷狀態：[{Id}] {Name}", machine.Id, machine.Config.Name);
        }

        RaiseSnapshotUpdated();
    }

    public void SetGlobalPause(TimeSpan? duration)
    {
        lock (_stateLock)
        {
            _isGloballyPaused = true;
            _pauseUntil = duration.HasValue ? _timeProvider.UtcNow.Add(duration.Value) : null;
        }

        if (duration.HasValue)
            _logger.LogInformation("已進入維護暫停模式，將於 {Minutes} 分鐘後自動恢復。", (int)duration.Value.TotalMinutes);
        else
            _logger.LogInformation("已進入維護暫停模式（直到手動恢復）。");

        RaiseSnapshotUpdated();
    }

    public void ResumeGlobal()
    {
        lock (_stateLock)
        {
            if (!_isGloballyPaused)
                return;

            _isGloballyPaused = false;
            _pauseUntil = null;
            _nextCheckAt = _timeProvider.UtcNow;
        }

        _logger.LogInformation("已結束維護暫停模式，恢復監控。");
        RaiseSnapshotUpdated();
    }

    public void ApplyOptions(MonitorOptions rawOptions, bool isInitialLoad)
    {
        var (isValid, prepared, errors) = ConfigValidator.PrepareAndValidate(rawOptions);
        if (!isValid)
        {
            var joined = string.Join("；", errors);
            if (isInitialLoad)
            {
                _logger.LogError("啟動時設定檔驗證失敗：{Errors}", joined);
                lock (_stateLock)
                {
                    _activeOptions = prepared;
                    _machines.Clear();
                }
            }
            else
            {
                _logger.LogError("熱重載設定檔驗證失敗，保留原設定繼續運行：{Errors}", joined);
            }
            return;
        }

        lock (_stateLock)
        {
            _activeOptions = prepared;
            var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var target in prepared.Targets)
            {
                activeIds.Add(target.Id);
                if (_machines.TryGetValue(target.Id, out var existing))
                {
                    existing.UpdateConfig(target, prepared.MonitorSettings.Defaults);
                }
                else
                {
                    _machines[target.Id] = new TargetStateMachine(target, prepared.MonitorSettings.Defaults, _timeProvider);
                }
            }

            var removedIds = _machines.Keys.Where(id => !activeIds.Contains(id)).ToList();
            foreach (var id in removedIds)
            {
                _machines.Remove(id);
            }
        }

        _logger.LogInformation(
            isInitialLoad ? "已載入設定檔：{Count} 個監控目標。" : "已熱重載設定檔：{Count} 個監控目標。",
            prepared.Targets.Count);
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                var shouldCheck = false;
                lock (_stateLock)
                {
                    if (_isGloballyPaused)
                    {
                        if (_pauseUntil.HasValue && _timeProvider.UtcNow >= _pauseUntil.Value)
                        {
                            _isGloballyPaused = false;
                            _pauseUntil = null;
                            _nextCheckAt = _timeProvider.UtcNow;
                            _logger.LogInformation("維護暫停時間已屆滿，自動恢復監控。");
                            shouldCheck = true;
                        }
                    }
                    else if (_timeProvider.UtcNow >= _nextCheckAt)
                    {
                        shouldCheck = true;
                    }
                }

                if (shouldCheck)
                {
                    ResetNextCheckSchedule();
                    await RunCheckCycleAsync(ignorePause: false, cancellationToken).ConfigureAwait(false);
                }

                RaiseSnapshotUpdated();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "監控主迴圈發生未預期例外。");
        }
    }

    private async Task RunCheckCycleAsync(bool ignorePause, CancellationToken cancellationToken)
    {
        if (!await _cycleLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            _logger.LogWarning("上一輪監控檢查尚未結束，略過本次重疊排程。");
            return;
        }

        try
        {
            List<TargetStateMachine> targets;
            MonitorSettings settings;
            lock (_stateLock)
            {
                if (_isGloballyPaused && !ignorePause)
                    return;

                settings = _activeOptions.MonitorSettings;
                targets = _activeOptions.Targets
                    .Select(t => _machines.GetValueOrDefault(t.Id))
                    .Where(m => m is not null && m.State != TargetState.Paused)
                    .Cast<TargetStateMachine>()
                    .ToList();
            }

            if (targets.Count == 0)
                return;

            var maxConcurrency = Math.Clamp(settings.MaxConcurrency, 1, 16);
            using var throttle = new SemaphoreSlim(maxConcurrency, maxConcurrency);
            var tasks = targets.Select(async machine =>
            {
                await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await CheckSingleTargetAsync(machine, settings, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    throttle.Release();
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "執行監控檢查週期時發生例外。");
        }
        finally
        {
            _cycleLock.Release();
        }
    }

    private async Task CheckSingleTargetAsync(
        TargetStateMachine machine,
        MonitorSettings settings,
        CancellationToken cancellationToken)
    {
        TargetConfig config;
        TargetState previousState;
        lock (_stateLock)
        {
            config = machine.Config;
            previousState = machine.State;
            if (previousState == TargetState.Paused)
                return;
        }

        var isProcessRunning = true;
        var isHealthy = true;
        var isDegraded = false;
        int? pid = null;
        long? latencyMs = null;
        var detail = "正常";

        try
        {
            if (config.Type is TargetType.Process or TargetType.ProcessAndApi && config.Process is not null)
            {
                var procResult = await _processService.CheckAsync(config.Process, cancellationToken).ConfigureAwait(false);
                isProcessRunning = procResult.Exists;
                pid = procResult.Pid;

                if (!procResult.Exists)
                {
                    isHealthy = false;
                    detail = procResult.Detail ?? "程序未執行";
                }
                else if (!procResult.IsResponding && config.Process.CheckResponding)
                {
                    isHealthy = false;
                    detail = procResult.Detail ?? "視窗無回應";
                }
                else
                {
                    detail = procResult.Detail ?? "正常";
                }
            }

            // Only perform API check if process is running (or target is ApiOnly)
            if (config.Type is TargetType.ApiOnly or TargetType.ProcessAndApi && config.ApiCheck is not null)
            {
                var shouldCheckApi = config.Type == TargetType.ApiOnly || (isProcessRunning && isHealthy);
                if (shouldCheckApi)
                {
                    var apiResult = await _apiService.CheckAsync(config.ApiCheck, cancellationToken).ConfigureAwait(false);
                    latencyMs = apiResult.LatencyMs;

                    if (!apiResult.Success)
                    {
                        isHealthy = false;
                        detail = apiResult.Detail ?? "API 檢查失敗";
                    }
                    else
                    {
                        isDegraded = apiResult.IsDegraded;
                        detail = apiResult.Detail ?? "API 正常";
                    }
                }
            }

            TargetAction action;
            ProcessTargetConfig? processConfig;
            int killTimeout;
            lock (_stateLock)
            {
                action = machine.Evaluate(isProcessRunning, isHealthy, isDegraded, pid, latencyMs, detail);
                processConfig = config.Process;
                killTimeout = machine.KillTimeoutSeconds;
            }

            LogEvaluation(machine, previousState, isHealthy, isDegraded, action, detail, settings.LogHealthyChecks);

            if (action is TargetAction.Start or TargetAction.Restart && processConfig is not null)
            {
                var actionLabel = action == TargetAction.Start ? "自動啟動" : "強制重啟";
                lock (_stateLock)
                {
                    machine.BeginRestart($"{actionLabel}中...");
                }
                RaiseSnapshotUpdated();

                var restartResult = action == TargetAction.Start
                    ? await _processService.StartAsync(processConfig, cancellationToken).ConfigureAwait(false)
                    : await _processService.RestartAsync(processConfig, killTimeout, cancellationToken).ConfigureAwait(false);

                lock (_stateLock)
                {
                    machine.CompleteRestart(restartResult.Success, restartResult.NewPid, restartResult.ErrorMessage);
                }

                if (restartResult.Success)
                {
                    _logger.LogInformation(
                        "[{Id}] {Name} {Action}成功，新 PID {Pid}。",
                        machine.Id, config.Name, actionLabel, restartResult.NewPid);
                }
                else
                {
                    _logger.LogError(
                        "[{Id}] {Name} {Action}失敗：{Error}",
                        machine.Id, config.Name, actionLabel, restartResult.ErrorMessage);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "檢查目標 [{Id}] {Name} 時發生未預期錯誤。", machine.Id, config.Name);
        }
    }

    private void LogEvaluation(
        TargetStateMachine machine,
        TargetState previousState,
        bool isHealthy,
        bool isDegraded,
        TargetAction action,
        string detail,
        bool logHealthyChecks)
    {
        if (action == TargetAction.CircuitOpened)
        {
            _logger.LogError(
                "[{Id}] {Name} 短時間內重啟過於頻繁，已進入熔斷狀態 (CircuitOpen)。原因：{Detail}",
                machine.Id, machine.Config.Name, detail);
            return;
        }

        if (isHealthy)
        {
            if (isDegraded)
            {
                _logger.LogWarning("[{Id}] {Name} {Detail}", machine.Id, machine.Config.Name, detail);
            }
            else if (previousState is TargetState.Failing or TargetState.Cooldown or TargetState.CircuitOpen or TargetState.Degraded)
            {
                _logger.LogInformation("[{Id}] {Name} 已恢復正常：{Detail}", machine.Id, machine.Config.Name, detail);
            }
            else if (logHealthyChecks)
            {
                _logger.LogInformation("[{Id}] {Name} 檢查正常：{Detail}", machine.Id, machine.Config.Name, detail);
            }
            else
            {
                _logger.LogDebug("[{Id}] {Name} 檢查正常：{Detail}", machine.Id, machine.Config.Name, detail);
            }
            return;
        }

        if (action is TargetAction.Start or TargetAction.Restart)
        {
            _logger.LogError(
                "[{Id}] {Name} 偵測異常，準備{Action}：{Detail}",
                machine.Id, machine.Config.Name, action == TargetAction.Start ? "啟動" : "強制重啟", detail);
        }
        else if (machine.State == TargetState.Cooldown)
        {
            _logger.LogDebug("[{Id}] {Name} 寬限/冷卻中：{Detail}", machine.Id, machine.Config.Name, detail);
        }
        else
        {
            _logger.LogWarning("[{Id}] {Name} 異常：{Detail}", machine.Id, machine.Config.Name, detail);
        }
    }

    private void ResetNextCheckSchedule()
    {
        lock (_stateLock)
        {
            var interval = Math.Max(5, _activeOptions.MonitorSettings.CheckIntervalSeconds);
            _nextCheckAt = _timeProvider.UtcNow.AddSeconds(interval);
        }
    }

    private int GetTargetCount()
    {
        lock (_stateLock)
            return _activeOptions.Targets.Count;
    }

    private void RaiseSnapshotUpdated()
    {
        var handler = SnapshotUpdated;
        if (handler is null)
            return;

        try
        {
            handler(GetSnapshot());
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "更新 UI 快照事件時發生例外。");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _optionsChangeSubscription?.Dispose();
        _loopCts?.Dispose();
        _cycleLock.Dispose();
    }
}
