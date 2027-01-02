using AppMonitor.Core.Configuration;

namespace AppMonitor.UI.Forms;

public sealed class TargetEditForm : Form
{
    private readonly TextBox _txtId;
    private readonly TextBox _txtName;
    private readonly CheckBox _chkEnabled;
    private readonly ComboBox _cmbType;

    // Process tab
    private readonly Label _lblProcessNotice;
    private readonly Panel _processFieldsPanel;
    private readonly TextBox _txtProcessName;
    private readonly TextBox _txtExePath;
    private readonly TextBox _txtStartExePath;
    private readonly TextBox _txtWorkingDir;
    private readonly TextBox _txtArguments;
    private readonly TextBox _txtCmdContains;
    private readonly ComboBox _cmbWindowStyle;
    private readonly CheckBox _chkUseShellExecute;
    private readonly CheckBox _chkCheckResponding;
    private readonly CheckBox _chkGracefulClose;
    private readonly NumericUpDown _numGracefulTimeout;

    // API tab
    private readonly Label _lblApiNotice;
    private readonly Panel _apiFieldsPanel;
    private readonly TextBox _txtApiUrl;
    private readonly ComboBox _cmbApiMethod;
    private readonly NumericUpDown _numApiTimeout;
    private readonly TextBox _txtStatusCodes;
    private readonly TextBox _txtExpectedContains;
    private readonly NumericUpDown _numLatencyWarn;
    private readonly CheckBox _chkIgnoreSsl;
    private readonly TextBox _txtContentType;
    private readonly TextBox _txtRequestBody;
    private readonly TextBox _txtHeaders;

    // Advanced overrides tab
    private readonly CheckBox _chkOvrThreshold;
    private readonly NumericUpDown _numOvrThreshold;
    private readonly CheckBox _chkOvrImmediate;
    private readonly CheckBox _valOvrImmediate;
    private readonly CheckBox _chkOvrGrace;
    private readonly NumericUpDown _numOvrGrace;
    private readonly CheckBox _chkOvrKillTimeout;
    private readonly NumericUpDown _numOvrKillTimeout;
    private readonly CheckBox _chkOvrCooldown;
    private readonly NumericUpDown _numOvrCooldown;
    private readonly CheckBox _chkOvrMaxRestarts;
    private readonly NumericUpDown _numOvrMaxRestarts;
    private readonly CheckBox _chkOvrWindowMin;
    private readonly NumericUpDown _numOvrWindowMin;
    private readonly CheckBox _chkOvrCircuitReset;
    private readonly NumericUpDown _numOvrCircuitReset;

    private readonly bool _isNew;
    private readonly TargetDefaults _globalDefaults;

    public TargetConfig? EditedTarget { get; private set; }

    public TargetEditForm(TargetConfig? existing, TargetDefaults globalDefaults)
    {
        _isNew = existing is null;
        _globalDefaults = globalDefaults;
        var model = existing is null
            ? new TargetConfig
            {
                Enabled = true,
                Type = TargetType.Process,
                Process = new ProcessTargetConfig(),
                ApiCheck = new ApiCheckConfig()
            }
            : ConfigStore.DeepCloneTarget(existing);

        model.Process ??= new ProcessTargetConfig();
        model.ApiCheck ??= new ApiCheckConfig();

        Text = _isNew ? "新增監控目標" : $"編輯監控目標 - {model.Name}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(650, 560);
        MaximizeBox = false;
        MinimizeBox = false;

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(10, 4) };

        // --- Tab 1: Basic ---
        var tabBasic = new TabPage("基本設定") { Padding = new Padding(14) };
        var basicGrid = CreateFormTable(4);
        _txtId = new TextBox { Dock = DockStyle.Fill, Text = model.Id };
        _txtName = new TextBox { Dock = DockStyle.Fill, Text = model.Name };
        _chkEnabled = new CheckBox { Text = "啟用此監控目標", Checked = model.Enabled, AutoSize = true };
        _cmbType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        _cmbType.Items.AddRange([
            nameof(TargetType.Process),
            nameof(TargetType.ProcessAndApi),
            nameof(TargetType.ApiOnly)
        ]);
        _cmbType.SelectedItem = model.Type.ToString();
        _cmbType.SelectedIndexChanged += (_, _) => UpdateTabAvailability();

