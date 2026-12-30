using System.Net;
using System.Text;
using AppMonitor.Core.Configuration;
using AppMonitor.Core.Services;
using Xunit;

namespace AppMonitor.Tests;

public sealed class ApiHealthCheckTests
{
    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public StubHttpClientFactory(HttpMessageHandler handler) => _client = new HttpClient(handler);
        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
            => _responder = responder;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            return await _responder(request, cancellationToken);
        }
    }

    [Fact]
    public async Task CheckAsync_ReturnsSuccess_WhenStatusAndKeywordMatch()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"status\":\"Healthy\"}", Encoding.UTF8, "application/json")
        }));
        var service = new ApiHealthCheckService(new StubHttpClientFactory(handler));

        var result = await service.CheckAsync(new ApiCheckConfig
        {
            Url = "http://localhost:5000/health",
            Method = "GET",
            ExpectedStatusCodes = [200],
            ExpectedResponseContains = "healthy",
            LatencyWarningMs = 5000
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(result.IsDegraded);
        Assert.Equal(200, result.StatusCode);
    }

    [Fact]
    public async Task CheckAsync_Fails_WhenStatusCodeMismatch()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var service = new ApiHealthCheckService(new StubHttpClientFactory(handler));

        var result = await service.CheckAsync(new ApiCheckConfig
        {
            Url = "http://localhost:5000/health",
            ExpectedStatusCodes = [200, 204]
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(503, result.StatusCode);
        Assert.Contains("503", result.Detail);
    }

    [Fact]
    public async Task CheckAsync_Fails_WhenKeywordMissing()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"status\":\"Unhealthy\"}", Encoding.UTF8, "application/json")
        }));
        var service = new ApiHealthCheckService(new StubHttpClientFactory(handler));

        var result = await service.CheckAsync(new ApiCheckConfig
        {
            Url = "http://localhost:5000/health",
            ExpectedStatusCodes = [200],
            ExpectedResponseContains = "\"Healthy\""
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("未包含關鍵字", result.Detail);
    }

    [Fact]
    public async Task CheckAsync_SendsPostBodyAndCustomHeaders()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));
        var service = new ApiHealthCheckService(new StubHttpClientFactory(handler));

        var result = await service.CheckAsync(new ApiCheckConfig
        {
            Url = "http://localhost:5000/ping",
            Method = "POST",
            ContentType = "application/json",
            RequestBody = "{\"ping\":true}",
            Headers = new Dictionary<string, string> { ["X-Test-Key"] = "abc123" },
            ExpectedStatusCodes = [204]
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
        Assert.Equal("{\"ping\":true}", handler.LastBody);
        Assert.True(handler.LastRequest.Headers.TryGetValues("X-Test-Key", out var vals));
        Assert.Equal("abc123", vals.Single());
    }

    [Fact]
    public async Task CheckAsync_MarksDegraded_WhenLatencyExceedsThreshold()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(80, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var service = new ApiHealthCheckService(new StubHttpClientFactory(handler));

        var result = await service.CheckAsync(new ApiCheckConfig
        {
            Url = "http://localhost:5000/slow",
            ExpectedStatusCodes = [200],
            LatencyWarningMs = 10
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(result.IsDegraded);
    }

    [Fact]
    public async Task CheckAsync_FailsWithTimeout_WhenRequestHangs()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var service = new ApiHealthCheckService(new StubHttpClientFactory(handler));

        var result = await service.CheckAsync(new ApiCheckConfig
        {
            Url = "http://localhost:5000/hang",
            TimeoutSeconds = 1,
            ExpectedStatusCodes = [200]
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("逾時", result.Detail);
    }
}
