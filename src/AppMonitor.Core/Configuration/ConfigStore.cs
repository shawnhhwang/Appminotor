using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppMonitor.Core.Configuration;

public static class ConfigStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() }
    };

    public static MonitorOptions CreateDefaultOptions() => new()
    {
        MonitorSettings = new MonitorSettings
        {
            StartMinimizedToTray = false
        },
        Targets = []
    };

    public static bool EnsureConfigFileExists(string configPath)
    {
        if (File.Exists(configPath))
            return false;

        var dir = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        WriteAtomic(configPath, CreateDefaultOptions());
        return true;
    }

    public static MonitorOptions LoadRaw(string configPath)
    {
        if (!File.Exists(configPath))
            return CreateDefaultOptions();

        var json = File.ReadAllText(configPath, Utf8NoBom);
        var options = JsonSerializer.Deserialize<MonitorOptions>(json, ReadOptions);
        return options ?? CreateDefaultOptions();
    }

    public static (bool Success, List<string> Errors) ValidateAndSave(string configPath, MonitorOptions rawOptions)
    {
        var (isValid, _, errors) = ConfigValidator.PrepareAndValidate(rawOptions);
        if (!isValid)
            return (false, errors);

        var dir = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        WriteAtomic(configPath, rawOptions);
        return (true, []);
    }

    public static TargetConfig DeepCloneTarget(TargetConfig source)
    {
        var json = JsonSerializer.Serialize(source, WriteOptions);
        return JsonSerializer.Deserialize<TargetConfig>(json, ReadOptions) ?? new TargetConfig();
    }

    private static void WriteAtomic(string configPath, MonitorOptions options)
    {
        var json = JsonSerializer.Serialize(options, WriteOptions);
        var tempPath = configPath + ".tmp";
        File.WriteAllText(tempPath, json, Utf8NoBom);
        File.Move(tempPath, configPath, overwrite: true);
    }
}
