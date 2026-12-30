using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;

namespace AppMonitor.Core.Services;

public interface IApiHealthCheckService
{
    Task<ApiCheckResult> CheckAsync(ApiCheckConfig config, CancellationToken cancellationToken);
}
