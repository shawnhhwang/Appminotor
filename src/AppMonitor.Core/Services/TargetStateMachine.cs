using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;

namespace AppMonitor.Core.Services;

public sealed class TargetStateMachine
{
    private readonly ITimeProvider _timeProvider;
    private readonly List<DateTimeOffset> _restartTimestamps = [];
    private TargetConfig _config;
    private TargetDefaults _defaults;

    private TargetState _state = TargetState.Pending;
    private TargetState _stateBeforePause = TargetState.Pending;
    private int _consecutiveFailures;
    private int? _pid;
    private long? _latencyMs;
    private DateTimeOffset? _lastCheckedAt;
    private DateTimeOffset? _gracePeriodUntil;
    private DateTimeOffset? _lastRestartAt;
    private DateTimeOffset? _circuitOpenedAt;
    private string _message = "等待首次檢查";
    private string? _lastError;

    public TargetStateMachine(TargetConfig config, TargetDefaults defaults, ITimeProvider timeProvider)
    {
        _config = config;
        _defaults = defaults;
        _timeProvider = timeProvider;
        if (!config.Enabled)
        {
            _state = TargetState.Paused;
            _message = "設定檔已停用";
        }
    }

    public string Id => _config.Id;
    public TargetConfig Config => _config;
    public TargetState State => _state;
    public int ConsecutiveFailures => _consecutiveFailures;
    public DateTimeOffset? LastRestartAt => _lastRestartAt;

    public int FailureThreshold => Math.Max(1, _config.ConsecutiveFailureThreshold ?? _defaults.ConsecutiveFailureThreshold);
    public bool RestartImmediatelyWhenNotRunning => _config.RestartImmediatelyWhenNotRunning ?? _defaults.RestartImmediatelyWhenNotRunning;
    public int GracePeriodSeconds => Math.Max(0, _config.StartupGracePeriodSeconds ?? _defaults.StartupGracePeriodSeconds);
    public int KillTimeoutSeconds => Math.Max(1, _config.KillTimeoutSeconds ?? _defaults.KillTimeoutSeconds);
    public int MinRestartCooldownSeconds => Math.Max(0, _config.MinRestartCooldownSeconds ?? _defaults.MinRestartCooldownSeconds);
    public int MaxRestartsInWindow => Math.Max(1, _config.MaxRestartsInWindow ?? _defaults.MaxRestartsInWindow);
    public int RestartWindowMinutes => Math.Max(1, _config.RestartWindowMinutes ?? _defaults.RestartWindowMinutes);
    public int CircuitResetMinutes => Math.Max(0, _config.CircuitResetMinutes ?? _defaults.CircuitResetMinutes);

    public void UpdateConfig(TargetConfig config, TargetDefaults defaults)
    {
        var wasEnabled = _config.Enabled;
        _config = config;
        _defaults = defaults;

        if (!config.Enabled && _state != TargetState.Paused)
        {
            _stateBeforePause = _state;
            _state = TargetState.Paused;
            _message = "設定檔已停用";
        }
        else if (config.Enabled && !wasEnabled && _state == TargetState.Paused)
        {
            _state = TargetState.Pending;
            _message = "已重新啟用，等待檢查";
        }
    }

    public bool IsInGracePeriod() =>
        _gracePeriodUntil.HasValue && _timeProvider.UtcNow < _gracePeriodUntil.Value;

    public bool TryAutoResetCircuit()
    {
        if (_state != TargetState.CircuitOpen || CircuitResetMinutes <= 0 || !_circuitOpenedAt.HasValue)
            return false;

        var now = _timeProvider.UtcNow;
        if (now - _circuitOpenedAt.Value < TimeSpan.FromMinutes(CircuitResetMinutes))
            return false;

        _circuitOpenedAt = null;
        _consecutiveFailures = 0;
        PruneRestartHistory(now);
        _state = TargetState.Cooldown;
        _gracePeriodUntil = now.AddSeconds(Math.Min(5, GracePeriodSeconds));
        _message = "熔斷自動重置，準備重新檢查";
        return true;
    }

