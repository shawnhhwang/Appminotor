using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using AppMonitor.Core.Models;

namespace AppMonitor.UI.Services;

public sealed class StatusIconFactory : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly Icon _healthy;
    private readonly Icon _degraded;
    private readonly Icon _problem;
    private readonly Icon _paused;
    private bool _disposed;

    public StatusIconFactory()
    {
        _healthy = CreateCircleIcon(Color.FromArgb(40, 167, 69));
        _degraded = CreateCircleIcon(Color.FromArgb(245, 176, 0));
        _problem = CreateCircleIcon(Color.FromArgb(220, 53, 69));
        _paused = CreateCircleIcon(Color.FromArgb(128, 128, 128));
    }

    public Icon GetIcon(TargetState state) => state switch
    {
        TargetState.Healthy => _healthy,
        TargetState.Degraded => _degraded,
        TargetState.Failing or TargetState.CircuitOpen => _problem,
        TargetState.Paused => _paused,
        _ => _healthy
    };

    private static Icon CreateCircleIcon(Color fill)
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(fill);
            using var border = new Pen(Color.FromArgb(60, 0, 0, 0), 1f);
            g.FillEllipse(brush, 1, 1, 13, 13);
            g.DrawEllipse(border, 1, 1, 13, 13);
            using var highlight = new SolidBrush(Color.FromArgb(90, 255, 255, 255));
            g.FillEllipse(highlight, 4, 3, 5, 4);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _healthy.Dispose();
        _degraded.Dispose();
        _problem.Dispose();
        _paused.Dispose();
    }
}
