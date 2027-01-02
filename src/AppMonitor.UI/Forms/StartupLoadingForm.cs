using System.Reflection;
using System.Runtime.InteropServices;

namespace AppMonitor.UI.Forms;

public sealed class StartupStepProgress
{
    public StartupStepProgress(int stepIndex, int percent, string statusText, bool isFailed = false)
    {
        StepIndex = stepIndex;
        Percent = percent;
        StatusText = statusText;
        IsFailed = isFailed;
    }

    public int StepIndex { get; }
    public int Percent { get; }
    public string StatusText { get; }
    public bool IsFailed { get; }
}

public sealed class StartupLoadingForm : Form
{
    private static readonly string[] StepTitles =
    [
        "初始化執行環境與日誌系統",
        "載入並驗證設定檔 appsettings.json",
        "建立核心服務與監控排程器",
        "套用登入啟動設定並啟動背景引擎",
        "準備主視窗與系統匣介面"
    ];

    private readonly Func<IProgress<StartupStepProgress>, Task> _initializer;
    private readonly Label _statusLabel;
    private readonly ProgressBar _progressBar;
    private readonly Label[] _stepLabels;
    private readonly Color _accentColor = Color.FromArgb(30, 108, 180);
    private readonly Color _pendingColor = Color.FromArgb(130, 136, 146);
    private readonly Color _doneColor = Color.FromArgb(26, 132, 62);
    private readonly Color _failColor = Color.FromArgb(200, 40, 50);
    private readonly Font _stepRegularFont = new("Segoe UI", 9f, FontStyle.Regular);
    private readonly Font _stepBoldFont = new("Segoe UI", 9f, FontStyle.Bold);

    public Exception? StartupError { get; private set; }

    public StartupLoadingForm(Func<IProgress<StartupStepProgress>, Task> initializer)
    {
        _initializer = initializer;

        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(460, 275);
        BackColor = Color.White;
        ShowInTaskbar = true;
        TopMost = true;
        Text = "AppMonitor 啟動中...";

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.1.0";
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant();

        var headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 74,
            BackColor = Color.FromArgb(24, 34, 48),
            Padding = new Padding(20, 14, 20, 10)
        };

        var titleLabel = new Label
        {
            Text = "AppMonitor",
            Font = new Font("Segoe UI", 18f, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(18, 10)
        };

        var badgeLabel = new Label
        {
            Text = $"v{version} · {arch}",
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(180, 205, 232),
            AutoSize = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(350, 18)
        };

        var subtitleLabel = new Label
        {
            Text = "系統駐列與 API 常駐監控工具",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(196, 210, 224),
            AutoSize = true,
            Location = new Point(20, 44)
        };

        headerPanel.Controls.Add(titleLabel);
        headerPanel.Controls.Add(badgeLabel);
        headerPanel.Controls.Add(subtitleLabel);

        var bodyPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(22, 14, 22, 14)
        };

        _statusLabel = new Label
        {
            Text = "正在準備啟動...",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            ForeColor = _accentColor,
            Location = new Point(22, 14),
            Size = new Size(416, 22)
        };

        _progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Continuous,
            Location = new Point(22, 40),
            Size = new Size(416, 16)
        };

        _stepLabels = new Label[StepTitles.Length];
        for (var i = 0; i < StepTitles.Length; i++)
        {
            var lbl = new Label
            {
                Text = $"○  {i + 1}. {StepTitles[i]}",
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = _pendingColor,
                Location = new Point(24, 68 + (i * 23)),
                Size = new Size(412, 21)
            };
            _stepLabels[i] = lbl;
            bodyPanel.Controls.Add(lbl);
        }

        bodyPanel.Controls.Add(_statusLabel);
        bodyPanel.Controls.Add(_progressBar);

        Controls.Add(bodyPanel);
        Controls.Add(headerPanel);

        Shown += OnShownAsync;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(180, 190, 204), 1);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    private async void OnShownAsync(object? sender, EventArgs e)
    {
        var progress = new Progress<StartupStepProgress>(ApplyProgress);
        try
        {
            await _initializer(progress);
            ApplyProgress(new StartupStepProgress(StepTitles.Length, 100, "啟動完成，正在進入系統..."));
            await Task.Delay(120);
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            StartupError = ex;
            _statusLabel.ForeColor = _failColor;
            _statusLabel.Text = $"啟動失敗：{ex.Message}";
            await Task.Delay(200);
            DialogResult = DialogResult.Abort;
        }
        finally
        {
            Close();
        }
    }

    private void ApplyProgress(StartupStepProgress update)
    {
        if (IsDisposed)
            return;

        _progressBar.Value = Math.Clamp(update.Percent, 0, 100);
        _statusLabel.ForeColor = update.IsFailed ? _failColor : _accentColor;
        _statusLabel.Text = update.StatusText;

        for (var i = 0; i < _stepLabels.Length; i++)
        {
            if (i < update.StepIndex)
            {
                _stepLabels[i].Text = $"✓  {i + 1}. {StepTitles[i]}";
                _stepLabels[i].ForeColor = _doneColor;
                _stepLabels[i].Font = _stepRegularFont;
            }
            else if (i == update.StepIndex)
            {
                var symbol = update.IsFailed ? "✕" : "▶";
                _stepLabels[i].Text = $"{symbol}  {i + 1}. {StepTitles[i]}";
                _stepLabels[i].ForeColor = update.IsFailed ? _failColor : _accentColor;
                _stepLabels[i].Font = _stepBoldFont;
            }
            else
            {
                _stepLabels[i].Text = $"○  {i + 1}. {StepTitles[i]}";
                _stepLabels[i].ForeColor = _pendingColor;
                _stepLabels[i].Font = _stepRegularFont;
            }
        }

        Refresh();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stepRegularFont.Dispose();
            _stepBoldFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
