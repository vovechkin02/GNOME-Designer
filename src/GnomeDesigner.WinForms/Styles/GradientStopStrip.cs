using System.Globalization;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Editable percentage stop ramp for literal gradients. The native preview remains authoritative.</summary>
internal sealed class GradientStopStrip : Control
{
    private string[][] rows = [];
    private (float Position, Color Color)[] stops = [];
    private int active = -1;
    public event Action<int, string>? PositionEdited;
    public event Action<int>? StopSelected;

    public GradientStopStrip()
    {
        DoubleBuffered = true; Height = 90; Dock = DockStyle.Top;
    }

    public void UpdateRows(IEnumerable<string[]> values)
    {
        rows = values.Select(r => r.ToArray()).ToArray();
        var parsed = new List<(float Position, Color Color)>();
        foreach (var row in rows)
        {
            if (row.Length != 2 || !row[1].EndsWith('%') || !float.TryParse(row[1][..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p) || !float.IsFinite(p) || p is < 0 or > 100 || !CssColorValueDialog.TryLiteral(row[0], out var color) || parsed.Count > 0 && parsed[^1].Position > p / 100f)
            { parsed.Clear(); break; }
            parsed.Add((p / 100f, color));
        }
        stops = parsed.Count >= 2 ? parsed.ToArray() : [];
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        TextRenderer.DrawText(e.Graphics, "Stop ramp · drag percentage stops (native preview shows geometry)", Font, new Rectangle(4, 1, Width - 8, 21), ForeColor, TextFormatFlags.EndEllipsis);
        var width = Math.Max(1, Width - 32);
        if (stops.Length < 2)
        {
            TextRenderer.DrawText(e.Graphics, "Ramp requires ordered literal colors and explicit percentage stops.", Font, new Rectangle(8, 25, Width - 16, 45), ForeColor, TextFormatFlags.WordBreak);
            return;
        }
        for (var x = 0; x < width; x++)
        {
            var position = x / (float)Math.Max(1, width - 1);
            var next = Array.FindIndex(stops, s => s.Position >= position);
            Color color;
            if (next <= 0) color = next == 0 ? stops[0].Color : stops[^1].Color;
            else
            {
                var left = stops[next - 1]; var right = stops[next];
                var t = right.Position == left.Position ? 1 : (position - left.Position) / (right.Position - left.Position);
                int Mix(int a, int b) => Math.Clamp((int)Math.Round(a + (b - a) * t), 0, 255);
                color = Color.FromArgb(Mix(left.Color.A, right.Color.A), Mix(left.Color.R, right.Color.R), Mix(left.Color.G, right.Color.G), Mix(left.Color.B, right.Color.B));
            }
            for (var y = 25; y < 51; y += 8) e.Graphics.FillRectangle(((x / 8 + y / 8) % 2 == 0) ? Brushes.White : Brushes.LightGray, x + 16, y, 1, Math.Min(8, 51 - y));
            using var pen = new Pen(color); e.Graphics.DrawLine(pen, x + 16, 25, x + 16, 50);
        }
        for (var i = 0; i < stops.Length; i++)
        {
            var x = 16 + stops[i].Position * width;
            var points = new PointF[] { new(x, 53), new(x - 6, 65), new(x + 6, 65) };
            using var brush = new SolidBrush(stops[i].Color);
            e.Graphics.FillPolygon(brush, points); e.Graphics.DrawPolygon(Pens.DimGray, points);
            if (i == active) e.Graphics.DrawEllipse(Pens.DodgerBlue, x - 8, 51, 16, 16);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || stops.Length < 2 || e.Y < 48) return;
        var width = Math.Max(1, Width - 32);
        active = Enumerable.Range(0, stops.Length).OrderBy(i => Math.Abs(16 + stops[i].Position * width - e.X)).First();
        if (Math.Abs(16 + stops[active].Position * width - e.X) > 12) { active = -1; return; }
        Capture = true; StopSelected?.Invoke(active); Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Capture || active < 0 || active >= stops.Length || stops.Length < 2) return;
        var position = Math.Clamp((e.X - 16f) / Math.Max(1, Width - 32), 0, 1);
        var low = active > 0 ? stops[active - 1].Position : 0; var high = active < stops.Length - 1 ? stops[active + 1].Position : 1;
        var value = Math.Clamp(position, low, high) * 100;
        PositionEdited?.Invoke(active, value.ToString("0.##", CultureInfo.InvariantCulture) + "%");
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e); Capture = false; active = -1; Invalidate();
    }
}
