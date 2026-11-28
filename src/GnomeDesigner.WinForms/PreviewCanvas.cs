using System.Drawing.Drawing2D;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Displays native preview frames with independent selection overlays.</summary>
internal sealed class PreviewCanvas : Control
{
    private Bitmap? image;
    private RenderFrame? frame;
    private RectangleF destination;
    private Point? down;
    private string? downKey;
    private long lastMove;
    public string? SelectedKey { get; set; }
    public string[] SelectedKeys { get; set; } = [];
    private Point? dragPoint;
    public bool Interactive { get; set; }
    public bool ReadOnlySelection { get; set; }
    public string EmptyMessage { get; set; } = "Native GTK preview\nOpen a UI document and connect the WSL renderer.";
    public float Zoom { get; set; } = 1;
    public event Action<string?>? WidgetSelected;
    public event Action<string, string?, int?>? WidgetDropped;
    public event Action<string, int, int>? ResizeRequested;
    public event Action<object>? InputRequested;

    public PreviewCanvas()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(224, 226, 230);
        AllowDrop = true;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
    }

    public void SetFrame(RenderFrame? value)
    {
        image?.Dispose();
        image = null;
        frame = value;
        if (value != null)
        {
            using var stream = new MemoryStream(Convert.FromBase64String(value.Png));
            using var decoded = Image.FromStream(stream);
            image = new Bitmap(decoded);
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (image == null || frame == null)
        {
            TextRenderer.DrawText(e.Graphics, EmptyMessage, Font, ClientRectangle, Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        var fit = Math.Min((Width - 32f) / image.Width, (Height - 32f) / image.Height);
        var scale = Math.Max(.05f, Math.Min(fit, 1f) * Zoom);
        destination = new RectangleF((Width - image.Width * scale) / 2, (Height - image.Height * scale) / 2, image.Width * scale, image.Height * scale);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(image, destination);
        foreach (var selected in frame.Widgets.Where(w => !Interactive && (w.Key == SelectedKey || SelectedKeys.Contains(w.Key))))
        {
            var bounds = ToCanvas(selected);
            using var pen = new Pen(Color.FromArgb(99, 102, 241), 2);
            e.Graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            if (ReadOnlySelection) continue;
            using var fill = new SolidBrush(Color.White);
            foreach (var corner in new[] { new PointF(bounds.Left, bounds.Top), new PointF(bounds.Right, bounds.Top), new PointF(bounds.Left, bounds.Bottom), new PointF(bounds.Right, bounds.Bottom) })
            {
                var handle = new RectangleF(corner.X - 3, corner.Y - 3, 6, 6);
                e.Graphics.FillRectangle(fill, handle);
                e.Graphics.DrawRectangle(pen, handle.X, handle.Y, handle.Width, handle.Height);
            }
        }
        if (!Interactive && dragPoint is { } point && frame.Widgets.FirstOrDefault(w => w.Key == Hit(point)) is { } target)
        {
            var bounds = ToCanvas(target);
            using var guide = new Pen(Color.FromArgb(99, 102, 241), 2) { DashStyle = DashStyle.Dash };
            var y = point.Y < bounds.Top + bounds.Height / 2 ? bounds.Top : bounds.Bottom;
            e.Graphics.DrawLine(guide, bounds.Left, y, bounds.Right, y);
        }
    }

    private RectangleF ToCanvas(WidgetBounds w) => new(destination.X + (float)w.X * destination.Width / frame!.Width, destination.Y + (float)w.Y * destination.Height / frame.Height, (float)w.Width * destination.Width / frame.Width, (float)w.Height * destination.Height / frame.Height);
    private Point Native(Point p) => frame == null || destination.Width <= 0 ? Point.Empty : new((int)((p.X - destination.X) * frame.Width / destination.Width), (int)((p.Y - destination.Y) * frame.Height / destination.Height));
    private string? Hit(Point p) => !destination.Contains(p) ? null : frame?.Widgets.Where(w => ToCanvas(w).Contains(p)).OrderBy(w => w.Width * w.Height).ThenByDescending(w => Array.IndexOf(frame.Widgets, w)).FirstOrDefault()?.Key;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (frame == null) return;
        var p = Native(e.Location);
        if (Interactive)
        {
            if (!destination.Contains(e.Location)) return;
            InputRequested?.Invoke(new { method = "input", kind = "down", x = p.X, y = p.Y, button = e.Button == MouseButtons.Right ? 3 : 1 });
            return;
        }
        var selected = frame.Widgets.FirstOrDefault(w => w.Key == SelectedKey);
        if (selected != null && !ReadOnlySelection)
        {
            var bounds = ToCanvas(selected);
            if (Math.Abs(e.X - bounds.Right) <= 7 && Math.Abs(e.Y - bounds.Bottom) <= 7)
            {
                down = p;
                downKey = selected.Key;
                return;
            }
        }
        WidgetSelected?.Invoke(Hit(e.Location));
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var p = Native(e.Location);
        if (Interactive) InputRequested?.Invoke(new { method = "input", kind = "up", x = p.X, y = p.Y, button = e.Button == MouseButtons.Right ? 3 : 1 });
        if (down != null && frame?.Widgets.FirstOrDefault(w => w.Key == downKey) is { } widget)
            ResizeRequested?.Invoke(widget.Key, Math.Max(1, (int)widget.Width + p.X - down.Value.X), Math.Max(1, (int)widget.Height + p.Y - down.Value.Y));
        down = null;
        downKey = null;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Interactive || frame == null || !destination.Contains(e.Location) || Environment.TickCount64 - lastMove < 250) return;
        lastMove = Environment.TickCount64;
        var p = Native(e.Location);
        InputRequested?.Invoke(new { method = "input", kind = "move", x = p.X, y = p.Y });
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Interactive || frame == null || !destination.Contains(e.Location)) return;
        var p = Native(e.Location);
        InputRequested?.Invoke(new { method = "input", kind = "scroll", x = p.X, y = p.Y, button = e.Delta > 0 ? 4 : 5 });
    }
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (Interactive && !char.IsControl(e.KeyChar)) InputRequested?.Invoke(new { method = "input", kind = "text", text = e.KeyChar.ToString() });
        base.OnKeyPress(e);
    }
    protected override bool IsInputKey(Keys keyData) => Interactive || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Interactive)
        {
            var key = e.KeyCode switch { Keys.Enter => "Return", Keys.Back => "BackSpace", Keys.Escape => "Escape", Keys.Tab => "Tab", Keys.Left => "Left", Keys.Right => "Right", Keys.Up => "Up", Keys.Down => "Down", Keys.Delete => "Delete", _ => null };
            if (key != null) InputRequested?.Invoke(new { method = "input", kind = "key", key });
        }
        base.OnKeyDown(e);
    }
    protected override void OnDragOver(DragEventArgs drgevent)
    {
        drgevent.Effect = drgevent.Data?.GetDataPresent(DataFormats.Text) == true ? DragDropEffects.Copy : DragDropEffects.None;
        dragPoint = PointToClient(new Point(drgevent.X, drgevent.Y)); Invalidate();
    }
    protected override void OnDragLeave(EventArgs e) { dragPoint = null; Invalidate(); base.OnDragLeave(e); }
    protected override void OnDragEnter(DragEventArgs drgevent) => OnDragOver(drgevent);
    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        var point = PointToClient(new Point(drgevent.X, drgevent.Y));
        var key = Hit(point); int? position = null;
        if (frame?.Widgets.FirstOrDefault(w => w.Key == key) is { } target && target.ParentKey != null && frame.Widgets.FirstOrDefault(w => w.Key == target.ParentKey) is { Type: "GtkBox" } parent)
        {
            var siblings = frame.Widgets.Where(w => w.ParentKey == parent.Key).ToArray();
            var bounds = ToCanvas(target);
            var horizontal = parent.Orientation == "horizontal";
            position = Array.IndexOf(siblings, target) + ((horizontal ? point.X >= bounds.Left + bounds.Width / 2 : point.Y >= bounds.Top + bounds.Height / 2) ? 1 : 0);
            key = parent.Key;
        }
        dragPoint = null; Invalidate();
        if (drgevent.Data?.GetData(DataFormats.Text) is string type) WidgetDropped?.Invoke(type, key, position);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) image?.Dispose();
        base.Dispose(disposing);
    }
}
