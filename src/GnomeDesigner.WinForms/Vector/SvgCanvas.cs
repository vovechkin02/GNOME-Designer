using System.ComponentModel;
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
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PointF Pan { get; set; }
    private (int Index, int Handle)? activeHandle;
    private SvgPath? dragPath;
    private SvgPoint[] pending = [];
    public XDocument? Document { get; private set; }
    private XElement? selection;
    private readonly List<XElement> selectedShapes = [];
    private string? gradientHandle;
    private bool marquee;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public XElement? Selection
    {
        get => selection;
        set
        {
            selection = value;
            if (value == null || !selectedShapes.Contains(value))
            {
                selectedShapes.Clear();
                if (value != null && SvgEditing.IsShape(value)) selectedShapes.Add(value);
            }
        }
    }
    public IReadOnlyList<XElement> SelectedShapes => selectedShapes;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? PreferredGradientHandle { get; set; }
    public void SetSelection(IEnumerable<XElement> nodes)
    {
        var next = nodes.Where(n => n.Document == Document && SvgEditing.IsShape(n)).Distinct().ToArray();
        selectedShapes.Clear();
        selectedShapes.AddRange(next);
        selection = selectedShapes.LastOrDefault();
        SelectedSegment = -1;
        SelectionChanged?.Invoke(selection);
        Invalidate();
    }
    public void SelectSingle(XElement? node)
    {
        selectedShapes.Clear();
        Selection = node;
        SelectedSegment = -1;
        SelectionChanged?.Invoke(node);
        Invalidate();
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Tool { get; set; } = "Select";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Zoom { get; set; } = 1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Snap { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double GridStep { get; set; } = 1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedSegment { get; set; } = -1;
    public event Action<XElement?>? SelectionChanged;
    public event Action<XElement>? Edited;
    public event Action<int>? SegmentChanged;
    public event Action<string>? GradientHandleChanged;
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
        if (Document != document) { selectedShapes.Clear(); selection = null; }
        Document = document;
        valid = false;
        pending = [];
        dragging = false; resizing = false; activeHandle = null; dragPath = null; gradientHandle = null; marquee = false;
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
    private RectangleF BatchBounds()
    {
        var bounds = new List<RectangleF>();
        foreach (var node in selectedShapes)
        {
            using var outline = TryOutline(node);
            if (outline is { PointCount: > 0 }) bounds.Add(outline.GetBounds());
        }
        return bounds.Count == 0 ? RectangleF.Empty : bounds.Aggregate(RectangleF.Union);
    }
    private SvgGradient? ActiveGradient() => Selection != null && selectedShapes.Count == 1 ? SvgGradient.Find(Selection) : null;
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
                if (Tool == "Select" && selectedShapes.Count <= 1)
                {
                    g.DrawRectangle(dotted, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    g.FillRectangle(Brushes.White, bounds.Right - 4, bounds.Bottom - 4, 8, 8);
                    g.DrawRectangle(accent, bounds.Right - 4, bounds.Bottom - 4, 8, 8);
                }
                if (dragging && Tool == "Select" && selectedShapes.Count <= 1 && !marquee)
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
        if (Tool == "Select" && selectedShapes.Count > 1)
        {
            foreach (var node in selectedShapes.Where(n => n != Selection))
            {
                using var outline = TryOutline(node);
                if (outline is { PointCount: > 0 }) g.DrawPath(accent, outline);
            }
            var bounds = BatchBounds();
            g.DrawRectangle(dotted, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            g.FillRectangle(Brushes.White, bounds.Right - 4, bounds.Bottom - 4, 8, 8);
            g.DrawRectangle(accent, bounds.Right - 4, bounds.Bottom - 4, 8, 8);
            if (dragging && !marquee)
            {
                if (resizing) g.DrawRectangle(dotted, bounds.X, bounds.Y, Math.Max(1, mouseNow.X - bounds.X), Math.Max(1, mouseNow.Y - bounds.Y));
                else g.DrawRectangle(dotted, bounds.X + mouseNow.X - mouseDown.X, bounds.Y + mouseNow.Y - mouseDown.Y, bounds.Width, bounds.Height);
            }
        }
        if (marquee && dragging)
        {
            var region = MarqueeBounds();
            using var shade = new SolidBrush(Color.FromArgb(35, accent.Color));
            g.FillRectangle(shade, region);
            g.DrawRectangle(dotted, region.X, region.Y, region.Width, region.Height);
        }
        if (Tool == "Gradient")
        {
            try
            {
                if (ActiveGradient() is { } gradient)
                {
                    var handles = gradient.Handles().ToArray();
                    PointF Position(SvgPoint point) => P(Mapping.Apply(point));
                    g.DrawLine(accent, Position(handles[0].Point), Position(handles[1].Point));
                    foreach (var (name, point) in handles)
                    {
                        var p = Position(point);
                        if (gradientHandle == name && dragging) p = mouseNow;
                        var stop = name.StartsWith("Stop ");
                        var radius = stop ? 3 : 6;
                        if (stop) { g.FillEllipse(Brushes.Gold, p.X-radius, p.Y-radius, radius*2, radius*2); g.DrawEllipse(accent, p.X-radius, p.Y-radius, radius*2, radius*2); }
                        else { g.FillRectangle(Brushes.White, p.X-radius, p.Y-radius, radius*2, radius*2); g.DrawRectangle(accent, p.X-radius, p.Y-radius, radius*2, radius*2); }
                    }
                }
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { }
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
        if (dragging && Tool is not ("Select" or "Nodes" or "Gradient"))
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
        dragging = false; resizing = false; panning = false; activeHandle = null; dragPath = null; gradientHandle = null; marquee = false; pending = []; Capture = false; Invalidate();
    }
    private void SelectNode(XElement? node)
    {
        SelectSingle(node);
    }
    private Rectangle MarqueeBounds() => Rectangle.FromLTRB(Math.Min(mouseDown.X, mouseNow.X), Math.Min(mouseDown.Y, mouseNow.Y), Math.Max(mouseDown.X, mouseNow.X), Math.Max(mouseDown.Y, mouseNow.Y));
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
            if (Tool == "Gradient")
            {
                if (ActiveGradient() is { } gradient)
                {
                    var hits = gradient.Handles().Select(h => (h.Name, Position: P(Mapping.Apply(h.Point))))
                        .Where(h => Math.Abs(h.Position.X - e.X) <= 8 && Math.Abs(h.Position.Y - e.Y) <= 8).ToArray();
                    var hit = hits.FirstOrDefault(h => h.Name == PreferredGradientHandle);
                    if (hit.Name == null) hit = hits.FirstOrDefault();
                    if (hit.Name != null)
                    {
                        gradientHandle = hit.Name;
                        PreferredGradientHandle = hit.Name;
                        GradientHandleChanged?.Invoke(hit.Name);
                        dragging = true; Capture = true; return;
                    }
                }
                SelectNode(Hit(e.Location)); return;
            }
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
                var bounds = BatchBounds();
                resizing = bounds.Width > 1 && bounds.Height > 1 && Math.Abs(bounds.Right - e.X) < 8 && Math.Abs(bounds.Bottom - e.Y) < 8;
                if (!resizing)
                {
                    var hit = Hit(e.Location);
                    var additive = (ModifierKeys & (Keys.Control | Keys.Shift)) != 0;
                    if (hit == null) { if (!additive) SelectNode(null); marquee = true; }
                    else if (additive)
                    {
                        var next = selectedShapes.ToList();
                        if (!next.Remove(hit)) next.Add(hit);
                        SetSelection(next); return;
                    }
                    else if (!selectedShapes.Contains(hit)) SelectNode(hit);
                }
                if (Selection == null && !marquee) return;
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
            if (Tool == "Select" && marquee)
            {
                mouseNow = e.Location;
                var region = MarqueeBounds();
                var hits = SvgEditing.Shapes(Document!.Root!).Where(Visible).Where(n => { var b = Bounds(n); return !b.IsEmpty && region.Contains(Rectangle.Ceiling(b)); });
                SetSelection(selectedShapes.Concat(hits).ToArray());
            }
            else if (Tool == "Gradient" && Selection != null && gradientHandle != null)
            {
                var gradient = ActiveGradient() ?? throw new InvalidOperationException("Select an explicit local fill gradient.");
                gradient.Move(gradientHandle, RootPoint(e.Location)); Edited?.Invoke(Selection);
            }
            else if (Tool == "Nodes" && Selection != null && activeHandle is { } handle)
            {
                var path = SvgEditing.Geometry(Selection); path.MoveHandle(handle.Index, handle.Handle, LocalPoint(e.Location, Selection));
                Selection.SetAttributeValue("d", path.Serialize()); Edited?.Invoke(Selection);
            }
            else if (Tool == "Select" && Selection != null)
            {
                SvgMatrix operation;
                if (resizing)
                {
                    var b = BatchBounds();
                    var origin = Mapping.Inverse().Apply(new(b.Left, b.Top));
                    var old = Mapping.Inverse().Apply(new(b.Right, b.Bottom)); var target = RootPoint(e.Location);
                    var sx = Math.Max(.01, (target.X - origin.X) / (old.X - origin.X)); var sy = Math.Max(.01, (target.Y - origin.Y) / (old.Y - origin.Y));
                    operation = SvgMatrix.Translate(origin.X, origin.Y).Multiply(SvgMatrix.Scale(sx, sy)).Multiply(SvgMatrix.Translate(-origin.X, -origin.Y));
                }
                else { var delta = RootPoint(e.Location) - RootPoint(mouseDown); operation = SvgMatrix.Translate(delta.X, delta.Y); }
                SvgSelection.Transform(selectedShapes, operation); Edited?.Invoke(Selection);
            }
            else if (Tool is not ("Select" or "Nodes" or "Gradient"))
            {
                var parent = DrawingParent; var node = SvgEditing.Create(parent, Tool, ParentPoint(mouseDown), ParentPoint(e.Location));
                parent.Add(node); Edited?.Invoke(node);
            }
        }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
        finally { dragPath = null; activeHandle = null; resizing = false; gradientHandle = null; marquee = false; Invalidate(); }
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
