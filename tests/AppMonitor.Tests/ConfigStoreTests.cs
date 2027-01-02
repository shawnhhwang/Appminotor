using AppMonitor.Core.Configuration;
using Xunit;

namespace AppMonitor.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"appmonitor-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup failure in temp dir.
        }
    }

    [Fact]
    public void EnsureConfigFileExists_CreatesValidDefaultConfig_WhenMissing()
    {
        var configPath = Path.Combine(_tempDir, "nested", "appsettings.json");

        var createdFirst = ConfigStore.EnsureConfigFileExists(configPath);
        var createdSecond = ConfigStore.EnsureConfigFileExists(configPath);

        Assert.True(createdFirst);
        Assert.False(createdSecond);
        Assert.True(File.Exists(configPath));

        var loaded = ConfigStore.LoadRaw(configPath);
        var (isValid, _, errors) = ConfigValidator.PrepareAndValidate(loaded);
        Assert.True(isValid, string.Join("; ", errors));
        Assert.False(loaded.MonitorSettings.StartMinimizedToTray);
        Assert.Empty(loaded.Targets);
    }

    [Fact]
    public void ValidateAndSave_PreservesEnvVarPlaceholders_AndRoundTrips()
    {
        const string envName = "APPMONITOR_STORE_TEST_SECRET";
        Environment.SetEnvironmentVariable(envName, "super-secret-value");
        try
        {
            var configPath = Path.Combine(_tempDir, "appsettings.json");
            var options = new MonitorOptions
            {
                MonitorSettings = new MonitorSettings { CheckIntervalSeconds = 45 },
                Targets =
                [
                    new TargetConfig
                    {
                        Id = "order-api",
                        Name = "訂單服務 API",
                        Enabled = true,
                        Type = TargetType.ApiOnly,
                        ApiCheck = new ApiCheckConfig
                        {
                            Url = "https://example.local/health",
                            Method = "GET",
                            Headers = new Dictionary<string, string>
                            {
                                ["X-Api-Key"] = $"${{{envName}}}"
                            }
                        }
                    }
                ]
            };

            var (success, errors) = ConfigStore.ValidateAndSave(configPath, options);
            Assert.True(success, string.Join("; ", errors));

            var rawText = File.ReadAllText(configPath);
            Assert.Contains($"${{{envName}}}", rawText);
            Assert.DoesNotContain("super-secret-value", rawText);
            Assert.Contains("訂單服務 API", rawText);

            var reloaded = ConfigStore.LoadRaw(configPath);
            Assert.Equal(45, reloaded.MonitorSettings.CheckIntervalSeconds);
            Assert.Equal($"${{{envName}}}", reloaded.Targets[0].ApiCheck?.Headers["X-Api-Key"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, null);
        }
    }

    [Fact]
    public void ValidateAndSave_RejectsInvalidConfig_WithoutOverwritingExistingFile()
    {
        var configPath = Path.Combine(_tempDir, "appsettings.json");
        var valid = ConfigStore.CreateDefaultOptions();
        valid.MonitorSettings.CheckIntervalSeconds = 60;
        var (ok, _) = ConfigStore.ValidateAndSave(configPath, valid);
        Assert.True(ok);
        var originalContent = File.ReadAllText(configPath);

        var invalid = ConfigStore.CreateDefaultOptions();
        invalid.MonitorSettings.CheckIntervalSeconds = 1; // Below minimum 5s
        var (success, errors) = ConfigStore.ValidateAndSave(configPath, invalid);

        Assert.False(success);
        Assert.NotEmpty(errors);
        Assert.Equal(originalContent, File.ReadAllText(configPath));
    }
}
