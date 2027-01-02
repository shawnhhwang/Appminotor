using AppMonitor.Core.Configuration;
using AppMonitor.UI.Controls;

namespace AppMonitor.UI.Forms;

public sealed class SettingsForm : Form
{
    private readonly string _configPath;
    private readonly Action<string> _openPath;
    private readonly List<TargetConfig> _targets;

    // General tab
    private readonly NumericUpDown _numCheckInterval;
    private readonly NumericUpDown _numMaxConcurrency;
    private readonly CheckBox _chkStartMinimized;
    private readonly CheckBox _chkAutoStart;
    private readonly NumericUpDown _numLogRetention;
    private readonly CheckBox _chkLogHealthy;
    private readonly NumericUpDown _numMaxUiLogLines;

    // Defaults tab
    private readonly NumericUpDown _numDefThreshold;
    private readonly CheckBox _chkDefImmediate;
    private readonly NumericUpDown _numDefGrace;
    private readonly NumericUpDown _numDefKillTimeout;
    private readonly NumericUpDown _numDefCooldown;
    private readonly NumericUpDown _numDefMaxRestarts;
    private readonly NumericUpDown _numDefWindowMin;
    private readonly NumericUpDown _numDefCircuitReset;

    // Targets tab
    private readonly BufferedDataGridView _targetsGrid;

    public SettingsForm(string configPath, Action<string> openPath)
    {
        _configPath = configPath;
        _openPath = openPath;

        MonitorOptions loaded;
        try
        {
            loaded = ConfigStore.LoadRaw(configPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"讀取設定檔失敗，將載入預設值：\n{ex.Message}",
                "讀取設定檔錯誤",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            loaded = ConfigStore.CreateDefaultOptions();
        }

        var settings = loaded.MonitorSettings ?? new MonitorSettings();
        var defaults = settings.Defaults ?? new TargetDefaults();
        _targets = (loaded.Targets ?? []).Select(ConfigStore.DeepCloneTarget).ToList();

        Text = "AppMonitor - 系統設定";
        Size = new Size(780, 560);
        MinimumSize = new Size(680, 480);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 5) };

        // --- Tab 1: General ---
        var tabGeneral = new TabPage("一般設定") { Padding = new Padding(16) };
        var genTable = CreateTable(7);

        _numCheckInterval = new NumericUpDown { Minimum = 5, Maximum = 86400, Value = Math.Clamp(settings.CheckIntervalSeconds, 5, 86400), Width = 110 };
        _numMaxConcurrency = new NumericUpDown { Minimum = 1, Maximum = 32, Value = Math.Clamp(settings.MaxConcurrency, 1, 32), Width = 110 };
        _chkStartMinimized = new CheckBox { Text = "啟動完成後自動隱藏至系統匣", Checked = settings.StartMinimizedToTray, AutoSize = true };
        _chkAutoStart = new CheckBox { Text = "登入 Windows 時自動啟動（HKCU Run，免管理員權限）", Checked = settings.AutoStartOnBoot, AutoSize = true };
        _numLogRetention = new NumericUpDown { Minimum = 1, Maximum = 3650, Value = Math.Clamp(settings.LogRetentionDays, 1, 3650), Width = 110 };
        _chkLogHealthy = new CheckBox { Text = "將例行正常檢查也寫入文字日誌（除錯用）", Checked = settings.LogHealthyChecks, AutoSize = true };
        _numMaxUiLogLines = new NumericUpDown { Minimum = 50, Maximum = 10000, Increment = 50, Value = Math.Clamp(settings.MaxUiLogLines, 50, 10000), Width = 110 };

        AddRow(genTable, 0, "檢查週期 (秒)：", _numCheckInterval);
        AddRow(genTable, 1, "最大平行檢查數 (1～32)：", _numMaxConcurrency);
        AddRow(genTable, 2, "啟動視窗行為：", _chkStartMinimized);
        AddRow(genTable, 3, "開機 / 登入自啟：", _chkAutoStart);

        var retentionFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        retentionFlow.Controls.Add(_numLogRetention);
        retentionFlow.Controls.Add(new Label { Text = "  （變更於下次重啟後生效）", ForeColor = Color.Gray, AutoSize = true, Margin = new Padding(4, 5, 0, 0) });
        AddRow(genTable, 4, "文字日誌保留天數：", retentionFlow);

