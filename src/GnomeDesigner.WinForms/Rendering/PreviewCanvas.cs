using System.ComponentModel;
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
    private bool movingLayout;
    private Point? movePoint;
    private long lastMove;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? SelectedKey { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string[] SelectedKeys { get; set; } = [];
    private Point? dragPoint;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Interactive { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowFocusOverlay { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ReadOnlySelection { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool LayoutEditingEnabled { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<string, bool>? CanMoveLayout { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string EmptyMessage { get; set; } = "Native GTK preview\nOpen a UI document and connect the WSL renderer.";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Zoom { get; set; } = 1;
    public event Action<string?>? WidgetSelected;
    public event Action<string, string?, int?, Point>? WidgetDropped;
    public event Action<string, int, int>? ResizeRequested;
    public event Action<string, int, int, Point>? LayoutMoveRequested;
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
        CancelGesture();
        if (value == null || image == null || frame?.Png != value.Png)
        {
            Bitmap? next = null;
            if (value != null)
            {
                using var stream = new MemoryStream(Convert.FromBase64String(value.Png));
                using var decoded = Image.FromStream(stream);
                next = new Bitmap(decoded);
            }
            image?.Dispose();
            image = next;
        }
        frame = value;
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
        var fit = Math.Min((Width - 32f) / frame.Width, (Height - 32f) / frame.Height);
        var scale = Math.Max(.05f, Math.Min(fit, 1f) * Zoom);
        destination = new RectangleF((Width - frame.Width * scale) / 2, (Height - frame.Height * scale) / 2, frame.Width * scale, frame.Height * scale);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(image, destination);
        foreach (var selected in frame.Widgets.Where(w => !Interactive && (w.Key == SelectedKey || SelectedKeys.Contains(w.Key))))
        {
            var bounds = ToCanvas(selected);
            using var pen = new Pen(Color.FromArgb(99, 102, 241), 2);
            e.Graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            if (ReadOnlySelection || !LayoutEditingEnabled) continue;
            using var fill = new SolidBrush(Color.White);
            foreach (var corner in new[] { new PointF(bounds.Right, bounds.Bottom) })
            {
                var handle = new RectangleF(corner.X - 3, corner.Y - 3, 6, 6);
                e.Graphics.FillRectangle(fill, handle);
                e.Graphics.DrawRectangle(pen, handle.X, handle.Y, handle.Width, handle.Height);
            }
        }
        if (ShowFocusOverlay && frame.Quality?.FocusKey is { } focusedKey && frame.Widgets.FirstOrDefault(w => w.Key == focusedKey) is { } focused)
        {
            var bounds = ToCanvas(focused);
            using var outer = new Pen(Color.Black, 4);
            using var inner = new Pen(Color.Gold, 2) { DashStyle = DashStyle.Dash };
            e.Graphics.DrawRectangle(outer, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            e.Graphics.DrawRectangle(inner, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        if (movingLayout && down is { } origin && movePoint is { } cursor && frame.Widgets.FirstOrDefault(w => w.Key == downKey) is { } moving)
        {
            var bounds = ToCanvas(moving);
            bounds.Offset((cursor.X - origin.X) * destination.Width / frame.Width, (cursor.Y - origin.Y) * destination.Height / frame.Height);
            using var ghost = new Pen(Color.MediumSlateBlue, 2) { DashStyle = DashStyle.Dash };
            e.Graphics.DrawRectangle(ghost, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        if (!Interactive && LayoutEditingEnabled && dragPoint is { } point && frame.Widgets.FirstOrDefault(w => w.Key == Hit(point)) is { } target)
        {
            var bounds = ToCanvas(target);
            using var guide = new Pen(Color.FromArgb(99, 102, 241), 2) { DashStyle = DashStyle.Dash };
            var parent = frame.Widgets.FirstOrDefault(w => w.Key == target.ParentKey);
            if ((parent?.Type is "GtkBox" or "GtkButtonBox") && parent.Orientation == "horizontal")
            {
                var x = point.X < bounds.Left + bounds.Width / 2 ? bounds.Left : bounds.Right;
                e.Graphics.DrawLine(guide, x, bounds.Top, x, bounds.Bottom);
            }
            else if (parent?.Type is "GtkBox" or "GtkButtonBox" or "GtkListBox")
            {
                var y = point.Y < bounds.Top + bounds.Height / 2 ? bounds.Top : bounds.Bottom;
                e.Graphics.DrawLine(guide, bounds.Left, y, bounds.Right, y);
            }
            else e.Graphics.DrawRectangle(guide, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
    }

    private RectangleF ToCanvas(WidgetBounds w) => new(destination.X + (float)w.X * destination.Width / frame!.Width, destination.Y + (float)w.Y * destination.Height / frame.Height, (float)w.Width * destination.Width / frame.Width, (float)w.Height * destination.Height / frame.Height);
    private Point Native(Point p) => frame == null || destination.Width <= 0 ? Point.Empty : new((int)((p.X - destination.X) * frame.Width / destination.Width), (int)((p.Y - destination.Y) * frame.Height / destination.Height));
    private string? Hit(Point p)
    {
        if (frame == null || !destination.Contains(p)) return null;
        WidgetBounds? best = null;
        var area = double.PositiveInfinity;
        foreach (var widget in frame.Widgets)
        {
            var candidate = widget.Width * widget.Height;
            if (candidate > area || !ToCanvas(widget).Contains(p)) continue;
            // Later widgets win equal-area ties, exactly as the previous sorted hit test.
            best = widget;
            area = candidate;
        }
        return best?.Key;
    }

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
        if (LayoutEditingEnabled && !ReadOnlySelection && e.Button == MouseButtons.Left && (ModifierKeys & Keys.Alt) != 0 && Hit(e.Location) is { } fixedKey && CanMoveLayout?.Invoke(fixedKey) == true)
        {
            WidgetSelected?.Invoke(fixedKey);
            movingLayout = true;
            down = movePoint = p;
            downKey = fixedKey;
            Capture = true;
            return;
        }
        var selected = frame.Widgets.FirstOrDefault(w => w.Key == SelectedKey);
        if (selected != null && !ReadOnlySelection && LayoutEditingEnabled && e.Button == MouseButtons.Left)
        {
            var bounds = ToCanvas(selected);
            if (Math.Abs(e.X - bounds.Right) <= 7 && Math.Abs(e.Y - bounds.Bottom) <= 7)
            {
                down = p;
                downKey = selected.Key;
                Capture = true;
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
        var origin = down;
        var key = downKey;
        var wasMoving = movingLayout;
        CancelGesture();
        if (!Interactive && LayoutEditingEnabled && origin is { } start && frame?.Widgets.FirstOrDefault(w => w.Key == key) is { } widget && p != start)
        {
            if (wasMoving) LayoutMoveRequested?.Invoke(widget.Key, p.X - start.X, p.Y - start.Y, p);
            else ResizeRequested?.Invoke(widget.Key, Math.Max(1, (int)widget.Width + p.X - start.X), Math.Max(1, (int)widget.Height + p.Y - start.Y));
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (movingLayout) { movePoint = Native(e.Location); Invalidate(); return; }
        if (!Interactive || frame == null || !destination.Contains(e.Location) || Environment.TickCount64 - lastMove < 250) return;
        lastMove = Environment.TickCount64;
        var p = Native(e.Location);
        InputRequested?.Invoke(new { method = "input", kind = "move", x = p.X, y = p.Y });
    }
    private void CancelGesture()
    {
        down = null;
        downKey = null;
        movingLayout = false;
        movePoint = null;
        if (Capture) Capture = false;
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && down != null) CancelGesture();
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
            var key = e.KeyCode switch { Keys.Enter => "Return", Keys.Back => "BackSpace", Keys.Escape => "Escape", Keys.Tab => e.Shift ? "shift+Tab" : "Tab", Keys.Left => "Left", Keys.Right => "Right", Keys.Up => "Up", Keys.Down => "Down", Keys.Delete => "Delete", Keys.Home => "Home", Keys.End => "End", Keys.PageUp => "Page_Up", Keys.PageDown => "Page_Down", _ => null };
            if (key != null) { InputRequested?.Invoke(new { method = "input", kind = "key", key }); e.SuppressKeyPress = true; }
        }
        base.OnKeyDown(e);
    }
    protected override void OnDragOver(DragEventArgs drgevent)
    {
        drgevent.Effect = LayoutEditingEnabled && !Interactive && !ReadOnlySelection && drgevent.Data?.GetDataPresent(DataFormats.Text) == true ? DragDropEffects.Copy : DragDropEffects.None;
        dragPoint = PointToClient(new Point(drgevent.X, drgevent.Y)); Invalidate();
    }
    protected override void OnDragLeave(EventArgs e) { dragPoint = null; Invalidate(); base.OnDragLeave(e); }
    protected override void OnDragEnter(DragEventArgs drgevent) => OnDragOver(drgevent);
    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        var point = PointToClient(new Point(drgevent.X, drgevent.Y));
        var key = Hit(point);
        dragPoint = null; Invalidate();
        if (LayoutEditingEnabled && !Interactive && !ReadOnlySelection && key != null && drgevent.Data?.GetData(DataFormats.Text) is string type)
            WidgetDropped?.Invoke(type, key, null, Native(point));
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) image?.Dispose();
        base.Dispose(disposing);
    }
}
