using System.Diagnostics;
using System.Reflection;
using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;
using AppMonitor.Core.Services;
using AppMonitor.UI.Controls;
using AppMonitor.UI.Services;
using Serilog.Events;

namespace AppMonitor.UI.Forms;

public sealed class MainForm : Form
{
    private readonly MonitorOrchestrator _orchestrator;
    private readonly UiLogSink _uiLogSink;
    private readonly StatusIconFactory _iconFactory;
    private readonly string _configPath;
    private readonly string _logDir;
    private readonly bool _startMinimizedToTray;

    private TrayIconService? _trayService;
    private bool _allowExit;
    private bool _initialHidePending;
    private bool _settingsOpen;
    private bool _snapshotDirty = true;
    private bool _logDirty = true;
    private MonitorOverviewSnapshot? _latestSnapshot;

    private readonly ToolStrip _toolStrip;
    private readonly ToolStripDropDownButton _pauseButton;
    private readonly ToolStripButton _resumeButton;
    private readonly ToolStripLabel _runModeLabel;
    private readonly SplitContainer _split;
    private readonly BufferedDataGridView _grid;
    private readonly ContextMenuStrip _rowMenu;
    private readonly Panel _logPanel;
    private readonly ComboBox _logLevelFilter;
    private readonly TextBox _logTextBox;
    private readonly Button _toggleLogButton;
    private readonly StatusStrip _statusStrip;
    private readonly ToolStripStatusLabel _summaryLabel;
    private readonly ToolStripStatusLabel _countdownLabel;
    private readonly ToolStripStatusLabel _versionLabel;

    private readonly Dictionary<string, DataGridViewRow> _rowsById = new(StringComparer.OrdinalIgnoreCase);

    public MainForm(
        MonitorOrchestrator orchestrator,
        UiLogSink uiLogSink,
        StatusIconFactory iconFactory,
        string configPath,
        string logDir,
        bool startMinimizedToTray)
    {
        _orchestrator = orchestrator;
        _uiLogSink = uiLogSink;
        _iconFactory = iconFactory;
        _configPath = configPath;
        _logDir = logDir;
        _startMinimizedToTray = startMinimizedToTray;
        _initialHidePending = startMinimizedToTray;

        Text = "AppMonitor - 系統駐列與 API 監控工具";
        Size = new Size(1020, 620);
        MinimumSize = new Size(760, 420);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = _iconFactory.GetIcon(TargetState.Healthy);

        // ToolStrip
        _toolStrip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, RenderMode = ToolStripRenderMode.System };
        var btnCheckAll = new ToolStripButton("立即全部檢查");
        btnCheckAll.Click += async (_, _) => await RunSafeAsync(() => _orchestrator.CheckAllNowAsync());

        _pauseButton = new ToolStripDropDownButton("暫停監控");
        _pauseButton.DropDownItems.Add("暫停 15 分鐘", null, (_, _) => _orchestrator.SetGlobalPause(TimeSpan.FromMinutes(15)));
        _pauseButton.DropDownItems.Add("暫停 30 分鐘", null, (_, _) => _orchestrator.SetGlobalPause(TimeSpan.FromMinutes(30)));
        _pauseButton.DropDownItems.Add("暫停 60 分鐘", null, (_, _) => _orchestrator.SetGlobalPause(TimeSpan.FromMinutes(60)));
        _pauseButton.DropDownItems.Add("持續暫停（直到手動恢復）", null, (_, _) => _orchestrator.SetGlobalPause(null));

        _resumeButton = new ToolStripButton("恢復監控") { Visible = false };
        _resumeButton.Click += (_, _) => _orchestrator.ResumeGlobal();

        var btnSettings = new ToolStripButton("系統設定");
        btnSettings.Click += (_, _) => OpenSettingsDialog();

        var btnConfig = new ToolStripButton("開啟設定檔 (JSON)");
        btnConfig.Click += (_, _) => OpenPath(_configPath);

        var btnLogs = new ToolStripButton("開啟日誌資料夾");
        btnLogs.Click += (_, _) => OpenPath(_logDir);

        _runModeLabel = new ToolStripLabel("狀態：監控中") { Alignment = ToolStripItemAlignment.Right };

        _toolStrip.Items.AddRange([
            btnCheckAll,
            new ToolStripSeparator(),
            _pauseButton,
            _resumeButton,
            new ToolStripSeparator(),
            btnSettings,
            btnConfig,
            btnLogs,
            _runModeLabel
        ]);

