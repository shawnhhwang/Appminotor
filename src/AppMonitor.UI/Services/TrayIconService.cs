using AppMonitor.Core.Models;
using AppMonitor.Core.Services;

namespace AppMonitor.UI.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly StatusIconFactory _iconFactory;
    private readonly ToolStripMenuItem _pauseMenu;
    private readonly ToolStripMenuItem _resumeMenu;
    private bool _disposed;

    public TrayIconService(
        StatusIconFactory iconFactory,
        Action showWindow,
        Action checkAllNow,
        Action<TimeSpan?> pauseGlobal,
        Action resumeGlobal,
        Action openSettings,
        Action openConfig,
        Action openLogs,
        Action requestExit)
    {
        _iconFactory = iconFactory;
        _menu = new ContextMenuStrip();

        _menu.Items.Add("顯示主視窗", null, (_, _) => showWindow());
        _menu.Items.Add("立即全部檢查", null, (_, _) => checkAllNow());
        _menu.Items.Add(new ToolStripSeparator());

        _pauseMenu = new ToolStripMenuItem("暫停監控");
        _pauseMenu.DropDownItems.Add("暫停 15 分鐘", null, (_, _) => pauseGlobal(TimeSpan.FromMinutes(15)));
        _pauseMenu.DropDownItems.Add("暫停 30 分鐘", null, (_, _) => pauseGlobal(TimeSpan.FromMinutes(30)));
        _pauseMenu.DropDownItems.Add("暫停 60 分鐘", null, (_, _) => pauseGlobal(TimeSpan.FromMinutes(60)));
        _pauseMenu.DropDownItems.Add("持續暫停（直到手動恢復）", null, (_, _) => pauseGlobal(null));

        _resumeMenu = new ToolStripMenuItem("恢復監控", null, (_, _) => resumeGlobal())
        {
            Visible = false
        };

        _menu.Items.Add(_pauseMenu);
        _menu.Items.Add(_resumeMenu);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("系統設定", null, (_, _) => openSettings());
        _menu.Items.Add("開啟設定檔 (appsettings.json)", null, (_, _) => openConfig());
        _menu.Items.Add("開啟日誌資料夾", null, (_, _) => openLogs());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("結束 AppMonitor", null, (_, _) => requestExit());

        _notifyIcon = new NotifyIcon
        {
            Icon = _iconFactory.GetIcon(TargetState.Healthy),
            Text = "AppMonitor - 啟動中",
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => showWindow();
    }

    public void UpdateStatus(MonitorOverviewSnapshot snapshot)
    {
        if (_disposed)
            return;

        _notifyIcon.Icon = _iconFactory.GetIcon(snapshot.OverallState);
        _pauseMenu.Visible = !snapshot.IsGloballyPaused;
        _resumeMenu.Visible = snapshot.IsGloballyPaused;

        var statusText = snapshot.IsGloballyPaused
            ? "AppMonitor - 已暫停"
            : $"AppMonitor - 正常 {snapshot.HealthyCount} / 緩慢 {snapshot.DegradedCount} / 異常 {snapshot.ProblemCount}";

        // NotifyIcon.Text has a hard 63-char limit on older Windows APIs; keep <= 63 chars.
        _notifyIcon.Text = statusText.Length > 63 ? statusText[..63] : statusText;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
