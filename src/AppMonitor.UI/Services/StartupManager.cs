using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AppMonitor.UI.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "AppMonitor";

    public static void Apply(bool enabled, ILogger? logger = null)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                logger?.LogWarning("無法開啟 HKCU\\{Path} 登錄鍵以設定登入自啟。", RunKeyPath);
                return;
            }

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                    return;

                var value = $"\"{exePath}\"";
                var existing = key.GetValue(AppValueName) as string;
                if (!string.Equals(existing, value, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue(AppValueName, value, RegistryValueKind.String);
                    logger?.LogInformation("已啟用當前使用者登入自動啟動（HKCU Run）。");
                }
            }
            else if (key.GetValue(AppValueName) is not null)
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
                logger?.LogInformation("已停用當前使用者登入自動啟動。");
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "更新登入自動啟動設定（HKCU Run）失敗。");
        }
    }
}