        AddRow(genTable, 5, "正常檢查紀錄：", _chkLogHealthy);
        AddRow(genTable, 6, "UI 即時日誌行數上限：", _numMaxUiLogLines);

        tabGeneral.Controls.Add(genTable);
        tabs.TabPages.Add(tabGeneral);

        // --- Tab 2: Defaults ---
        var tabDefaults = new TabPage("預設防護與熔斷") { Padding = new Padding(16) };
        var defHint = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            ForeColor = Color.FromArgb(80, 90, 105),
            Text = "以下為全域預設值；個別監控目標可在「進階防護覆寫」分頁單獨覆寫。"
        };
        var defTable = CreateTable(8);

        _numDefThreshold = new NumericUpDown { Minimum = 1, Maximum = 100, Value = Math.Clamp(defaults.ConsecutiveFailureThreshold, 1, 100), Width = 110 };
        _chkDefImmediate = new CheckBox { Text = "當程序完全未執行時立即拉起（不需等滿連續失敗次數）", Checked = defaults.RestartImmediatelyWhenNotRunning, AutoSize = true };
        _numDefGrace = new NumericUpDown { Minimum = 0, Maximum = 3600, Value = Math.Clamp(defaults.StartupGracePeriodSeconds, 0, 3600), Width = 110 };
        _numDefKillTimeout = new NumericUpDown { Minimum = 1, Maximum = 300, Value = Math.Clamp(defaults.KillTimeoutSeconds, 1, 300), Width = 110 };
        _numDefCooldown = new NumericUpDown { Minimum = 0, Maximum = 3600, Value = Math.Clamp(defaults.MinRestartCooldownSeconds, 0, 3600), Width = 110 };
        _numDefMaxRestarts = new NumericUpDown { Minimum = 1, Maximum = 100, Value = Math.Clamp(defaults.MaxRestartsInWindow, 1, 100), Width = 110 };
        _numDefWindowMin = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = Math.Clamp(defaults.RestartWindowMinutes, 1, 1440), Width = 110 };
        _numDefCircuitReset = new NumericUpDown { Minimum = 0, Maximum = 1440, Value = Math.Clamp(defaults.CircuitResetMinutes, 0, 1440), Width = 110 };

        AddRow(defTable, 0, "連續失敗重啟閾值 (次)：", _numDefThreshold);
        AddRow(defTable, 1, "未執行立即啟動：", _chkDefImmediate);
        AddRow(defTable, 2, "啟動寬限期 (秒)：", _numDefGrace);
        AddRow(defTable, 3, "強制終止逾時 (秒)：", _numDefKillTimeout);
        AddRow(defTable, 4, "兩次重啟最小冷卻 (秒)：", _numDefCooldown);
        AddRow(defTable, 5, "時間窗最大重啟次數 (次)：", _numDefMaxRestarts);
        AddRow(defTable, 6, "防風暴時間窗 (分鐘)：", _numDefWindowMin);

        var resetFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        resetFlow.Controls.Add(_numDefCircuitReset);
        resetFlow.Controls.Add(new Label { Text = "  （0 代表進入熔斷後須手動重置）", ForeColor = Color.Gray, AutoSize = true, Margin = new Padding(4, 5, 0, 0) });
        AddRow(defTable, 7, "熔斷自動重置 (分鐘)：", resetFlow);

        tabDefaults.Controls.Add(defTable);
        tabDefaults.Controls.Add(defHint);
        tabs.TabPages.Add(tabDefaults);

        // --- Tab 3: Targets ---
        var tabTargets = new TabPage("監控目標管理") { Padding = new Padding(10) };
        var targetBar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, RenderMode = ToolStripRenderMode.System };

        var btnAdd = new ToolStripButton("新增");
        btnAdd.Click += (_, _) => AddTarget();

        var btnEdit = new ToolStripButton("編輯");
        btnEdit.Click += (_, _) => EditSelectedTarget();

        var btnCopy = new ToolStripButton("複製");
        btnCopy.Click += (_, _) => DuplicateSelectedTarget();

        var btnDelete = new ToolStripButton("刪除");
        btnDelete.Click += (_, _) => DeleteSelectedTarget();

        var btnUp = new ToolStripButton("上移");
        btnUp.Click += (_, _) => MoveSelectedTarget(-1);

        var btnDown = new ToolStripButton("下移");
        btnDown.Click += (_, _) => MoveSelectedTarget(1);

        targetBar.Items.AddRange([btnAdd, btnEdit, btnCopy, btnDelete, new ToolStripSeparator(), btnUp, btnDown]);

        _targetsGrid = new BufferedDataGridView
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
            BackgroundColor = SystemColors.Window
        };
        _targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Enabled", HeaderText = "啟用", FillWeight = 8 });
        _targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", HeaderText = "ID", FillWeight = 18 });
        _targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "名稱", FillWeight = 24 });
        _targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Type", HeaderText = "類型", FillWeight = 14 });
        _targetsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Summary", HeaderText = "目標摘要", FillWeight = 36 });
        _targetsGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
                EditSelectedTarget();
        };

        tabTargets.Controls.Add(_targetsGrid);
        tabTargets.Controls.Add(targetBar);
        tabs.TabPages.Add(tabTargets);

        // Bottom bar
        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10, 8, 12, 8) };
        var btnOpenRaw = new Button { Text = "開啟原始 JSON", Width = 120, Height = 30, Dock = DockStyle.Left };
        btnOpenRaw.Click += (_, _) => _openPath(_configPath);

        var rightButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false
        };
        var btnCancel = new Button { Text = "取消", Width = 86, Height = 30, DialogResult = DialogResult.Cancel };
        var btnSave = new Button { Text = "儲存並套用", Width = 110, Height = 30 };
        btnSave.Click += OnSaveClick;

        rightButtons.Controls.Add(btnCancel);
        rightButtons.Controls.Add(btnSave);

        bottomBar.Controls.Add(rightButtons);
        bottomBar.Controls.Add(btnOpenRaw);

        Controls.Add(tabs);
        Controls.Add(bottomBar);
        AcceptButton = btnSave;
        CancelButton = btnCancel;

        RefreshTargetsGrid();
    }

    private TargetDefaults BuildCurrentDefaults() => new()
    {
        ConsecutiveFailureThreshold = (int)_numDefThreshold.Value,
        RestartImmediatelyWhenNotRunning = _chkDefImmediate.Checked,
        StartupGracePeriodSeconds = (int)_numDefGrace.Value,
        KillTimeoutSeconds = (int)_numDefKillTimeout.Value,
        MinRestartCooldownSeconds = (int)_numDefCooldown.Value,
        MaxRestartsInWindow = (int)_numDefMaxRestarts.Value,
        RestartWindowMinutes = (int)_numDefWindowMin.Value,
        CircuitResetMinutes = (int)_numDefCircuitReset.Value
    };

    private void RefreshTargetsGrid(int? selectIndex = null)
    {
        _targetsGrid.Rows.Clear();
        for (var i = 0; i < _targets.Count; i++)
        {
            var t = _targets[i];
            var summary = t.Type switch
            {
                TargetType.Process => t.Process?.ProcessName ?? string.Empty,
                TargetType.ApiOnly => t.ApiCheck?.Url ?? string.Empty,
                TargetType.ProcessAndApi => $"{t.Process?.ProcessName} | {t.ApiCheck?.Url}",
                _ => string.Empty
            };

            _targetsGrid.Rows.Add(
                t.Enabled ? "✓" : "停用",
                t.Id,
                t.Name,
                t.Type.ToString(),
                summary);
        }

        if (_targetsGrid.Rows.Count > 0)
        {
            var idx = Math.Clamp(selectIndex ?? 0, 0, _targetsGrid.Rows.Count - 1);
            _targetsGrid.ClearSelection();
            _targetsGrid.Rows[idx].Selected = true;
        }
    }

    private int GetSelectedIndex() =>
        _targetsGrid.SelectedRows.Count > 0 ? _targetsGrid.SelectedRows[0].Index : -1;

    private void AddTarget()
    {
        using var dlg = new TargetEditForm(null, BuildCurrentDefaults());
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.EditedTarget is not null)
        {
            if (_targets.Any(t => string.Equals(t.Id, dlg.EditedTarget.Id, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, $"目標 ID「{dlg.EditedTarget.Id}」已存在，請使用唯一 ID。", "ID 重複", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _targets.Add(dlg.EditedTarget);
            RefreshTargetsGrid(_targets.Count - 1);
        }
    }

    private void EditSelectedTarget()
    {
        var idx = GetSelectedIndex();
        if (idx < 0 || idx >= _targets.Count)
            return;

        using var dlg = new TargetEditForm(_targets[idx], BuildCurrentDefaults());
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.EditedTarget is not null)
        {
            var duplicate = _targets
                .Select((t, i) => (t, i))
                .Any(x => x.i != idx && string.Equals(x.t.Id, dlg.EditedTarget.Id, StringComparison.OrdinalIgnoreCase));
            if (duplicate)
            {
                MessageBox.Show(this, $"目標 ID「{dlg.EditedTarget.Id}」已存在，請使用唯一 ID。", "ID 重複", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _targets[idx] = dlg.EditedTarget;
            RefreshTargetsGrid(idx);
        }
    }

    private void DuplicateSelectedTarget()
    {
        var idx = GetSelectedIndex();
        if (idx < 0 || idx >= _targets.Count)
            return;

        var copy = ConfigStore.DeepCloneTarget(_targets[idx]);
        var baseId = copy.Id;
        var suffix = 2;
        while (_targets.Any(t => string.Equals(t.Id, $"{baseId}-{suffix}", StringComparison.OrdinalIgnoreCase)))
            suffix++;

        copy.Id = $"{baseId}-{suffix}";
        copy.Name = $"{copy.Name} (複製)";
        _targets.Insert(idx + 1, copy);
        RefreshTargetsGrid(idx + 1);
    }

    private void DeleteSelectedTarget()
    {
        var idx = GetSelectedIndex();
        if (idx < 0 || idx >= _targets.Count)
            return;

        var target = _targets[idx];
        var confirm = MessageBox.Show(
            this,
            $"確定要刪除監控目標「{target.Name} ({target.Id})」嗎？",
            "確認刪除",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes)
            return;

        _targets.RemoveAt(idx);
        RefreshTargetsGrid(Math.Min(idx, _targets.Count - 1));
    }

    private void MoveSelectedTarget(int delta)
    {
        var idx = GetSelectedIndex();
        if (idx < 0)
            return;

        var targetIdx = idx + delta;
        if (targetIdx < 0 || targetIdx >= _targets.Count)
            return;

        (_targets[idx], _targets[targetIdx]) = (_targets[targetIdx], _targets[idx]);
        RefreshTargetsGrid(targetIdx);
    }

    private void OnSaveClick(object? sender, EventArgs e)
    {
        var options = new MonitorOptions
        {
            MonitorSettings = new MonitorSettings
            {
                CheckIntervalSeconds = (int)_numCheckInterval.Value,
                MaxConcurrency = (int)_numMaxConcurrency.Value,
                StartMinimizedToTray = _chkStartMinimized.Checked,
                AutoStartOnBoot = _chkAutoStart.Checked,
                LogRetentionDays = (int)_numLogRetention.Value,
                LogHealthyChecks = _chkLogHealthy.Checked,
                MaxUiLogLines = (int)_numMaxUiLogLines.Value,
                Defaults = BuildCurrentDefaults()
            },
            Targets = _targets.Select(ConfigStore.DeepCloneTarget).ToList()
        };

        try
        {
            var (success, errors) = ConfigStore.ValidateAndSave(_configPath, options);
            if (!success)
            {
                MessageBox.Show(
                    this,
                    "設定驗證失敗，未儲存：\n• " + string.Join("\n• ", errors),
                    "驗證錯誤",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"寫入設定檔失敗：\n{ex.Message}\n\n請確認程式目錄具有寫入權限。",
                "儲存失敗",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private static TableLayoutPanel CreateTable(int rowCount)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = rowCount,
            Padding = new Padding(4)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private static void AddRow(TableLayoutPanel table, int row, string labelText, Control control)
    {
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        var label = new Label
        {
            Text = labelText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        control.Margin = new Padding(4, 5, 4, 4);
        table.Controls.Add(label, 0, row);
        table.Controls.Add(control, 1, row);
    }
}
