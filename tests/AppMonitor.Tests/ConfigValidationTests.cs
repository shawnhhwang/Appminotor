using AppMonitor.Core.Configuration;
using Xunit;

namespace AppMonitor.Tests;

public sealed class ConfigValidationTests
{
    [Fact]
    public void PrepareAndValidate_AcceptsValidOptions_AndExpandsEnvVars()
    {
        const string envName = "APPMONITOR_TEST_TOKEN_XYZ";
        Environment.SetEnvironmentVariable(envName, "secret-value-42");
        try
        {
            var options = new MonitorOptions
            {
                MonitorSettings = new MonitorSettings { CheckIntervalSeconds = 60 },
                Targets =
                [
                    new TargetConfig
                    {
                        Id = "api-1",
                        Name = "Test API",
                        Type = TargetType.ApiOnly,
                        ApiCheck = new ApiCheckConfig
                        {
                            Url = "https://example.com/health",
                            Method = "get",
                            Headers = new Dictionary<string, string>
                            {
                                ["Authorization"] = $"Bearer ${{{envName}}}"
                            }
                        }
                    }
                ]
            };

            var (isValid, prepared, errors) = ConfigValidator.PrepareAndValidate(options);

            Assert.True(isValid, string.Join("; ", errors));
            Assert.Equal("GET", prepared.Targets[0].ApiCheck?.Method);
            Assert.Equal("Bearer secret-value-42", prepared.Targets[0].ApiCheck?.Headers["Authorization"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, null);
        }
    }

    [Fact]
    public void PrepareAndValidate_RejectsInvalidSettingsAndDuplicateIds()
    {
        var options = new MonitorOptions
        {
            MonitorSettings = new MonitorSettings { CheckIntervalSeconds = 1 },
            Targets =
            [
                new TargetConfig { Id = "dup", Name = "One", Type = TargetType.Process },
                new TargetConfig { Id = "dup", Name = "Two", Type = TargetType.ApiOnly, ApiCheck = new ApiCheckConfig { Url = "ftp://bad" } }
            ]
        };

        var (isValid, _, errors) = ConfigValidator.PrepareAndValidate(options);

        Assert.False(isValid);
        Assert.Contains(errors, e => e.Contains("CheckIntervalSeconds"));
        Assert.Contains(errors, e => e.Contains("重複"));
        Assert.Contains(errors, e => e.Contains("Process 區塊"));
        Assert.Contains(errors, e => e.Contains("HTTP/HTTPS"));
    }
}
