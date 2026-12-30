using AppMonitor.Core.Configuration;

namespace AppMonitor.Core.Models;

public enum TargetState
{
    Pending,
    Healthy,
    Degraded,
    Failing,
    Restarting,
    Cooldown,
    CircuitOpen,
    Paused
}

public enum TargetAction
{
    None,
    Start,
    Restart,
    CircuitOpened
}

public sealed record ProcessCheckResult(
    bool Exists,
    bool IsResponding,
    int? Pid,
    int MatchCount,
    bool AccessDenied,
    string? Detail);

public sealed record ProcessRestartResult(
    bool Success,
    int? NewPid,
    string? ErrorMessage);

public sealed record ApiCheckResult(
    bool Success,
    bool IsDegraded,
    int? StatusCode,
    long LatencyMs,
    string? Detail);

public sealed record TargetRuntimeSnapshot(
    string Id,
    string Name,
    TargetType Type,
    TargetState State,
    int? Pid,
    long? LatencyMs,
    int ConsecutiveFailures,
    int RestartsInWindow,
    DateTimeOffset? LastCheckedAt,
    string Message,
    string? LastError,
    string? FolderPath);

public sealed record MonitorOverviewSnapshot(
    IReadOnlyList<TargetRuntimeSnapshot> Targets,
    bool IsGloballyPaused,
    DateTimeOffset? PauseUntil,
    int SecondsUntilNextCheck,
    int HealthyCount,
    int DegradedCount,
    int ProblemCount,
    int PausedCount,
    TargetState OverallState);
