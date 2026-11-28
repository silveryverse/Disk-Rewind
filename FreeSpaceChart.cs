using System.Drawing.Drawing2D;

namespace DiskRewind;

internal sealed class FreeSpaceChart : Control
{
    private ScanPoint[] _scans = [];
    private int _selected = -1;
    public event Action<ScanPoint>? ScanSelected;
    public bool IsLatestSelected => _selected >= 0 && _selected == _scans.Length - 1;

    public FreeSpaceChart()
    {
        DoubleBuffered = true;
        BackColor = SystemColors.Window;
        TabStop = true;
        AccessibleName = "Free space by scan";
        AccessibleDescription = "Use the left and right arrow keys to select a scan.";
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
    }

    public void ShowScans(ScanPoint[] scans)
    {
        DateTimeOffset? previousSelection = _selected >= 0 && _selected < _scans.Length - 1
            ? _scans[_selected].Time : null;
        _scans = scans;
        _selected = previousSelection is null ? -1 : Array.FindIndex(scans, scan => scan.Time == previousSelection);
        if (_selected < 0) _selected = scans.Length - 1;
        Invalidate();
        if (_selected >= 0) ScanSelected?.Invoke(_scans[_selected]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var bounds = ClientRectangle;
        ControlPaint.DrawBorder(e.Graphics, bounds, SystemColors.ControlLight, ButtonBorderStyle.Solid);
        TextRenderer.DrawText(e.Graphics, "Free space by scan", Font, new Point(10, 6), SystemColors.WindowText);
        var plot = PlotBounds();
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -2, -2));
        if (_scans.Length == 0)
        {
            TextRenderer.DrawText(e.Graphics, "Run a scan to start the chart.", Font,
                new Point(10, 34), SystemColors.WindowText);
            return;
        }
        if (plot.Width <= 0 || plot.Height <= 0) return;

        long low = _scans.Min(scan => scan.FreeBytes);
        long high = _scans.Max(scan => scan.FreeBytes);
        using var grid = new Pen(SystemColors.ControlLight);
        e.Graphics.DrawLine(grid, plot.Left, plot.Top, plot.Right, plot.Top);
        e.Graphics.DrawLine(grid, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
        TextRenderer.DrawText(e.Graphics, RewindWindow.SizeText(high), Font,
            new Point(10, plot.Top - Font.Height / 2), SystemColors.WindowText);
        if (low != high)
            TextRenderer.DrawText(e.Graphics, RewindWindow.SizeText(low), Font,
                new Point(10, plot.Bottom - Font.Height / 2), SystemColors.WindowText);

        var dots = new PointF[_scans.Length];
        for (int i = 0; i < dots.Length; i++)
        {
            float fraction = low == high ? 0.5f : (float)((double)(_scans[i].FreeBytes - low) / (high - low));
            dots[i] = new PointF(XAt(i, plot), plot.Bottom - fraction * plot.Height);
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(SystemColors.Highlight, 2);
        using var brush = new SolidBrush(SystemColors.Highlight);
        if (dots.Length > 1) e.Graphics.DrawLines(line, dots);
        for (int i = 0; i < dots.Length; i++)
        {
            int radius = i == _selected ? 5 : 2;
            e.Graphics.FillEllipse(brush, dots[i].X - radius, dots[i].Y - radius, radius * 2, radius * 2);
        }
        var selected = _scans[_selected];
        string caption = $"{selected.Time.ToLocalTime():MMM d, h:mm tt}  ·  {RewindWindow.SizeText(selected.FreeBytes)} free";
        TextRenderer.DrawText(e.Graphics, caption, Font, new Point(plot.Left, plot.Bottom + 7), SystemColors.WindowText);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var plot = PlotBounds();
        if (e.Button != MouseButtons.Left || _scans.Length == 0 || plot.Width <= 0 ||
            !Rectangle.Inflate(plot, 6, 6).Contains(e.Location)) return;
        Focus();
        int index = (int)Math.Round((double)(e.X - plot.Left) / plot.Width * (_scans.Length - 1));
        SelectScan(Math.Clamp(index, 0, _scans.Length - 1));
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_scans.Length == 0 || e.KeyCode is not (Keys.Left or Keys.Right)) return;
        SelectScan(Math.Clamp(_selected + (e.KeyCode == Keys.Left ? -1 : 1), 0, _scans.Length - 1));
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private Rectangle PlotBounds() => Rectangle.FromLTRB(100, Font.Height + 18, Width - 15, Height - Font.Height - 13);

    private float XAt(int index, Rectangle plot) =>
        _scans.Length == 1 ? plot.Left : plot.Left + (float)index / (_scans.Length - 1) * plot.Width;

    private void SelectScan(int index)
    {
        _selected = index;
        Invalidate();
        ScanSelected?.Invoke(_scans[index]);
    }
}
