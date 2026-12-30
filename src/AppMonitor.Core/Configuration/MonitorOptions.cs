using System.Text.Json.Serialization;

namespace AppMonitor.Core.Configuration;

public sealed class MonitorOptions
{
    public MonitorSettings MonitorSettings { get; set; } = new();
    public List<TargetConfig> Targets { get; set; } = [];
}

public sealed class MonitorSettings
{
    public int CheckIntervalSeconds { get; set; } = 60;
    public int MaxConcurrency { get; set; } = 4;
    public bool StartMinimizedToTray { get; set; } = true;
    public bool AutoStartOnBoot { get; set; } = false;
    public int LogRetentionDays { get; set; } = 30;
    public bool LogHealthyChecks { get; set; } = false;
    public int MaxUiLogLines { get; set; } = 500;
    public TargetDefaults Defaults { get; set; } = new();
}

public sealed class TargetDefaults
{
    public int ConsecutiveFailureThreshold { get; set; } = 2;
    public bool RestartImmediatelyWhenNotRunning { get; set; } = true;
    public int StartupGracePeriodSeconds { get; set; } = 30;
    public int KillTimeoutSeconds { get; set; } = 10;
    public int MinRestartCooldownSeconds { get; set; } = 15;
    public int MaxRestartsInWindow { get; set; } = 3;
    public int RestartWindowMinutes { get; set; } = 10;
    public int CircuitResetMinutes { get; set; } = 0;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TargetType
{
    Process,
    ProcessAndApi,
    ApiOnly
}

public sealed class TargetConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public TargetType Type { get; set; } = TargetType.Process;

    public int? ConsecutiveFailureThreshold { get; set; }
    public bool? RestartImmediatelyWhenNotRunning { get; set; }
    public int? StartupGracePeriodSeconds { get; set; }
    public int? KillTimeoutSeconds { get; set; }
    public int? MinRestartCooldownSeconds { get; set; }
    public int? MaxRestartsInWindow { get; set; }
    public int? RestartWindowMinutes { get; set; }
    public int? CircuitResetMinutes { get; set; }

    public ProcessTargetConfig? Process { get; set; }
    public ApiCheckConfig? ApiCheck { get; set; }
}

public sealed class ProcessTargetConfig
{
    public string ProcessName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public string? StartExecutablePath { get; set; }
    public string? CommandLineContains { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? Arguments { get; set; }
    public string WindowStyle { get; set; } = "Normal";
    public bool UseShellExecute { get; set; } = false;
    public bool CheckResponding { get; set; } = true;
    public bool TryGracefulCloseFirst { get; set; } = true;
    public int GracefulCloseTimeoutSeconds { get; set; } = 5;

    public string GetStartPath() =>
        !string.IsNullOrWhiteSpace(StartExecutablePath)
            ? StartExecutablePath
            : ExecutablePath ?? string.Empty;
}

public sealed class ApiCheckConfig
{
    public string Url { get; set; } = string.Empty;
    public string Method { get; set; } = "GET";
    public int TimeoutSeconds { get; set; } = 10;
    public string ContentType { get; set; } = "application/json";
    public string? RequestBody { get; set; }
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int[] ExpectedStatusCodes { get; set; } = [200];
    public string? ExpectedResponseContains { get; set; }
    public bool IgnoreSslErrors { get; set; } = false;
    public int LatencyWarningMs { get; set; } = 3000;
}