        AddRow(basicGrid, 0, "目標 ID（唯一識別碼）：", _txtId);
        AddRow(basicGrid, 1, "顯示名稱：", _txtName);
        AddRow(basicGrid, 2, "監控類型：", _cmbType);
        AddRow(basicGrid, 3, "啟用狀態：", _chkEnabled);

        var basicHint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 76,
            ForeColor = Color.FromArgb(80, 90, 105),
            Text =
                "類型說明：\n" +
                "• Process：僅檢查本機程序存活與視窗無回應（適合桌面 GUI 程式）。\n" +
                "• ProcessAndApi：同時檢查程序與 API，任一異常皆會重啟本機程式（適合 Web API / Console）。\n" +
                "• ApiOnly：僅檢查遠端或外部 API 健康狀態並記錄日誌，不執行重啟。"
        };
        tabBasic.Controls.Add(basicHint);
        tabBasic.Controls.Add(basicGrid);
        tabs.TabPages.Add(tabBasic);

        // --- Tab 2: Process ---
        var tabProcess = new TabPage("程序設定") { Padding = new Padding(12), AutoScroll = true };
        _lblProcessNotice = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            ForeColor = Color.FromArgb(160, 80, 0),
            Text = "目前類型為 ApiOnly，此分頁設定不會生效。",
            Visible = false
        };
        _processFieldsPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var procGrid = CreateFormTable(10);

        _txtProcessName = new TextBox { Dock = DockStyle.Fill, Text = model.Process.ProcessName };
        _txtExePath = new TextBox { Dock = DockStyle.Fill, Text = model.Process.ExecutablePath ?? string.Empty };
        _txtStartExePath = new TextBox { Dock = DockStyle.Fill, Text = model.Process.StartExecutablePath ?? string.Empty };
        _txtWorkingDir = new TextBox { Dock = DockStyle.Fill, Text = model.Process.WorkingDirectory ?? string.Empty };
        _txtArguments = new TextBox { Dock = DockStyle.Fill, Text = model.Process.Arguments ?? string.Empty };
        _txtCmdContains = new TextBox { Dock = DockStyle.Fill, Text = model.Process.CommandLineContains ?? string.Empty };
        _cmbWindowStyle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        _cmbWindowStyle.Items.AddRange(["Normal", "Minimized", "Maximized", "Hidden"]);
        _cmbWindowStyle.SelectedItem = _cmbWindowStyle.Items.Contains(model.Process.WindowStyle)
            ? model.Process.WindowStyle
            : "Normal";
        _chkUseShellExecute = new CheckBox { Text = "使用 Shell 啟動 (UseShellExecute)", Checked = model.Process.UseShellExecute, AutoSize = true };
        _chkCheckResponding = new CheckBox { Text = "檢查視窗無回應 (GUI 適用，Web API 請取消)", Checked = model.Process.CheckResponding, AutoSize = true };
        _chkGracefulClose = new CheckBox { Text = "重啟前先嘗試溫和關閉", Checked = model.Process.TryGracefulCloseFirst, AutoSize = true };
        _numGracefulTimeout = new NumericUpDown { Minimum = 1, Maximum = 300, Value = Math.Clamp(model.Process.GracefulCloseTimeoutSeconds, 1, 300), Width = 80 };

        AddRow(procGrid, 0, "程序名稱（不含 .exe）：", _txtProcessName);
        AddRow(procGrid, 1, "執行檔路徑：", CreateBrowseRow(_txtExePath, isFolder: false));
        AddRow(procGrid, 2, "啟動執行檔（選填）：", CreateBrowseRow(_txtStartExePath, isFolder: false));
        AddRow(procGrid, 3, "工作目錄（選填）：", CreateBrowseRow(_txtWorkingDir, isFolder: true));
        AddRow(procGrid, 4, "啟動參數（Arguments）：", _txtArguments);
        AddRow(procGrid, 5, "命令列關鍵字比對：", _txtCmdContains);
        AddRow(procGrid, 6, "視窗樣式：", _cmbWindowStyle);
        AddRow(procGrid, 7, "啟動選項：", _chkUseShellExecute);
        AddRow(procGrid, 8, "回應檢查：", _chkCheckResponding);
        var closePanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        closePanel.Controls.Add(_chkGracefulClose);
        closePanel.Controls.Add(new Label { Text = "  逾時(秒)：", AutoSize = true, Margin = new Padding(4, 5, 0, 0) });
        closePanel.Controls.Add(_numGracefulTimeout);
        AddRow(procGrid, 9, "關閉方式：", closePanel);

        _processFieldsPanel.Controls.Add(procGrid);
        tabProcess.Controls.Add(_processFieldsPanel);
        tabProcess.Controls.Add(_lblProcessNotice);
        tabs.TabPages.Add(tabProcess);

        // --- Tab 3: API ---
        var tabApi = new TabPage("API 健康檢查") { Padding = new Padding(12), AutoScroll = true };
        _lblApiNotice = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            ForeColor = Color.FromArgb(160, 80, 0),
            Text = "目前類型為 Process，此分頁設定不會生效。",
            Visible = false
        };
        _apiFieldsPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var apiGrid = CreateFormTable(10);

        _txtApiUrl = new TextBox { Dock = DockStyle.Fill, Text = model.ApiCheck.Url };
        _cmbApiMethod = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
        _cmbApiMethod.Items.AddRange(["GET", "POST", "HEAD"]);
        var methodUpper = string.IsNullOrWhiteSpace(model.ApiCheck.Method) ? "GET" : model.ApiCheck.Method.ToUpperInvariant();
        _cmbApiMethod.SelectedItem = _cmbApiMethod.Items.Contains(methodUpper) ? methodUpper : "GET";
        _numApiTimeout = new NumericUpDown { Minimum = 1, Maximum = 300, Value = Math.Clamp(model.ApiCheck.TimeoutSeconds, 1, 300), Width = 80 };
        _txtStatusCodes = new TextBox
        {
            Dock = DockStyle.Fill,
            Text = string.Join(", ", model.ApiCheck.ExpectedStatusCodes?.Length > 0 ? model.ApiCheck.ExpectedStatusCodes : [200])
        };
        _txtExpectedContains = new TextBox { Dock = DockStyle.Fill, Text = model.ApiCheck.ExpectedResponseContains ?? string.Empty };
        _numLatencyWarn = new NumericUpDown { Minimum = 0, Maximum = 120000, Increment = 500, Value = Math.Clamp(model.ApiCheck.LatencyWarningMs, 0, 120000), Width = 100 };
        _chkIgnoreSsl = new CheckBox { Text = "忽略 SSL 憑證錯誤（內網自簽憑證用）", Checked = model.ApiCheck.IgnoreSslErrors, AutoSize = true };
        _txtContentType = new TextBox { Dock = DockStyle.Fill, Text = model.ApiCheck.ContentType };
        _txtRequestBody = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            Height = 54,
            ScrollBars = ScrollBars.Vertical,
            Text = model.ApiCheck.RequestBody ?? string.Empty
        };
        _txtHeaders = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            Height = 58,
            ScrollBars = ScrollBars.Vertical,
            Text = string.Join(Environment.NewLine, (model.ApiCheck.Headers ?? []).Select(kv => $"{kv.Key}: {kv.Value}"))
        };

        AddRow(apiGrid, 0, "API 網址 (URL)：", _txtApiUrl);
        var methodRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        methodRow.Controls.Add(_cmbApiMethod);
        methodRow.Controls.Add(new Label { Text = "   逾時(秒)：", AutoSize = true, Margin = new Padding(8, 5, 0, 0) });
        methodRow.Controls.Add(_numApiTimeout);
        AddRow(apiGrid, 1, "HTTP 方法：", methodRow);
        AddRow(apiGrid, 2, "預期狀態碼（逗號分隔）：", _txtStatusCodes);
        AddRow(apiGrid, 3, "回應須包含關鍵字：", _txtExpectedContains);
        AddRow(apiGrid, 4, "延遲警告閾值 (ms)：", _numLatencyWarn);
        AddRow(apiGrid, 5, "憑證設定：", _chkIgnoreSsl);
        AddRow(apiGrid, 6, "Content-Type：", _txtContentType);
        AddRow(apiGrid, 7, "POST Body（選填）：", _txtRequestBody, 60);
        AddRow(apiGrid, 8, "自訂 Headers（每行 Key: Value，支援 ${ENV}）：", _txtHeaders, 64);

        _apiFieldsPanel.Controls.Add(apiGrid);
        tabApi.Controls.Add(_apiFieldsPanel);
        tabApi.Controls.Add(_lblApiNotice);
        tabs.TabPages.Add(tabApi);

        // --- Tab 4: Advanced Overrides ---
        var tabAdv = new TabPage("進階防護覆寫") { Padding = new Padding(14), AutoScroll = true };
        var advHint = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            ForeColor = Color.FromArgb(80, 90, 105),
            Text = "未勾選「自訂」的欄位將自動繼承全域預設防護參數。"
        };
        var advGrid = CreateFormTable(8);

        (_chkOvrThreshold, _numOvrThreshold) = AddOverrideNumericRow(advGrid, 0, "連續失敗重啟閾值 (次)：", model.ConsecutiveFailureThreshold, _globalDefaults.ConsecutiveFailureThreshold, 1, 100);
        (_chkOvrImmediate, _valOvrImmediate) = AddOverrideBoolRow(advGrid, 1, "程式未執行時立即啟動：", model.RestartImmediatelyWhenNotRunning, _globalDefaults.RestartImmediatelyWhenNotRunning);
        (_chkOvrGrace, _numOvrGrace) = AddOverrideNumericRow(advGrid, 2, "啟動寬限期 (秒)：", model.StartupGracePeriodSeconds, _globalDefaults.StartupGracePeriodSeconds, 0, 3600);
        (_chkOvrKillTimeout, _numOvrKillTimeout) = AddOverrideNumericRow(advGrid, 3, "強制終止逾時 (秒)：", model.KillTimeoutSeconds, _globalDefaults.KillTimeoutSeconds, 1, 300);
        (_chkOvrCooldown, _numOvrCooldown) = AddOverrideNumericRow(advGrid, 4, "重啟最小冷卻時間 (秒)：", model.MinRestartCooldownSeconds, _globalDefaults.MinRestartCooldownSeconds, 0, 3600);
        (_chkOvrMaxRestarts, _numOvrMaxRestarts) = AddOverrideNumericRow(advGrid, 5, "時間窗最大重啟次數 (次)：", model.MaxRestartsInWindow, _globalDefaults.MaxRestartsInWindow, 1, 100);
        (_chkOvrWindowMin, _numOvrWindowMin) = AddOverrideNumericRow(advGrid, 6, "防風暴時間窗 (分鐘)：", model.RestartWindowMinutes, _globalDefaults.RestartWindowMinutes, 1, 1440);
        (_chkOvrCircuitReset, _numOvrCircuitReset) = AddOverrideNumericRow(advGrid, 7, "熔斷自動重置 (分鐘，0=手動)：", model.CircuitResetMinutes, _globalDefaults.CircuitResetMinutes, 0, 1440);

        tabAdv.Controls.Add(advGrid);
        tabAdv.Controls.Add(advHint);
        tabs.TabPages.Add(tabAdv);

        // Bottom buttons
        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(10, 8, 12, 8),
            BackColor = SystemColors.Control
        };

        var btnCancel = new Button { Text = "取消", Width = 88, Height = 28, DialogResult = DialogResult.Cancel };
        var btnOk = new Button { Text = "確定", Width = 88, Height = 28 };
        btnOk.Click += OnSaveClick;

        bottomPanel.Controls.Add(btnCancel);
        bottomPanel.Controls.Add(btnOk);

        Controls.Add(tabs);
        Controls.Add(bottomPanel);
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        UpdateTabAvailability();
    }

    private void UpdateTabAvailability()
    {
        var type = ParseSelectedType();
        var usesProcess = type is TargetType.Process or TargetType.ProcessAndApi;
        var usesApi = type is TargetType.ApiOnly or TargetType.ProcessAndApi;

        _processFieldsPanel.Enabled = usesProcess;
        _lblProcessNotice.Visible = !usesProcess;
        _apiFieldsPanel.Enabled = usesApi;
        _lblApiNotice.Visible = !usesApi;
    }

    private TargetType ParseSelectedType() =>
        Enum.TryParse<TargetType>(_cmbType.SelectedItem?.ToString(), out var t) ? t : TargetType.Process;

    private void OnSaveClick(object? sender, EventArgs e)
    {
        var type = ParseSelectedType();
        var usesProcess = type is TargetType.Process or TargetType.ProcessAndApi;
        var usesApi = type is TargetType.ApiOnly or TargetType.ProcessAndApi;

        var statusCodes = new List<int>();
        if (usesApi)
        {
            var rawCodes = _txtStatusCodes.Text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var part in rawCodes)
            {
                if (!int.TryParse(part, out var code) || code < 100 || code > 599)
                {
                    MessageBox.Show(this, $"無效的 HTTP 狀態碼：「{part}」，請輸入 100～599 之間的整數。", "驗證錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                statusCodes.Add(code);
            }
            if (statusCodes.Count == 0)
            {
                MessageBox.Show(this, "請至少輸入一個預期 HTTP 狀態碼（例如 200）。", "驗證錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (usesApi && !string.IsNullOrWhiteSpace(_txtHeaders.Text))
        {
            foreach (var rawLine in _txtHeaders.Text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                    continue;

                var idx = line.IndexOf(':');
                if (idx <= 0)
                {
                    MessageBox.Show(this, $"Header 格式錯誤：「{line}」，請使用 Key: Value 格式。", "驗證錯誤", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                var key = line[..idx].Trim();
                var value = line[(idx + 1)..].Trim();
                headers[key] = value;
            }
        }

        var candidate = new TargetConfig
        {
            Id = _txtId.Text.Trim(),
            Name = _txtName.Text.Trim(),
            Enabled = _chkEnabled.Checked,
            Type = type,
            ConsecutiveFailureThreshold = _chkOvrThreshold.Checked ? (int)_numOvrThreshold.Value : null,
            RestartImmediatelyWhenNotRunning = _chkOvrImmediate.Checked ? _valOvrImmediate.Checked : null,
            StartupGracePeriodSeconds = _chkOvrGrace.Checked ? (int)_numOvrGrace.Value : null,
            KillTimeoutSeconds = _chkOvrKillTimeout.Checked ? (int)_numOvrKillTimeout.Value : null,
            MinRestartCooldownSeconds = _chkOvrCooldown.Checked ? (int)_numOvrCooldown.Value : null,
            MaxRestartsInWindow = _chkOvrMaxRestarts.Checked ? (int)_numOvrMaxRestarts.Value : null,
            RestartWindowMinutes = _chkOvrWindowMin.Checked ? (int)_numOvrWindowMin.Value : null,
            CircuitResetMinutes = _chkOvrCircuitReset.Checked ? (int)_numOvrCircuitReset.Value : null,
            Process = usesProcess
                ? new ProcessTargetConfig
                {
                    ProcessName = _txtProcessName.Text.Trim(),
                    ExecutablePath = NullIfEmpty(_txtExePath.Text),
                    StartExecutablePath = NullIfEmpty(_txtStartExePath.Text),
                    WorkingDirectory = NullIfEmpty(_txtWorkingDir.Text),
                    Arguments = _txtArguments.Text.Trim(),
                    CommandLineContains = NullIfEmpty(_txtCmdContains.Text),
                    WindowStyle = _cmbWindowStyle.SelectedItem?.ToString() ?? "Normal",
                    UseShellExecute = _chkUseShellExecute.Checked,
                    CheckResponding = _chkCheckResponding.Checked,
                    TryGracefulCloseFirst = _chkGracefulClose.Checked,
                    GracefulCloseTimeoutSeconds = (int)_numGracefulTimeout.Value
                }
                : null,
            ApiCheck = usesApi
                ? new ApiCheckConfig
                {
                    Url = _txtApiUrl.Text.Trim(),
                    Method = _cmbApiMethod.SelectedItem?.ToString() ?? "GET",
                    TimeoutSeconds = (int)_numApiTimeout.Value,
                    ExpectedStatusCodes = [.. statusCodes],
                    ExpectedResponseContains = NullIfEmpty(_txtExpectedContains.Text),
                    LatencyWarningMs = (int)_numLatencyWarn.Value,
                    IgnoreSslErrors = _chkIgnoreSsl.Checked,
                    ContentType = string.IsNullOrWhiteSpace(_txtContentType.Text) ? "application/json" : _txtContentType.Text.Trim(),
                    RequestBody = NullIfEmpty(_txtRequestBody.Text),
                    Headers = headers
                }
                : null
        };

        var (isValid, _, errors) = ConfigValidator.PrepareAndValidate(new MonitorOptions
        {
            MonitorSettings = new MonitorSettings { Defaults = _globalDefaults },
            Targets = [candidate]
        });

        if (!isValid)
        {
            MessageBox.Show(
                this,
                "設定驗證失敗：\n• " + string.Join("\n• ", errors),
                "驗證錯誤",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        EditedTarget = candidate;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static TableLayoutPanel CreateFormTable(int rowCount)
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = rowCount,
            Padding = new Padding(4)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private static void AddRow(TableLayoutPanel table, int row, string labelText, Control control, int height = 32)
    {
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        var label = new Label
        {
            Text = labelText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        control.Margin = new Padding(4, 4, 4, 4);
        table.Controls.Add(label, 0, row);
        table.Controls.Add(control, 1, row);
    }

    private Control CreateBrowseRow(TextBox textBox, bool isFolder)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var btn = new Button { Text = "瀏覽...", Dock = DockStyle.Fill, Margin = new Padding(4, 2, 0, 2) };
        btn.Click += (_, _) =>
        {
            if (isFolder)
            {
                using var dlg = new FolderBrowserDialog();
                if (Directory.Exists(textBox.Text))
                    dlg.SelectedPath = textBox.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    textBox.Text = dlg.SelectedPath;
            }
            else
            {
                using var dlg = new OpenFileDialog
                {
                    Filter = "執行檔 (*.exe)|*.exe|所有檔案 (*.*)|*.*"
                };
                if (!string.IsNullOrWhiteSpace(textBox.Text))
                {
                    var dir = Path.GetDirectoryName(textBox.Text);
                    if (Directory.Exists(dir))
                        dlg.InitialDirectory = dir;
                }
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    textBox.Text = dlg.FileName;
            }
        };

        textBox.Margin = new Padding(0, 3, 0, 0);
        panel.Controls.Add(textBox, 0, 0);
        panel.Controls.Add(btn, 1, 0);
        return panel;
    }

    private static (CheckBox Toggle, NumericUpDown Input) AddOverrideNumericRow(
        TableLayoutPanel table,
        int row,
        string labelText,
        int? currentValue,
        int defaultValue,
        int min,
        int max)
    {
        var toggle = new CheckBox { Text = "自訂", Checked = currentValue.HasValue, AutoSize = true, Margin = new Padding(0, 5, 8, 0) };
        var num = new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(currentValue ?? defaultValue, min, max),
            Width = 100,
            Enabled = currentValue.HasValue
        };
        toggle.CheckedChanged += (_, _) => num.Enabled = toggle.Checked;

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        flow.Controls.Add(toggle);
        flow.Controls.Add(num);
        AddRow(table, row, labelText, flow);
        return (toggle, num);
    }

    private static (CheckBox Toggle, CheckBox ValueCheck) AddOverrideBoolRow(
        TableLayoutPanel table,
        int row,
        string labelText,
        bool? currentValue,
        bool defaultValue)
    {
        var toggle = new CheckBox { Text = "自訂", Checked = currentValue.HasValue, AutoSize = true, Margin = new Padding(0, 5, 8, 0) };
        var val = new CheckBox
        {
            Text = "立即啟動",
            Checked = currentValue ?? defaultValue,
            AutoSize = true,
            Enabled = currentValue.HasValue,
            Margin = new Padding(0, 5, 0, 0)
        };
        toggle.CheckedChanged += (_, _) => val.Enabled = toggle.Checked;

        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        flow.Controls.Add(toggle);
        flow.Controls.Add(val);
        AddRow(table, row, labelText, flow);
        return (toggle, val);
    }
}