    public TargetAction Evaluate(
        bool isProcessRunning,
        bool isHealthy,
        bool isDegraded,
        int? pid,
        long? latencyMs,
        string detail)
    {
        var now = _timeProvider.UtcNow;
        _lastCheckedAt = now;
        _pid = pid;
        _latencyMs = latencyMs;
        PruneRestartHistory(now);

        if (_state == TargetState.Paused)
            return TargetAction.None;

        if (_state == TargetState.CircuitOpen)
        {
            TryAutoResetCircuit();
            if (_state == TargetState.CircuitOpen)
            {
                _lastError = detail;
                _message = $"熔斷中（{detail}）";
                return TargetAction.None;
            }
        }

        if (_state == TargetState.Cooldown && _gracePeriodUntil.HasValue && now < _gracePeriodUntil.Value)
        {
            if (isHealthy)
            {
                _gracePeriodUntil = null;
                _consecutiveFailures = 0;
                _lastError = null;
                _state = isDegraded ? TargetState.Degraded : TargetState.Healthy;
                _message = detail;
                return TargetAction.None;
            }

            var remaining = (int)Math.Ceiling((_gracePeriodUntil.Value - now).TotalSeconds);
            _message = $"啟動寬限期中（剩餘 {remaining} 秒）：{detail}";
            return TargetAction.None;
        }

        // Grace period elapsed.
        _gracePeriodUntil = null;

        if (isHealthy)
        {
            _consecutiveFailures = 0;
            _lastError = null;
            _state = isDegraded ? TargetState.Degraded : TargetState.Healthy;
            _message = detail;
            return TargetAction.None;
        }

        // Failure branch
        _consecutiveFailures++;
        _lastError = detail;

        if (_config.Type == TargetType.ApiOnly)
        {
            _state = TargetState.Failing;
            _message = detail;
            return TargetAction.None;
        }

        var immediateStart = !isProcessRunning && RestartImmediatelyWhenNotRunning;
        if (!immediateStart && _consecutiveFailures < FailureThreshold)
        {
            _state = TargetState.Failing;
            _message = $"異常 ({_consecutiveFailures}/{FailureThreshold})：{detail}";
            return TargetAction.None;
        }

        // Check anti-flapping sliding window
        if (_restartTimestamps.Count >= MaxRestartsInWindow)
        {
            _state = TargetState.CircuitOpen;
            _circuitOpenedAt = now;
            _message = $"熔斷：{RestartWindowMinutes} 分鐘內已重啟 {_restartTimestamps.Count} 次（{detail}）";
            return TargetAction.CircuitOpened;
        }

        // Check min cooldown between restarts
        if (_lastRestartAt.HasValue && (now - _lastRestartAt.Value).TotalSeconds < MinRestartCooldownSeconds)
        {
            var waitSec = (int)Math.Ceiling(MinRestartCooldownSeconds - (now - _lastRestartAt.Value).TotalSeconds);
            _state = TargetState.Cooldown;
            _message = $"重啟冷卻中（剩餘 {waitSec} 秒）：{detail}";
            return TargetAction.None;
        }

        return isProcessRunning ? TargetAction.Restart : TargetAction.Start;
    }

    public void BeginRestart(string reason)
    {
        var now = _timeProvider.UtcNow;
        _state = TargetState.Restarting;
        _message = reason;
        _lastRestartAt = now;
        _restartTimestamps.Add(now);
        PruneRestartHistory(now);
    }

    public void CompleteRestart(bool success, int? newPid, string? errorMessage)
    {
        var now = _timeProvider.UtcNow;
        _lastCheckedAt = now;

        if (success)
        {
            _pid = newPid;
            _consecutiveFailures = 0;
            _lastError = null;
            _state = TargetState.Cooldown;
            _gracePeriodUntil = GracePeriodSeconds > 0 ? now.AddSeconds(GracePeriodSeconds) : null;
            _message = GracePeriodSeconds > 0
                ? $"已啟動 PID {newPid}，進入寬限期 {GracePeriodSeconds} 秒"
                : $"已啟動 PID {newPid}";
        }
        else
        {
            _lastError = errorMessage;
            PruneRestartHistory(now);
            if (_restartTimestamps.Count >= MaxRestartsInWindow)
            {
                _state = TargetState.CircuitOpen;
                _circuitOpenedAt = now;
                _message = $"啟動失敗且達重啟上限，進入熔斷：{errorMessage}";
            }
            else
            {
                _state = TargetState.Failing;
                _message = $"啟動/重啟失敗：{errorMessage}";
            }
        }
    }

    public void Pause()
    {
        if (_state == TargetState.Paused)
            return;

        _stateBeforePause = _state;
        _state = TargetState.Paused;
        _message = "已手動暫停";
    }

    public void Resume()
    {
        if (_state != TargetState.Paused)
            return;

        _state = _stateBeforePause == TargetState.Paused ? TargetState.Pending : _stateBeforePause;
        _consecutiveFailures = 0;
        _message = "已恢復監控，等待檢查";
    }

    public void ResetCircuit()
    {
        _circuitOpenedAt = null;
        _consecutiveFailures = 0;
        _restartTimestamps.Clear();
        _gracePeriodUntil = null;
        _lastRestartAt = null;
        _state = TargetState.Pending;
        _lastError = null;
        _message = "已重置熔斷，等待檢查";
    }

    public TargetRuntimeSnapshot ToSnapshot()
    {
        PruneRestartHistory(_timeProvider.UtcNow);
        var folder = ResolveFolderPath();
        return new TargetRuntimeSnapshot(
            Id: _config.Id,
            Name: _config.Name,
            Type: _config.Type,
            State: _state,
            Pid: _pid,
            LatencyMs: _latencyMs,
            ConsecutiveFailures: _consecutiveFailures,
            RestartsInWindow: _restartTimestamps.Count,
            LastCheckedAt: _lastCheckedAt,
            Message: _message,
            LastError: _lastError,
            FolderPath: folder);
    }

    private void PruneRestartHistory(DateTimeOffset now)
    {
        var cutoff = now.AddMinutes(-RestartWindowMinutes);
        _restartTimestamps.RemoveAll(t => t < cutoff);
    }

    private string? ResolveFolderPath()
    {
        if (_config.Process is null)
            return null;

        if (!string.IsNullOrWhiteSpace(_config.Process.WorkingDirectory))
            return _config.Process.WorkingDirectory;

        var startPath = _config.Process.GetStartPath();
        return string.IsNullOrWhiteSpace(startPath) ? null : Path.GetDirectoryName(startPath);
    }
}
