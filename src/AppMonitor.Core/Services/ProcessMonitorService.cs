using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;
using Microsoft.Extensions.Logging;

namespace AppMonitor.Core.Services;

public sealed class ProcessMonitorService : IProcessMonitorService
{
    private readonly ILogger<ProcessMonitorService> _logger;

    public ProcessMonitorService(ILogger<ProcessMonitorService> logger)
    {
        _logger = logger;
    }

    public Task<ProcessCheckResult> CheckAsync(ProcessTargetConfig config, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var matches = FindMatchingProcesses(config, out var hadAccessDenied);
        if (matches.Count == 0)
        {
            if (hadAccessDenied)
            {
                return Task.FromResult(new ProcessCheckResult(
                    Exists: false,
                    IsResponding: false,
                    Pid: null,
                    MatchCount: 0,
                    AccessDenied: true,
                    Detail: "找不到同使用者程序（有部分同名程序因權限不足已略過）"));
            }

            return Task.FromResult(new ProcessCheckResult(
                Exists: false,
                IsResponding: false,
                Pid: null,
                MatchCount: 0,
                AccessDenied: false,
                Detail: "程序未執行"));
        }

        if (matches.Count > 1)
        {
            _logger.LogWarning(
                "偵測到同名目標程序 {ProcessName} 有 {Count} 個符合實例，僅監控第一個 PID {Pid}。",
                config.ProcessName, matches.Count, matches[0].Pid);
        }

        var primary = matches[0];
        if (!primary.IsResponding && config.CheckResponding)
        {
            return Task.FromResult(new ProcessCheckResult(
                Exists: true,
                IsResponding: false,
                Pid: primary.Pid,
                MatchCount: matches.Count,
                AccessDenied: false,
                Detail: $"PID {primary.Pid} 視窗無回應"));
        }

        var note = matches.Count > 1
            ? $"正常（偵測到 {matches.Count} 個實例）"
            : "正常";

        return Task.FromResult(new ProcessCheckResult(
            Exists: true,
            IsResponding: true,
            Pid: primary.Pid,
            MatchCount: matches.Count,
            AccessDenied: false,
            Detail: note));
    }

    public Task<ProcessRestartResult> StartAsync(ProcessTargetConfig config, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var startPath = config.GetStartPath();
        if (string.IsNullOrWhiteSpace(startPath))
        {
            return Task.FromResult(new ProcessRestartResult(false, null, "未設定啟動執行檔路徑"));
        }

        if (!config.UseShellExecute && !File.Exists(startPath))
        {
            return Task.FromResult(new ProcessRestartResult(false, null, $"找不到執行檔：{startPath}"));
        }

        try
        {
            var workingDir = !string.IsNullOrWhiteSpace(config.WorkingDirectory)
                ? config.WorkingDirectory
                : Path.GetDirectoryName(startPath) ?? Environment.CurrentDirectory;

            var windowStyle = Enum.TryParse<ProcessWindowStyle>(config.WindowStyle, ignoreCase: true, out var parsed)
                ? parsed
                : ProcessWindowStyle.Normal;

            var startInfo = new ProcessStartInfo
            {
                FileName = startPath,
                Arguments = config.Arguments ?? string.Empty,
                WorkingDirectory = workingDir,
                WindowStyle = windowStyle,
                UseShellExecute = config.UseShellExecute,
                CreateNoWindow = windowStyle == ProcessWindowStyle.Hidden && !config.UseShellExecute
            };

            using var started = Process.Start(startInfo);
            if (started is null)
            {
                return Task.FromResult(new ProcessRestartResult(false, null, "Process.Start 回傳 null"));
            }

            return Task.FromResult(new ProcessRestartResult(true, started.Id, null));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(new ProcessRestartResult(false, null, ex.Message));
        }
    }

