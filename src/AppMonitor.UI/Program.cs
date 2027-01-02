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
    private const int VisualStepDelayMs = 80;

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
        string logDir = baseDir;
        IHost? host = null;
        IDisposable? startupSub = null;
        MainForm? mainForm = null;
        var loggerInitialized = false;

        try
        {
            using var splash = new StartupLoadingForm(async progress =>
            {
                // Step 1: Environment, default config self-healing, and logging
                progress.Report(new StartupStepProgress(0, 15, "正在初始化執行環境與日誌系統..."));
                var uiLogSink = new UiLogSink(500);
                var createdDefaultConfig = false;
                await Task.Run(() =>
                {
                    logDir = ResolveWritableLogDirectory(baseDir);
                    createdDefaultConfig = ConfigStore.EnsureConfigFileExists(configPath);
                    var logRetentionDays = ReadLogRetentionDays(configPath);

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

                    loggerInitialized = true;
                });

                Application.ThreadException += (_, e) =>
                    Log.Error(e.Exception, "UI 執行緒發生未處理例外。");
                AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                    Log.Fatal(e.ExceptionObject as Exception, "應用程式領域發生未處理例外。");
                TaskScheduler.UnobservedTaskException += (_, e) =>
                {
                    Log.Error(e.Exception, "背景 Task 發生未觀察例外。");
                    e.SetObserved();
                };

                if (createdDefaultConfig)
                    Log.Warning("找不到 appsettings.json，已自動建立預設設定檔：{ConfigPath}", configPath);

                Log.Information("AppMonitor 啟動中... 日誌目錄：{LogDir}", logDir);
                await Task.Delay(VisualStepDelayMs);

                // Step 2: Validate configuration file
                progress.Report(new StartupStepProgress(1, 35, "正在載入並驗證 appsettings.json..."));
                await Task.Run(() =>
                {
                    try
                    {
                        var raw = ConfigStore.LoadRaw(configPath);
                        var (isValid, _, errors) = ConfigValidator.PrepareAndValidate(raw);
                        if (!isValid)
                        {
                            Log.Warning("設定檔驗證發現 {Count} 項問題：{Errors}", errors.Count, string.Join(" | ", errors));
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "讀取 appsettings.json 時發生例外，將在主程式中回報。");
                    }
                });
                await Task.Delay(VisualStepDelayMs);

                // Step 3: Build DI host and monitoring services
                progress.Report(new StartupStepProgress(2, 55, "正在建立核心服務與監控排程器..."));
                host = await Task.Run(() => Host.CreateDefaultBuilder()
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
                    .Build());
                await Task.Delay(VisualStepDelayMs);

                // Step 4: Apply startup integration and start background engine
                progress.Report(new StartupStepProgress(3, 75, "正在套用登入啟動設定並啟動背景引擎..."));
                var optionsMonitor = host.Services.GetRequiredService<IOptionsMonitor<MonitorOptions>>();
                var initialSettings = optionsMonitor.CurrentValue.MonitorSettings;
                uiLogSink.SetMaxEntries(initialSettings.MaxUiLogLines);

                var startupLogger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
                StartupManager.Apply(initialSettings.AutoStartOnBoot, startupLogger);
                startupSub = optionsMonitor.OnChange(opts =>
                {
                    uiLogSink.SetMaxEntries(opts.MonitorSettings.MaxUiLogLines);
                    StartupManager.Apply(opts.MonitorSettings.AutoStartOnBoot, startupLogger);
                });

                await host.StartAsync();
                await Task.Delay(VisualStepDelayMs);

                // Step 5: Construct MainForm on UI thread
                progress.Report(new StartupStepProgress(4, 92, "正在準備主視窗與系統匣介面..."));
                var iconFactory = host.Services.GetRequiredService<StatusIconFactory>();
                var orchestrator = host.Services.GetRequiredService<MonitorOrchestrator>();
                mainForm = new MainForm(
                    orchestrator,
                    uiLogSink,
                    iconFactory,
                    configPath,
                    logDir,
                    initialSettings.StartMinimizedToTray);

                var readyMessage = initialSettings.StartMinimizedToTray
                    ? "已就緒，即將縮小至系統匣..."
                    : "已就緒，即將開啟主視窗...";
                progress.Report(new StartupStepProgress(4, 100, readyMessage));
                await Task.Delay(VisualStepDelayMs);
            });

            var result = splash.ShowDialog();
            if (result != DialogResult.OK || mainForm is null)
            {
                if (splash.StartupError is not null)
                    throw splash.StartupError;
                return;
            }

            Application.Run(mainForm);

            if (host is not null)
                host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

            if (loggerInitialized)
                Log.Information("AppMonitor 已正常結束。");
        }
        catch (Exception ex)
        {
            if (loggerInitialized)
                Log.Fatal(ex, "AppMonitor 啟動失敗或異常終止。");

            MessageBox.Show(
                $"AppMonitor 啟動失敗：{ex.Message}\n請檢查 appsettings.json 與日誌檔（{logDir}）。",
                "啟動錯誤",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            mainForm?.Dispose();
            startupSub?.Dispose();
            host?.Dispose();
            if (loggerInitialized)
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
