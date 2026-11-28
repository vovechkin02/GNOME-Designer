using System.Drawing.Drawing2D;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Native-raster-backed SVG canvas with editable vector overlays in SVG coordinates.</summary>
internal sealed class SvgCanvas : Control
{
    private Bitmap? image;
    private SvgViewport viewport;
    private bool valid;
    private Point mouseDown;
    private Point mouseNow;
    private bool dragging;
    private bool resizing;
    private bool panning;
    private Point panOrigin;
    private PointF panStart;
    public PointF Pan { get; set; }
    private (int Index, int Handle)? activeHandle;
    private SvgPath? dragPath;
    private SvgPoint[] pending = [];
    public XDocument? Document { get; private set; }
    public XElement? Selection { get; set; }
    public string Tool { get; set; } = "Select";
    public double Zoom { get; set; } = 1;
    public bool Snap { get; set; }
    public double GridStep { get; set; } = 1;
    public int SelectedSegment { get; set; } = -1;
    public event Action<XElement?>? SelectionChanged;
    public event Action<XElement>? Edited;
    public event Action<int>? SegmentChanged;
    public event Action<string>? Error;

    public SvgCanvas()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(218, 219, 224);
        TabStop = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }
    public void SetDocument(XDocument? document)
    {
        Document = document;
        valid = false;
        pending = [];
        dragging = false; resizing = false; activeHandle = null; dragPath = null;
        if (document?.Root != null)
        {
            try { viewport = SvgViewport.FromRoot(document.Root); valid = true; }
            catch (Exception e) { Error?.Invoke(e.Message); }
        }
        Invalidate();
    }
    public void SetImage(Bitmap? value)
    {
        image?.Dispose(); image = value; Invalidate();
    }
    private RectangleF Frame
    {
        get
        {
            if (!valid) return RectangleF.Empty;
            var scale = Math.Min(Math.Max(1, Width - 32) / viewport.PixelWidth, Math.Max(1, Height - 32) / viewport.PixelHeight) * Zoom;
            var w = (float)(viewport.PixelWidth * scale); var h = (float)(viewport.PixelHeight * scale);
            return new((Width - w) / 2 + Pan.X, (Height - h) / 2 + Pan.Y, w, h);
        }
    }
    private SvgMatrix Mapping => SvgMatrix.Translate(Frame.X, Frame.Y).Multiply(viewport.Map(Frame.Width, Frame.Height));
    private static PointF P(SvgPoint p) => new((float)p.X, (float)p.Y);
    private SvgPoint RootPoint(Point p)
    {
        var value = Mapping.Inverse().Apply(new(p.X, p.Y));
        return Snap ? new(Math.Round(value.X / GridStep) * GridStep, Math.Round(value.Y / GridStep) * GridStep) : value;
    }
    private SvgPoint LocalPoint(Point p, XElement node) => SvgEditing.Matrix(node).Inverse().Apply(RootPoint(p));
    private SvgPoint ParentPoint(Point p) => LocalPoint(p, DrawingParent);
    private XElement DrawingParent => Selection?.Name.LocalName == "g" ? Selection : Document!.Root!;

    private GraphicsPath Outline(XElement node, SvgPath? path = null)
    {
        var data = path ?? SvgEditing.Geometry(node);
        var map = Mapping.Multiply(SvgEditing.Matrix(node));
        PointF Map(SvgPoint p) => P(map.Apply(p));
        var result = new GraphicsPath(FillMode.Winding);
        try
        {
            if ((string?)node.Attribute("fill-rule") == "evenodd") result.FillMode = FillMode.Alternate;
            for (var i = 0; i < data.Segments.Count; i++)
            {
                var segment = data.Segments[i]; var start = data.StartOf(i);
                switch (segment.Kind)
                {
                    case 'M': result.StartFigure(); break;
                    case 'L': result.AddLine(Map(start), Map(segment.End)); break;
                    case 'C': result.AddBezier(Map(start), Map(segment.Control1), Map(segment.Control2), Map(segment.End)); break;
                    case 'Q': result.AddBezier(Map(start), Map(SvgPoint.Lerp(start, segment.Control1, 2.0 / 3)), Map(SvgPoint.Lerp(segment.End, segment.Control1, 2.0 / 3)), Map(segment.End)); break;
                    case 'A':
                        if (SvgArc.TryCreate(start, segment) is { } arc)
                        {
                            var previous = start;
                            var count = Math.Max(8, (int)Math.Ceiling(Math.Abs(arc.Delta) * 32));
                            for (var j = 1; j <= count; j++) { var next = j == count ? segment.End : arc.At((double)j / count); result.AddLine(Map(previous), Map(next)); previous = next; }
                        }
                        else if (start != segment.End) result.AddLine(Map(start), Map(segment.End));
                        break;
                    case 'Z': result.CloseFigure(); break;
                }
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }
    private GraphicsPath? TryOutline(XElement node, SvgPath? path = null)
    {
        try { return Outline(node, path); }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) { return null; }
    }
    private bool Visible(XElement node) => !node.AncestorsAndSelf().Any(n => (string?)n.Attribute("display") == "none" || (string?)n.Attribute("visibility") == "hidden");
    private XElement? Hit(Point p)
    {
        if (Document?.Root == null) return null;
        using var pen = new Pen(Color.Black, 8);
        foreach (var node in SvgEditing.Shapes(Document.Root).Reverse().Where(Visible))
        {
            using var outline = TryOutline(node);
            if (outline == null || outline.PointCount == 0) continue;
            var fill = node.AncestorsAndSelf().Select(n => (string?)n.Attribute("fill")).FirstOrDefault(v => v != null);
            if (outline.IsOutlineVisible(p, pen) || (node.Name.LocalName != "line" && fill != "none" && outline.IsVisible(p))) return node;
        }
        return null;
    }
    private IEnumerable<(int Index, int Handle, PointF Position)> Handles(SvgPath path, XElement node)
    {
        var map = Mapping.Multiply(SvgEditing.Matrix(node));
        for (var i = 0; i < path.Segments.Count; i++)
        {
            var s = path.Segments[i];
            if (s.Kind == 'Z') continue;
            yield return (i, 0, P(map.Apply(s.End)));
            if (s.Kind is 'C' or 'Q') yield return (i, 1, P(map.Apply(s.Control1)));
            if (s.Kind == 'C') yield return (i, 2, P(map.Apply(s.Control2)));
        }
    }
    private RectangleF Bounds(XElement node)
    {
        using var outline = TryOutline(node);
        return outline is { PointCount: > 0 } ? outline.GetBounds() : RectangleF.Empty;
    }
    public SvgPoint SelectionCenter(XElement node)
    {
        if (!valid) throw new InvalidOperationException("No valid SVG viewport.");
        using var outline = Outline(node);
        if (outline.PointCount == 0) throw new InvalidOperationException("No editable geometry.");
        var bounds = outline.GetBounds();
        return Mapping.Inverse().Apply(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!valid || Document?.Root == null) return;
        var g = e.Graphics;
        var frame = Frame;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var clip = g.Save();
        g.SetClip(frame);
        g.FillRectangle(Brushes.White, frame);
        using var checker = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(235, 235, 235), Color.White);
        g.FillRectangle(checker, frame);
        if (image != null) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(image, frame); }
        else
        {
            // When the native backend is unavailable, show geometry only, not a simulated styled render.
            foreach (var node in SvgEditing.Shapes(Document.Root).Where(Visible))
            {
                using var fallback = TryOutline(node);
                if (fallback is { PointCount: > 0 }) g.DrawPath(Pens.DimGray, fallback);
            }
        }
        g.Restore(clip);
        g.DrawRectangle(Pens.Gray, frame.X, frame.Y, frame.Width, frame.Height);
        using var accent = new Pen(Color.FromArgb(99, 102, 241), 1.5f);
        using var dotted = new Pen(accent.Color, 1) { DashStyle = DashStyle.Dash };
        if (Selection != null && SvgEditing.IsShape(Selection))
        {
            using var outline = TryOutline(Selection, dragPath);
            if (outline is { PointCount: > 0 })
            {
                g.DrawPath(accent, outline);
                var bounds = outline.GetBounds();
                if (Tool == "Select")
                {
                    g.DrawRectangle(dotted, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    g.FillRectangle(Brushes.White, bounds.Right - 4, bounds.Bottom - 4, 8, 8);
                    g.DrawRectangle(accent, bounds.Right - 4, bounds.Bottom - 4, 8, 8);
                }
                if (dragging && Tool == "Select")
                {
                    if (resizing) g.DrawRectangle(dotted, bounds.X, bounds.Y, Math.Max(1, mouseNow.X - bounds.X), Math.Max(1, mouseNow.Y - bounds.Y));
                    else g.DrawRectangle(dotted, bounds.X + mouseNow.X - mouseDown.X, bounds.Y + mouseNow.Y - mouseDown.Y, bounds.Width, bounds.Height);
                }
            }
            if (Tool == "Nodes" && Selection.Name.LocalName == "path")
            {
                try
                {
                    var path = dragPath ?? SvgEditing.Geometry(Selection);
                    var map = Mapping.Multiply(SvgEditing.Matrix(Selection));
                    foreach (var handle in Handles(path, Selection))
                    {
                        var p = handle.Position;
                        if (handle.Handle != 0)
                        {
                            var anchor = handle.Handle == 1 ? path.StartOf(handle.Index) : path.Segments[handle.Index].End;
                            g.DrawLine(dotted, P(map.Apply(anchor)), p);
                            g.FillEllipse(Brushes.White, p.X - 4, p.Y - 4, 8, 8); g.DrawEllipse(accent, p.X - 4, p.Y - 4, 8, 8);
                        }
                        else
                        {
                            g.FillRectangle(handle.Index == SelectedSegment ? Brushes.Gold : Brushes.White, p.X - 4, p.Y - 4, 8, 8);
                            g.DrawRectangle(accent, p.X - 4, p.Y - 4, 8, 8);
                        }
                    }
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException) { }
            }
        }
        if (pending.Length > 0)
        {
            try
            {
                var map = Mapping.Multiply(SvgEditing.Matrix(DrawingParent));
                var points = pending.Select(p => P(map.Apply(p))).Append(new PointF(mouseNow.X, mouseNow.Y)).ToArray();
                if (points.Length > 1) g.DrawLines(accent, points);
            }
            catch (FormatException) { }
        }
        if (dragging && Tool is not ("Select" or "Nodes"))
        {
            if (Tool is "Line" or "Cubic" or "Quadratic" or "Arc") g.DrawLine(dotted, mouseDown, mouseNow);
            else
            {
                var r = Rectangle.FromLTRB(Math.Min(mouseDown.X, mouseNow.X), Math.Min(mouseDown.Y, mouseNow.Y), Math.Max(mouseDown.X, mouseNow.X), Math.Max(mouseDown.Y, mouseNow.Y));
                if (Tool is "Circle" or "Ellipse") g.DrawEllipse(dotted, r); else g.DrawRectangle(dotted, r);
            }
        }
    }
    public void CancelGesture()
    {
        dragging = false; resizing = false; panning = false; activeHandle = null; dragPath = null; pending = []; Capture = false; Invalidate();
    }
    private void SelectNode(XElement? node)
    {
        Selection = node; SelectedSegment = -1; SelectionChanged?.Invoke(node); Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!valid || Document?.Root == null) return;
        if (e.Button == MouseButtons.Middle)
        {
            Focus(); panning = true; panOrigin = e.Location; panStart = Pan; Capture = true; return;
        }
        if (e.Button != MouseButtons.Left || !Frame.Contains(e.Location)) return;
        Focus(); mouseDown = mouseNow = e.Location;
        try
        {
            if (Tool.StartsWith("Extend ", StringComparison.Ordinal))
            {
                if (Selection?.Name.LocalName != "path") throw new InvalidOperationException("Select a path to extend.");
                var path = SvgEditing.Geometry(Selection);
                path.Append(Tool[7..], LocalPoint(e.Location, Selection));
                Selection.SetAttributeValue("d", path.Serialize()); Edited?.Invoke(Selection); return;
            }
            if (Tool is "Path" or "Polygon" or "Polyline") { pending = [.. pending, ParentPoint(e.Location)]; Invalidate(); return; }
            if (Tool == "Nodes")
            {
                if (Selection?.Name.LocalName != "path") { SelectNode(Hit(e.Location)); return; }
                var path = SvgEditing.Geometry(Selection);
                foreach (var handle in Handles(path, Selection).OrderBy(h => h.Handle == 0 ? 0 : 1))
                    if (Math.Abs(handle.Position.X - e.X) <= 7 && Math.Abs(handle.Position.Y - e.Y) <= 7)
                    {
                        activeHandle = (handle.Index, handle.Handle); SelectedSegment = handle.Index; SegmentChanged?.Invoke(handle.Index);
                        dragging = true; Capture = true; Invalidate(); return;
                    }
                SelectNode(Hit(e.Location)); return;
            }
            if (Tool == "Select")
            {
                var bounds = Selection != null && SvgEditing.IsShape(Selection) ? Bounds(Selection) : RectangleF.Empty;
                resizing = bounds.Width > 1 && bounds.Height > 1 && Math.Abs(bounds.Right - e.X) < 8 && Math.Abs(bounds.Bottom - e.Y) < 8;
                if (!resizing) SelectNode(Hit(e.Location));
                if (Selection == null) return;
            }
            dragging = true; Capture = true; Invalidate();
        }
        catch (Exception ex) { CancelGesture(); Error?.Invoke(ex.Message); }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); mouseNow = e.Location;
        if (panning) { Pan = new(panStart.X + e.X - panOrigin.X, panStart.Y + e.Y - panOrigin.Y); Invalidate(); return; }
        if (dragging && activeHandle is { } handle && Selection != null)
        {
            try { dragPath = SvgEditing.Geometry(Selection); dragPath.MoveHandle(handle.Index, handle.Handle, LocalPoint(e.Location, Selection)); }
            catch (Exception ex) { CancelGesture(); Error?.Invoke(ex.Message); }
        }
        if (dragging || pending.Length > 0) Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (panning && e.Button == MouseButtons.Middle) { panning = false; Capture = false; return; }
        if (!dragging || e.Button != MouseButtons.Left) return;
        dragging = false; Capture = false;
        try
        {
            if (Math.Abs(e.X - mouseDown.X) + Math.Abs(e.Y - mouseDown.Y) < 2) return;
            if (Tool == "Nodes" && Selection != null && activeHandle is { } handle)
            {
                var path = SvgEditing.Geometry(Selection); path.MoveHandle(handle.Index, handle.Handle, LocalPoint(e.Location, Selection));
                Selection.SetAttributeValue("d", path.Serialize()); Edited?.Invoke(Selection);
            }
            else if (Tool == "Select" && Selection != null)
            {
                SvgMatrix operation;
                if (resizing)
                {
                    var b = Bounds(Selection);
                    var origin = Mapping.Inverse().Apply(new(b.Left, b.Top));
                    var old = Mapping.Inverse().Apply(new(b.Right, b.Bottom)); var target = RootPoint(e.Location);
                    var sx = Math.Max(.01, (target.X - origin.X) / (old.X - origin.X)); var sy = Math.Max(.01, (target.Y - origin.Y) / (old.Y - origin.Y));
                    operation = SvgMatrix.Translate(origin.X, origin.Y).Multiply(SvgMatrix.Scale(sx, sy)).Multiply(SvgMatrix.Translate(-origin.X, -origin.Y));
                }
                else { var delta = RootPoint(e.Location) - RootPoint(mouseDown); operation = SvgMatrix.Translate(delta.X, delta.Y); }
                SvgEditing.TransformInRoot(Selection, operation); Edited?.Invoke(Selection);
            }
            else if (Tool is not ("Select" or "Nodes"))
            {
                var parent = DrawingParent; var node = SvgEditing.Create(parent, Tool, ParentPoint(mouseDown), ParentPoint(e.Location));
                parent.Add(node); Edited?.Invoke(node);
            }
        }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
        finally { dragPath = null; activeHandle = null; resizing = false; Invalidate(); }
    }
    public void FinishPoints()
    {
        if (pending.Length == 0) return;
        try { var parent = DrawingParent; var node = SvgEditing.CreatePoints(parent, Tool, pending); pending = []; parent.Add(node); Edited?.Invoke(node); }
        catch (Exception e) { Error?.Invoke(e.Message); }
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && (dragging || panning)) CancelGesture();
    }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Escape || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { FinishPoints(); e.Handled = true; }
        if (e.KeyCode == Keys.Escape) { CancelGesture(); e.Handled = true; }
        base.OnKeyDown(e);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) image?.Dispose();
        base.Dispose(disposing);
    }
}
