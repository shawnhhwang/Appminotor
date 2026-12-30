using System.Diagnostics;
using System.Text;
using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;

namespace AppMonitor.Core.Services;

public sealed class ApiHealthCheckService : IApiHealthCheckService
{
    public const string DefaultClientName = "AppMonitor.Default";
    public const string IgnoreSslClientName = "AppMonitor.IgnoreSsl";

    private readonly IHttpClientFactory _httpClientFactory;

    public ApiHealthCheckService(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<ApiCheckResult> CheckAsync(ApiCheckConfig config, CancellationToken cancellationToken)
    {
        var clientName = config.IgnoreSslErrors ? IgnoreSslClientName : DefaultClientName;
        var client = _httpClientFactory.CreateClient(clientName);

        var method = new HttpMethod(config.Method.ToUpperInvariant());
        using var request = new HttpRequestMessage(method, config.Url);

        foreach (var header in config.Headers)
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (method == HttpMethod.Post && config.RequestBody is not null)
        {
            request.Content = new StringContent(config.RequestBody, Encoding.UTF8, config.ContentType);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, config.TimeoutSeconds)));

        var needsBodyCheck = !string.IsNullOrEmpty(config.ExpectedResponseContains);
        var sw = Stopwatch.StartNew();

        try
        {
            using var response = await client
                .SendAsync(request, needsBodyCheck ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            var statusCode = (int)response.StatusCode;
            var expectedCodes = config.ExpectedStatusCodes.Length > 0 ? config.ExpectedStatusCodes : [200];

            if (!expectedCodes.Contains(statusCode))
            {
                sw.Stop();
                return new ApiCheckResult(
                    Success: false,
                    IsDegraded: false,
                    StatusCode: statusCode,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Detail: $"HTTP 狀態碼不符：{statusCode}（預期：{string.Join(",", expectedCodes)}）");
            }

            if (needsBodyCheck)
            {
                var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                if (!body.Contains(config.ExpectedResponseContains!, StringComparison.OrdinalIgnoreCase))
                {
                    sw.Stop();
                    return new ApiCheckResult(
                        Success: false,
                        IsDegraded: false,
                        StatusCode: statusCode,
                        LatencyMs: sw.ElapsedMilliseconds,
                        Detail: $"HTTP {statusCode}，回應內容未包含關鍵字「{config.ExpectedResponseContains}」");
                }
            }

            sw.Stop();
            var elapsed = sw.ElapsedMilliseconds;
            var isDegraded = config.LatencyWarningMs > 0 && elapsed > config.LatencyWarningMs;
            var detail = isDegraded
                ? $"HTTP {statusCode} 回應緩慢（{elapsed} ms > {config.LatencyWarningMs} ms）"
                : $"HTTP {statusCode}（{elapsed} ms）";

            return new ApiCheckResult(
                Success: true,
                IsDegraded: isDegraded,
                StatusCode: statusCode,
                LatencyMs: elapsed,
                Detail: detail);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return new ApiCheckResult(
                Success: false,
                IsDegraded: false,
                StatusCode: null,
                LatencyMs: sw.ElapsedMilliseconds,
                Detail: $"API 請求逾時（超過 {config.TimeoutSeconds} 秒）");
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return new ApiCheckResult(
                Success: false,
                IsDegraded: false,
                StatusCode: null,
                LatencyMs: sw.ElapsedMilliseconds,
                Detail: $"API 連線失敗：{ex.Message}");
        }
    }
}
