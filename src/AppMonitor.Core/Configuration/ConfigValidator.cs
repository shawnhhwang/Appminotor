using System.Text.RegularExpressions;

namespace AppMonitor.Core.Configuration;

public static partial class ConfigValidator
{
    private static readonly HashSet<string> AllowedMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "GET", "POST", "HEAD"
    };

    private static readonly HashSet<string> AllowedWindowStyles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Normal", "Minimized", "Maximized", "Hidden"
    };

    [GeneratedRegex(@"\$\{([A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled)]
    private static partial Regex EnvVarRegex();

    public static (bool IsValid, MonitorOptions Prepared, List<string> Errors) PrepareAndValidate(MonitorOptions source)
    {
        var errors = new List<string>();
        if (source is null)
        {
            errors.Add("設定檔內容為空。");
            return (false, new MonitorOptions(), errors);
        }

        var settings = source.MonitorSettings ?? new MonitorSettings();
        var defaults = settings.Defaults ?? new TargetDefaults();

        if (settings.CheckIntervalSeconds < 5)
            errors.Add($"MonitorSettings.CheckIntervalSeconds ({settings.CheckIntervalSeconds}) 不可小於 5 秒。");
        if (settings.MaxConcurrency < 1 || settings.MaxConcurrency > 32)
            errors.Add($"MonitorSettings.MaxConcurrency ({settings.MaxConcurrency}) 須介於 1 與 32 之間。");
        if (settings.LogRetentionDays < 1)
            errors.Add($"MonitorSettings.LogRetentionDays ({settings.LogRetentionDays}) 須大於 0。");
        if (settings.MaxUiLogLines < 50)
            errors.Add($"MonitorSettings.MaxUiLogLines ({settings.MaxUiLogLines}) 不可小於 50。");

        ValidateDefaults(defaults, "MonitorSettings.Defaults", errors);

        var preparedTargets = new List<TargetConfig>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in source.Targets ?? [])
        {
            var target = CloneAndExpand(raw);
            var label = string.IsNullOrWhiteSpace(target.Id) ? "(未命名)" : target.Id;

            if (string.IsNullOrWhiteSpace(target.Id))
                errors.Add("Targets[].Id 不可為空。");
            else if (!seenIds.Add(target.Id))
                errors.Add($"Targets[].Id 重複：{target.Id}。");

            if (string.IsNullOrWhiteSpace(target.Name))
                errors.Add($"Target [{label}] 的 Name 不可為空。");

            if (target.ConsecutiveFailureThreshold is < 1)
                errors.Add($"Target [{label}] 的 ConsecutiveFailureThreshold 須大於 0。");
            if (target.StartupGracePeriodSeconds is < 0)
                errors.Add($"Target [{label}] 的 StartupGracePeriodSeconds 不可為負數。");
            if (target.KillTimeoutSeconds is < 1)
                errors.Add($"Target [{label}] 的 KillTimeoutSeconds 須大於 0。");
            if (target.MinRestartCooldownSeconds is < 0)
                errors.Add($"Target [{label}] 的 MinRestartCooldownSeconds 不可為負數。");
            if (target.MaxRestartsInWindow is < 1)
                errors.Add($"Target [{label}] 的 MaxRestartsInWindow 須大於 0。");
            if (target.RestartWindowMinutes is < 1)
                errors.Add($"Target [{label}] 的 RestartWindowMinutes 須大於 0。");
            if (target.CircuitResetMinutes is < 0)
                errors.Add($"Target [{label}] 的 CircuitResetMinutes 不可為負數。");

            if (target.Type is TargetType.Process or TargetType.ProcessAndApi)
            {
                if (target.Process is null)
                {
                    errors.Add($"Target [{label}] 類型為 {target.Type}，必須設定 Process 區塊。");
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(target.Process.ProcessName))
                        errors.Add($"Target [{label}] 的 Process.ProcessName 不可為空。");
                    if (string.IsNullOrWhiteSpace(target.Process.GetStartPath()))
                        errors.Add($"Target [{label}] 的 Process.ExecutablePath 或 StartExecutablePath 至少須填寫一項。");
                    if (!AllowedWindowStyles.Contains(target.Process.WindowStyle))
                        errors.Add($"Target [{label}] 的 Process.WindowStyle 無效：{target.Process.WindowStyle}。");
                    if (target.Process.GracefulCloseTimeoutSeconds < 1)
                        errors.Add($"Target [{label}] 的 Process.GracefulCloseTimeoutSeconds 須大於 0。");
                }
            }

            if (target.Type is TargetType.ApiOnly or TargetType.ProcessAndApi)
            {
                if (target.ApiCheck is null)
                {
                    errors.Add($"Target [{label}] 類型為 {target.Type}，必須設定 ApiCheck 區塊。");
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(target.ApiCheck.Url) ||
                        !Uri.TryCreate(target.ApiCheck.Url, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                    {
                        errors.Add($"Target [{label}] 的 ApiCheck.Url 必須是有效的 HTTP/HTTPS 網址。");
                    }

                    if (!AllowedMethods.Contains(target.ApiCheck.Method))
                        errors.Add($"Target [{label}] 的 ApiCheck.Method 僅支援 GET / POST / HEAD。");
                    if (target.ApiCheck.TimeoutSeconds < 1)
                        errors.Add($"Target [{label}] 的 ApiCheck.TimeoutSeconds 須大於 0。");
                    if (target.ApiCheck.ExpectedStatusCodes is null || target.ApiCheck.ExpectedStatusCodes.Length == 0)
                        errors.Add($"Target [{label}] 的 ApiCheck.ExpectedStatusCodes 至少須包含一個狀態碼。");
                    if (target.ApiCheck.LatencyWarningMs < 0)
                        errors.Add($"Target [{label}] 的 ApiCheck.LatencyWarningMs 不可為負數。");
                }
            }

            preparedTargets.Add(target);
        }

        var prepared = new MonitorOptions
        {
            MonitorSettings = new MonitorSettings
            {
                CheckIntervalSeconds = settings.CheckIntervalSeconds,
                MaxConcurrency = settings.MaxConcurrency,
                StartMinimizedToTray = settings.StartMinimizedToTray,
                AutoStartOnBoot = settings.AutoStartOnBoot,
                LogRetentionDays = settings.LogRetentionDays,
                LogHealthyChecks = settings.LogHealthyChecks,
                MaxUiLogLines = settings.MaxUiLogLines,
                Defaults = defaults
            },
            Targets = preparedTargets
        };

        return (errors.Count == 0, prepared, errors);
    }

    public static string ExpandEnvironmentVariables(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        return EnvVarRegex().Replace(value, match =>
        {
            var envName = match.Groups[1].Value;
            return Environment.GetEnvironmentVariable(envName) ?? match.Value;
        });
    }

    private static void ValidateDefaults(TargetDefaults d, string prefix, List<string> errors)
    {
        if (d.ConsecutiveFailureThreshold < 1)
            errors.Add($"{prefix}.ConsecutiveFailureThreshold 須大於 0。");
        if (d.StartupGracePeriodSeconds < 0)
            errors.Add($"{prefix}.StartupGracePeriodSeconds 不可為負數。");
        if (d.KillTimeoutSeconds < 1)
            errors.Add($"{prefix}.KillTimeoutSeconds 須大於 0。");
        if (d.MinRestartCooldownSeconds < 0)
            errors.Add($"{prefix}.MinRestartCooldownSeconds 不可為負數。");
        if (d.MaxRestartsInWindow < 1)
            errors.Add($"{prefix}.MaxRestartsInWindow 須大於 0。");
        if (d.RestartWindowMinutes < 1)
            errors.Add($"{prefix}.RestartWindowMinutes 須大於 0。");
        if (d.CircuitResetMinutes < 0)
            errors.Add($"{prefix}.CircuitResetMinutes 不可為負數。");
    }

    private static TargetConfig CloneAndExpand(TargetConfig src)
    {
        return new TargetConfig
        {
            Id = src.Id?.Trim() ?? string.Empty,
            Name = src.Name?.Trim() ?? string.Empty,
            Enabled = src.Enabled,
            Type = src.Type,
            ConsecutiveFailureThreshold = src.ConsecutiveFailureThreshold,
            RestartImmediatelyWhenNotRunning = src.RestartImmediatelyWhenNotRunning,
            StartupGracePeriodSeconds = src.StartupGracePeriodSeconds,
            KillTimeoutSeconds = src.KillTimeoutSeconds,
            MinRestartCooldownSeconds = src.MinRestartCooldownSeconds,
            MaxRestartsInWindow = src.MaxRestartsInWindow,
            RestartWindowMinutes = src.RestartWindowMinutes,
            CircuitResetMinutes = src.CircuitResetMinutes,
            Process = src.Process is null
                ? null
                : new ProcessTargetConfig
                {
                    ProcessName = src.Process.ProcessName?.Trim() ?? string.Empty,
                    ExecutablePath = ExpandOptional(src.Process.ExecutablePath),
                    StartExecutablePath = ExpandOptional(src.Process.StartExecutablePath),
                    CommandLineContains = src.Process.CommandLineContains,
                    WorkingDirectory = ExpandOptional(src.Process.WorkingDirectory),
                    Arguments = src.Process.Arguments is null
                        ? null
                        : ExpandEnvironmentVariables(src.Process.Arguments),
                    WindowStyle = string.IsNullOrWhiteSpace(src.Process.WindowStyle)
                        ? "Normal"
                        : src.Process.WindowStyle.Trim(),
                    UseShellExecute = src.Process.UseShellExecute,
                    CheckResponding = src.Process.CheckResponding,
                    TryGracefulCloseFirst = src.Process.TryGracefulCloseFirst,
                    GracefulCloseTimeoutSeconds = src.Process.GracefulCloseTimeoutSeconds
                },
            ApiCheck = src.ApiCheck is null
                ? null
                : new ApiCheckConfig
                {
                    Url = ExpandEnvironmentVariables(src.ApiCheck.Url?.Trim()),
                    Method = string.IsNullOrWhiteSpace(src.ApiCheck.Method)
                        ? "GET"
                        : src.ApiCheck.Method.Trim().ToUpperInvariant(),
                    TimeoutSeconds = src.ApiCheck.TimeoutSeconds,
                    ContentType = string.IsNullOrWhiteSpace(src.ApiCheck.ContentType)
                        ? "application/json"
                        : src.ApiCheck.ContentType.Trim(),
                    RequestBody = src.ApiCheck.RequestBody is null
                        ? null
                        : ExpandEnvironmentVariables(src.ApiCheck.RequestBody),
                    Headers = (src.ApiCheck.Headers ?? new Dictionary<string, string>())
                        .ToDictionary(
                            kv => kv.Key,
                            kv => ExpandEnvironmentVariables(kv.Value),
                            StringComparer.OrdinalIgnoreCase),
                    ExpectedStatusCodes = src.ApiCheck.ExpectedStatusCodes?.Length > 0
                        ? [.. src.ApiCheck.ExpectedStatusCodes]
                        : [200],
                    ExpectedResponseContains = src.ApiCheck.ExpectedResponseContains,
                    IgnoreSslErrors = src.ApiCheck.IgnoreSslErrors,
                    LatencyWarningMs = src.ApiCheck.LatencyWarningMs
                }
        };
    }

    private static string? ExpandOptional(string? value) =>
        value is null ? null : ExpandEnvironmentVariables(value.Trim());
}
