using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;

namespace AppMonitor.Core.Services;

public interface IProcessMonitorService
{
    Task<ProcessCheckResult> CheckAsync(ProcessTargetConfig config, CancellationToken cancellationToken);
    Task<ProcessRestartResult> StartAsync(ProcessTargetConfig config, CancellationToken cancellationToken);
    Task<ProcessRestartResult> RestartAsync(ProcessTargetConfig config, int killTimeoutSeconds, CancellationToken cancellationToken);
}