    public async Task<ProcessRestartResult> RestartAsync(
        ProcessTargetConfig config,
        int killTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        var matches = FindMatchingProcesses(config, out var hadAccessDenied);
        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var proc = Process.GetProcessById(match.Pid);
                if (proc.HasExited)
                    continue;

                if (config.TryGracefulCloseFirst && config.CheckResponding && proc.MainWindowHandle != IntPtr.Zero)
                {
                    try
                    {
                        proc.CloseMainWindow();
                        using var gracefulCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        gracefulCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, config.GracefulCloseTimeoutSeconds)));
                        await proc.WaitForExitAsync(gracefulCts.Token).ConfigureAwait(false);
                        continue;
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        // Graceful close timed out; fall through to forced kill.
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }
                }

                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    using var killCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    killCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, killTimeoutSeconds)));
                    try
                    {
                        await proc.WaitForExitAsync(killCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        return new ProcessRestartResult(false, null, $"強制終止 PID {match.Pid} 超時（{killTimeoutSeconds} 秒）");
                    }
                }
            }
            catch (ArgumentException)
            {
                // Process already exited.
            }
            catch (InvalidOperationException)
            {
                // Process already exited.
            }
            catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException)
            {
                return new ProcessRestartResult(false, null, $"無法終止 PID {match.Pid}（權限不足或系統限制）：{ex.Message}");
            }
        }

        if (matches.Count == 0 && hadAccessDenied)
        {
            _logger.LogWarning("重啟 {ProcessName} 時發現同名程序因權限不足無法存取，將嘗試啟動新實例。", config.ProcessName);
        }

        return await StartAsync(config, cancellationToken).ConfigureAwait(false);
    }

    private List<MatchedProcess> FindMatchingProcesses(ProcessTargetConfig config, out bool hadAccessDenied)
    {
        hadAccessDenied = false;
        var results = new List<MatchedProcess>();
        var rawName = StripExeExtension(config.ProcessName);
        if (string.IsNullOrWhiteSpace(rawName))
            return results;

        var needsCommandLine = !string.IsNullOrWhiteSpace(config.CommandLineContains);
        Dictionary<int, string>? commandLines = null;

        if (needsCommandLine)
        {
            if (OperatingSystem.IsWindows())
            {
                commandLines = QueryCommandLinesByProcessName(rawName, out var wmiDenied);
                if (wmiDenied)
                    hadAccessDenied = true;
            }
            else
            {
                _logger.LogWarning("目前非 Windows 作業系統，無法透過 WMI 查詢 CommandLineContains ({Keyword})。", config.CommandLineContains);
                return results;
            }
        }

        Process[] candidates;
        try
        {
            candidates = Process.GetProcessesByName(rawName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "列舉程序 {ProcessName} 失敗。", rawName);
            return results;
        }

        var normalizedExpectedPath = NormalizePath(config.ExecutablePath);
        try
        {
            foreach (var proc in candidates)
            {
                try
                {
                    if (proc.HasExited)
                        continue;

                    if (normalizedExpectedPath is not null)
                    {
                        string? actualPath;
                        try
                        {
                            actualPath = NormalizePath(proc.MainModule?.FileName);
                        }
                        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException)
                        {
                            hadAccessDenied = true;
                            continue;
                        }
                        catch (InvalidOperationException)
                        {
                            continue;
                        }

                        if (!string.Equals(actualPath, normalizedExpectedPath, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }

                    if (needsCommandLine && commandLines is not null)
                    {
                        if (!commandLines.TryGetValue(proc.Id, out var cmdLine) ||
                            string.IsNullOrEmpty(cmdLine) ||
                            !cmdLine.Contains(config.CommandLineContains!, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                    }

                    var isResponding = true;
                    if (config.CheckResponding)
                    {
                        try
                        {
                            isResponding = proc.Responding;
                        }
                        catch (InvalidOperationException)
                        {
                            continue;
                        }
                        catch (Win32Exception)
                        {
                            hadAccessDenied = true;
                            continue;
                        }
                    }

                    results.Add(new MatchedProcess(proc.Id, isResponding));
                }
                catch (InvalidOperationException)
                {
                    // Exited during inspection.
                }
                catch (Win32Exception)
                {
                    hadAccessDenied = true;
                }
                catch (UnauthorizedAccessException)
                {
                    hadAccessDenied = true;
                }
            }
        }
        finally
        {
            foreach (var proc in candidates)
            {
                proc.Dispose();
            }
        }

        return results;
    }

    [SupportedOSPlatform("windows")]
    private Dictionary<int, string> QueryCommandLinesByProcessName(string processNameWithoutExe, out bool hadAccessDenied)
    {
        hadAccessDenied = false;
        var map = new Dictionary<int, string>();
        var exeName = processNameWithoutExe + ".exe";
        var escaped = exeName.Replace("\\", "\\\\").Replace("'", "\\'");
        var query = $"SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = '{escaped}'";

        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            using var collection = searcher.Get();
            foreach (var item in collection)
            {
                using var obj = (ManagementObject)item;
                var pidObj = obj["ProcessId"];
                if (pidObj is null)
                    continue;

                var pid = Convert.ToInt32(pidObj);
                var cmd = obj["CommandLine"] as string;
                if (cmd is null)
                {
                    // Non-admin users receive null CommandLine for SYSTEM or other users' processes.
                    hadAccessDenied = true;
                    continue;
                }

                map[pid] = cmd;
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
        {
            hadAccessDenied = true;
            _logger.LogWarning(ex, "WMI 查詢程序 {ProcessName} 命令列時發生權限或查詢錯誤。", exeName);
        }

        return map;
    }

    private static string StripExeExtension(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    private readonly record struct MatchedProcess(int Pid, bool IsResponding);
}
