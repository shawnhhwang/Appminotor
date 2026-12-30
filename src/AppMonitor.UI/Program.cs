using AppMonitor.Core.Configuration;
using AppMonitor.Core.Services;
using AppMonitor.UI.Forms;
using AppMonitor.UI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Events;

namespace AppMonitor.UI;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\AppMonitor_SingleInstance";

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "AppMonitor 已經在目前使用者的工作階段中執行，請檢查右下角系統匣圖示。",
                "AppMonitor 已在執行",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        var baseDir = AppContext.BaseDirectory;
        var configPath = Path.Combine(baseDir, "appsettings.json");
        var logDir = ResolveWritableLogDirectory(baseDir);

        var logRetentionDays = ReadLogRetentionDays(configPath);
        var uiLogSink = new UiLogSink(500);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .WriteTo.File(
                path: Path.Combine(logDir, "appmonitor-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: logRetentionDays,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}",
                shared: true)
            .WriteTo.Sink(uiLogSink, restrictedToMinimumLevel: LogEventLevel.Information)
            .CreateLogger();

        Application.ThreadException += (_, e) =>
            Log.Error(e.Exception, "UI 執行緒發生未處理例外。");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Fatal(e.ExceptionObject as Exception, "應用程式領域發生未處理例外。");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "背景 Task 發生未觀察例外。");
            e.SetObserved();
        };

        try
        {
            using var host = Host.CreateDefaultBuilder()
                .ConfigureAppConfiguration(cfg =>
                {
                    cfg.Sources.Clear();
                    cfg.SetBasePath(baseDir);
                    cfg.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
                })
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddSerilog(dispose: false);
                })
                .ConfigureServices((ctx, services) =>
                {
                    services.Configure<MonitorOptions>(ctx.Configuration);
                    services.AddHttpClient(ApiHealthCheckService.DefaultClientName);
                    services.AddHttpClient(ApiHealthCheckService.IgnoreSslClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                        {
                            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
                        });

                    services.AddSingleton<ITimeProvider>(SystemTimeProvider.Instance);
                    services.AddSingleton<IProcessMonitorService, ProcessMonitorService>();
                    services.AddSingleton<IApiHealthCheckService, ApiHealthCheckService>();
                    services.AddSingleton<MonitorOrchestrator>();
                    services.AddHostedService(sp => sp.GetRequiredService<MonitorOrchestrator>());
                    services.AddSingleton(uiLogSink);
                    services.AddSingleton<StatusIconFactory>();
                })
                .Build();

            var optionsMonitor = host.Services.GetRequiredService<IOptionsMonitor<MonitorOptions>>();
            var initialSettings = optionsMonitor.CurrentValue.MonitorSettings;
            uiLogSink.SetMaxEntries(initialSettings.MaxUiLogLines);

            var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
            StartupManager.Apply(initialSettings.AutoStartOnBoot, logger);
            using var startupSub = optionsMonitor.OnChange(opts =>
            {
                uiLogSink.SetMaxEntries(opts.MonitorSettings.MaxUiLogLines);
                StartupManager.Apply(opts.MonitorSettings.AutoStartOnBoot, logger);
            });

            Log.Information("AppMonitor 啟動中... 日誌目錄：{LogDir}", logDir);
            host.Start();

            var iconFactory = host.Services.GetRequiredService<StatusIconFactory>();
            var orchestrator = host.Services.GetRequiredService<MonitorOrchestrator>();
            using var mainForm = new MainForm(
                orchestrator,
                uiLogSink,
                iconFactory,
                configPath,
                logDir,
                initialSettings.StartMinimizedToTray);

            Application.Run(mainForm);

            host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            Log.Information("AppMonitor 已正常結束。");
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "AppMonitor 啟動失敗或異常終止。");
            MessageBox.Show(
                $"AppMonitor 啟動失敗：{ex.Message}\n請檢查 appsettings.json 與日誌檔（{logDir}）。",
                "啟動錯誤",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static int ReadLogRetentionDays(string configPath)
    {
        try
        {
            if (!File.Exists(configPath))
                return 30;

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(configPath));
            if (doc.RootElement.TryGetProperty("MonitorSettings", out var ms) &&
                ms.TryGetProperty("LogRetentionDays", out var days) &&
                days.TryGetInt32(out var val) &&
                val >= 1)
            {
                return val;
            }
        }
        catch
        {
            // Invalid JSON will be reported later by configuration loading.
        }
        return 30;
    }

    private static string ResolveWritableLogDirectory(string baseDir)
    {
        var preferred = Path.Combine(baseDir, "logs");
        if (TryEnsureWritable(preferred))
            return preferred;

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AppMonitor",
            "logs");
        TryEnsureWritable(fallback);
        return fallback;
    }

    private static bool TryEnsureWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".write-probe-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