        // DataGridView
        _grid = new BufferedDataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = SystemColors.Window,
            BorderStyle = BorderStyle.None
        };

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "State", HeaderText = "狀態", FillWeight = 12 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "名稱", FillWeight = 22 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = "類型", FillWeight = 11 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Pid", HeaderText = "PID", FillWeight = 8 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Latency", HeaderText = "延遲", FillWeight = 9 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Counts", HeaderText = "失敗/重啟", FillWeight = 9 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "LastChecked", HeaderText = "最後檢查", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Message", HeaderText = "備註", FillWeight = 27 });

        // Row context menu
        _rowMenu = new ContextMenuStrip();
        _rowMenu.Items.Add("立即檢查此項", null, async (_, _) =>
        {
            var id = GetSelectedTargetId();
            if (id is not null)
                await RunSafeAsync(() => _orchestrator.CheckTargetNowAsync(id));
        });
        _rowMenu.Items.Add("強制重啟此項", null, async (_, _) =>
        {
            var id = GetSelectedTargetId();
            if (id is not null)
                await RunSafeAsync(() => _orchestrator.ForceRestartTargetAsync(id));
        });
        _rowMenu.Items.Add("暫停 / 恢復此項", null, (_, _) =>
        {
            var id = GetSelectedTargetId();
            if (id is not null)
                _orchestrator.ToggleTargetPause(id);
        });
        _rowMenu.Items.Add("重置熔斷", null, (_, _) =>
        {
            var id = GetSelectedTargetId();
            if (id is not null)
                _orchestrator.ResetCircuit(id);
        });
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add("開啟目標資料夾", null, (_, _) =>
        {
            var snap = GetSelectedSnapshot();
            if (!string.IsNullOrWhiteSpace(snap?.FolderPath))
                OpenPath(snap.FolderPath);
        });
        _rowMenu.Items.Add("複製最後錯誤訊息", null, (_, _) =>
        {
            var snap = GetSelectedSnapshot();
            var text = snap?.LastError ?? snap?.Message;
            if (!string.IsNullOrWhiteSpace(text))
                Clipboard.SetText(text);
        });

        _grid.ContextMenuStrip = _rowMenu;
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
            {
                _grid.ClearSelection();
                _grid.Rows[e.RowIndex].Selected = true;
            }
        };

        // Live log panel
        _logPanel = new Panel { Dock = DockStyle.Fill };
        var logHeader = new Panel { Dock = DockStyle.Top, Height = 28, Padding = new Padding(4, 2, 4, 2) };

        _toggleLogButton = new Button
        {
            Text = "▼ 即時日誌",
            Width = 100,
            Dock = DockStyle.Left,
            FlatStyle = FlatStyle.Standard
        };
        _toggleLogButton.Click += (_, _) => ToggleLogPanel();

        var lblLevel = new Label
        {
            Text = "  層級：",
            AutoSize = true,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleCenter
        };

        _logLevelFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            Dock = DockStyle.Left
        };
        _logLevelFilter.Items.AddRange(["全部", "Information", "Warning", "Error"]);
        _logLevelFilter.SelectedIndex = 0;
        _logLevelFilter.SelectedIndexChanged += (_, _) => RefreshLogView();

        var btnClearLog = new Button
        {
            Text = "清空畫面",
            Width = 80,
            Dock = DockStyle.Right
        };
        btnClearLog.Click += (_, _) =>
        {
            _uiLogSink.Clear();
            _logTextBox?.Clear();
        };

        logHeader.Controls.Add(btnClearLog);
        logHeader.Controls.Add(_logLevelFilter);
        logHeader.Controls.Add(lblLevel);
        logHeader.Controls.Add(_toggleLogButton);

        _logTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            WordWrap = false,
            Font = new Font("Consolas", 9f),
            BackColor = Color.FromArgb(24, 26, 30),
            ForeColor = Color.FromArgb(220, 224, 230)
        };

        _logPanel.Controls.Add(_logTextBox);
        _logPanel.Controls.Add(logHeader);

        // Split container
        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 360,
            Panel2MinSize = 28
        };
        _split.Panel1.Controls.Add(_grid);
        _split.Panel2.Controls.Add(_logPanel);

        // StatusStrip
        _statusStrip = new StatusStrip();
        _summaryLabel = new ToolStripStatusLabel("初始化中...") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        _countdownLabel = new ToolStripStatusLabel("下次檢查：-- 秒");
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.1.0";
        _versionLabel = new ToolStripStatusLabel($"v{version}");
        _statusStrip.Items.AddRange([_summaryLabel, _countdownLabel, _versionLabel]);

        Controls.Add(_split);
        Controls.Add(_toolStrip);
        Controls.Add(_statusStrip);

        // Tray icon service
        _trayService = new TrayIconService(
            _iconFactory,
            showWindow: RestoreFromTray,
            checkAllNow: () => _ = RunSafeAsync(() => _orchestrator.CheckAllNowAsync()),
            pauseGlobal: d => _orchestrator.SetGlobalPause(d),
            resumeGlobal: _orchestrator.ResumeGlobal,
            openSettings: OpenSettingsDialog,
            openConfig: () => OpenPath(_configPath),
            openLogs: () => OpenPath(_logDir),
            requestExit: ConfirmAndExit);

        _orchestrator.SnapshotUpdated += OnSnapshotUpdated;
        _uiLogSink.EntryAdded += OnLogEntryAdded;

        FormClosing += OnFormClosing;
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
                Hide();
        };

        _latestSnapshot = _orchestrator.GetSnapshot();
        ApplySnapshotToTray(_latestSnapshot);
        if (!_startMinimizedToTray)
        {
            RenderSnapshot(_latestSnapshot);
            RefreshLogView();
            _snapshotDirty = false;
            _logDirty = false;
        }
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_initialHidePending && value)
        {
            _initialHidePending = false;
            if (!IsHandleCreated)
                CreateHandle();
            base.SetVisibleCore(false);
            return;
        }

        base.SetVisibleCore(value);
    }

    private void OnSnapshotUpdated(MonitorOverviewSnapshot snapshot)
    {
        _latestSnapshot = snapshot;
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;

                ApplySnapshotToTray(snapshot);
                if (!Visible)
                {
                    _snapshotDirty = true;
                    return;
                }

                RenderSnapshot(snapshot);
                _snapshotDirty = false;
            });
        }
        catch (InvalidOperationException)
        {
            // Handle destroyed during shutdown.
        }
    }

    private void OnLogEntryAdded(UiLogEntry entry)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;

                if (!Visible || _split.Panel2Collapsed)
                {
                    _logDirty = true;
                    return;
                }

                if (!MatchesLogFilter(entry.Level))
                    return;

                _logTextBox.AppendText(entry.FormattedLine + Environment.NewLine);
                TrimLogTextBoxIfNeeded();
            });
        }
        catch (InvalidOperationException)
        {
            // Shutdown.
        }
    }

    private void ApplySnapshotToTray(MonitorOverviewSnapshot snapshot)
    {
        _trayService?.UpdateStatus(snapshot);
        Icon = _iconFactory.GetIcon(snapshot.OverallState);
    }

    private void RenderSnapshot(MonitorOverviewSnapshot snapshot)
    {
        _pauseButton.Visible = !snapshot.IsGloballyPaused;
        _resumeButton.Visible = snapshot.IsGloballyPaused;

        if (snapshot.IsGloballyPaused)
        {
            _runModeLabel.Text = snapshot.PauseUntil.HasValue
                ? $"狀態：維護暫停（至 {snapshot.PauseUntil.Value.LocalDateTime:HH:mm:ss}）"
                : "狀態：維護暫停（手動恢復）";
            _countdownLabel.Text = "已暫停";
        }
        else
        {
            _runModeLabel.Text = "狀態：監控中";
            _countdownLabel.Text = $"下次檢查：{snapshot.SecondsUntilNextCheck} 秒";
        }

        _summaryLabel.Text =
            $"監控共 {snapshot.Targets.Count} 項（正常 {snapshot.HealthyCount} / 緩慢 {snapshot.DegradedCount} / 異常 {snapshot.ProblemCount} / 暫停 {snapshot.PausedCount}）";

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in snapshot.Targets)
        {
            seen.Add(target.Id);
            if (!_rowsById.TryGetValue(target.Id, out var row))
            {
                var idx = _grid.Rows.Add();
                row = _grid.Rows[idx];
                row.Tag = target.Id;
                _rowsById[target.Id] = row;
            }

            row.Cells["State"].Value = FormatStateText(target.State);
            row.Cells["State"].Style.ForeColor = FormatStateColor(target.State);
            row.Cells["Name"].Value = target.Name;
            row.Cells["Type"].Value = FormatTypeText(target.Type);
            row.Cells["Pid"].Value = target.Pid?.ToString() ?? "-";
            row.Cells["Latency"].Value = target.LatencyMs.HasValue ? $"{target.LatencyMs.Value} ms" : "-";
            row.Cells["Counts"].Value = $"{target.ConsecutiveFailures} / {target.RestartsInWindow}";
            row.Cells["LastChecked"].Value = target.LastCheckedAt?.LocalDateTime.ToString("HH:mm:ss") ?? "-";
            row.Cells["Message"].Value = target.Message;
        }

        var removed = _rowsById.Keys.Where(id => !seen.Contains(id)).ToList();
        foreach (var id in removed)
        {
            _grid.Rows.Remove(_rowsById[id]);
            _rowsById.Remove(id);
        }
    }

    private void RefreshLogView()
    {
        var entries = _uiLogSink.GetSnapshot()
            .Where(e => MatchesLogFilter(e.Level))
            .Select(e => e.FormattedLine);

        _logTextBox.Text = string.Join(Environment.NewLine, entries);
        if (_logTextBox.TextLength > 0)
            _logTextBox.AppendText(Environment.NewLine);

        _logTextBox.SelectionStart = _logTextBox.TextLength;
        _logTextBox.ScrollToCaret();
        _logDirty = false;
    }

    private void TrimLogTextBoxIfNeeded()
    {
        var maxLines = Math.Max(50, _orchestrator.CurrentOptions.MonitorSettings.MaxUiLogLines);
        if (_logTextBox.Lines.Length > maxLines + 100)
        {
            RefreshLogView();
        }
    }

    private bool MatchesLogFilter(LogEventLevel level) => _logLevelFilter.SelectedIndex switch
    {
        1 => level >= LogEventLevel.Information,
        2 => level >= LogEventLevel.Warning,
        3 => level >= LogEventLevel.Error,
        _ => true
    };

    private void ToggleLogPanel()
    {
        if (_logTextBox.Visible)
        {
            _logTextBox.Visible = false;
            _split.SplitterDistance = Math.Max(100, _split.Height - 36);
            _toggleLogButton.Text = "▲ 即時日誌";
        }
        else
        {
            _logTextBox.Visible = true;
            _split.SplitterDistance = Math.Max(150, _split.Height - 190);
            _toggleLogButton.Text = "▼ 即時日誌";
            if (_logDirty)
                RefreshLogView();
        }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();

        if (_snapshotDirty && _latestSnapshot is not null)
        {
            RenderSnapshot(_latestSnapshot);
            _snapshotDirty = false;
        }

        if (_logDirty)
        {
            RefreshLogView();
        }
    }

    private void OpenSettingsDialog()
    {
        if (_settingsOpen)
        {
            if (!Visible)
                RestoreFromTray();
            Activate();
            return;
        }

        _settingsOpen = true;
        try
        {
            using var dlg = new SettingsForm(_configPath, OpenPath);
            IWin32Window? owner = Visible ? this : null;
            if (owner is null)
                dlg.StartPosition = FormStartPosition.CenterScreen;
            dlg.ShowDialog(owner);
        }
        finally
        {
            _settingsOpen = false;
        }
    }

    private void ConfirmAndExit()
    {
        var result = MessageBox.Show(
            this,
            "確定要結束 AppMonitor 嗎？結束後將停止監控所有常駐程式與 API。",
            "確認結束",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (result == DialogResult.Yes)
        {
            _allowExit = true;
            Close();
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _orchestrator.SnapshotUpdated -= OnSnapshotUpdated;
        _uiLogSink.EntryAdded -= OnLogEntryAdded;
    }

    private string? GetSelectedTargetId()
    {
        if (_grid.SelectedRows.Count == 0)
            return null;

        return _grid.SelectedRows[0].Tag as string;
    }

    private TargetRuntimeSnapshot? GetSelectedSnapshot()
    {
        var id = GetSelectedTargetId();
        if (id is null || _latestSnapshot is null)
            return null;

        return _latestSnapshot.Targets.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private async Task RunSafeAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"操作失敗：{ex.Message}", "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void OpenPath(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            else
            {
                MessageBox.Show($"找不到路徑：{path}", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"無法開啟路徑：{ex.Message}", "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string FormatStateText(TargetState state) => state switch
    {
        TargetState.Pending => "● 等待中",
        TargetState.Healthy => "● 正常",
        TargetState.Degraded => "● 緩慢",
        TargetState.Failing => "● 異常",
        TargetState.Restarting => "● 重啟中",
        TargetState.Cooldown => "● 寬限中",
        TargetState.CircuitOpen => "● 熔斷",
        TargetState.Paused => "● 暫停",
        _ => state.ToString()
    };

    private static Color FormatStateColor(TargetState state) => state switch
    {
        TargetState.Healthy => Color.FromArgb(30, 130, 55),
        TargetState.Degraded => Color.FromArgb(190, 130, 0),
        TargetState.Failing or TargetState.CircuitOpen => Color.FromArgb(200, 35, 50),
        TargetState.Restarting => Color.FromArgb(0, 102, 204),
        TargetState.Cooldown => Color.FromArgb(111, 66, 193),
        TargetState.Paused => Color.Gray,
        _ => Color.DimGray
    };

    private static string FormatTypeText(TargetType type) => type switch
    {
        TargetType.Process => "Process",
        TargetType.ProcessAndApi => "Process+API",
        TargetType.ApiOnly => "ApiOnly",
        _ => type.ToString()
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _trayService?.Dispose();
            _rowMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
