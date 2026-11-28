using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Visual SVG editing workspace. The open source document remains the single undo/save authority.</summary>
internal sealed class SvgEditorWindow : Form
{
    private readonly SourceDocument source;
    private readonly Func<string, int, int, Task<Bitmap>> render;
    private readonly SvgCanvas canvas = new() { Dock = DockStyle.Fill };
    private readonly TreeView tree = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly PropertyGrid properties = new() { Dock = DockStyle.Fill, ToolbarVisible = false };
    private readonly ComboBox segments = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox tool = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 105 };
    private readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 180 };
    private XDocument? xml;
    private XElement? selected;
    private bool syncing;
    private bool committing;
    private bool rendering;
    private int revision;

    public SvgEditorWindow(SourceDocument source, Func<string, int, int, Task<Bitmap>> render)
    {
        this.source = source;
        this.render = render;
        Text = "SVG Designer — " + Path.GetFileName(source.Path);
        Width = 1180; Height = 780; MinimumSize = new Size(850, 480); StartPosition = FormStartPosition.CenterParent;
        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, CanOverflow = true };
        var layout = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, Width = 1150, SplitterDistance = 220, Panel1MinSize = 120 };
        var right = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, Width = 920, SplitterDistance = 640, Panel2MinSize = 180, FixedPanel = FixedPanel.Panel2 };
        layout.Panel1.Controls.Add(tree); layout.Panel2.Controls.Add(right); right.Panel1.Controls.Add(canvas);
        right.Panel2.Controls.Add(properties); right.Panel2.Controls.Add(segments);
        var strip = new StatusStrip(); strip.Items.Add(status);
        Controls.Add(layout); Controls.Add(strip); Controls.Add(bar);
        ToolStripButton Button(string name, Action action)
        {
            var item = new ToolStripButton(name); item.Click += (_, _) => Run(action); bar.Items.Add(item); return item;
        }
        Button("Undo", source.Undo); Button("Redo", source.Redo); Button("Save", SaveSource);
        bar.Items.Add(new ToolStripSeparator());
        tool.Items.AddRange(new object[] { "Select", "Nodes", "Rectangle", "Ellipse", "Circle", "Line", "Polygon", "Polyline", "Path", "Cubic", "Quadratic", "Arc", "Extend line", "Extend cubic", "Extend quadratic", "Extend arc" });
        tool.SelectedIndex = 0; bar.Items.Add(new ToolStripControlHost(tool));
        tool.SelectedIndexChanged += (_, _) => { canvas.CancelGesture(); canvas.Tool = tool.Text; canvas.Invalidate(); };
        Button("Finish points", canvas.FinishPoints); Button("Cancel", canvas.CancelGesture);
        Button("To path", () => Edit(n => { SvgEditing.ConvertToPath(n); return n; }));
        Button("Split segment", () => PathEdit(p => p.Split(canvas.SelectedSegment)));
        Button("Delete node", () => PathEdit(p => p.RemoveNode(canvas.SelectedSegment)));
        Button("Close path", () => PathEdit(p => p.CloseSubpath()));
        Button("Open path", () => PathEdit(p => p.OpenSubpath()));
        bar.Items.Add(new ToolStripSeparator());
        Button("Group", Group); Button("Ungroup", Ungroup);
        Button("Duplicate", () => Edit(SvgEditing.Duplicate));
        Button("Delete", () => Edit(n => { var parent = n.Parent; n.Remove(); return parent!; }));
        Button("Raise", () => Reorder(true)); Button("Lower", () => Reorder(false));
        Button("Rotate 90°", Rotate);
        Button("Copy XML", CopyElement); Button("Paste XML", PasteElement);
        Button("Export PNG", () => _ = ExportAsync());
        var zoom = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 75 };
        zoom.Items.AddRange(new object[] { "50%", "Fit", "150%", "200%", "400%", "800%" }); zoom.SelectedIndex = 1; bar.Items.Add(zoom);
        zoom.SelectedIndexChanged += (_, _) => { canvas.Zoom = zoom.SelectedIndex switch { 0 => .5, 2 => 1.5, 3 => 2, 4 => 4, 5 => 8, _ => 1 }; if (zoom.SelectedIndex == 1) canvas.Pan = PointF.Empty; canvas.Invalidate(); };
        var snap = new ToolStripButton("Snap") { CheckOnClick = true }; bar.Items.Add(snap); snap.CheckedChanged += (_, _) => canvas.Snap = snap.Checked;
        var grid = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 48 };
        grid.Items.AddRange(new object[] { "1", "2", "4", "8", "16" }); grid.SelectedIndex = 0; bar.Items.Add(grid); grid.SelectedIndexChanged += (_, _) => canvas.GridStep = double.Parse(grid.Text, System.Globalization.CultureInfo.InvariantCulture);
        tree.AfterSelect += (_, e) => { if (!syncing) { canvas.CancelGesture(); SelectElement(e.Node?.Tag as XElement); } };
        canvas.SelectionChanged += SelectElement;
        canvas.Edited += node => Commit(node);
        canvas.SegmentChanged += index => { syncing = true; segments.SelectedIndex = index; syncing = false; ShowProperties(); };
        canvas.Error += message => status.Text = message;
        segments.SelectedIndexChanged += (_, _) => { if (!syncing) { canvas.SelectedSegment = segments.SelectedIndex; canvas.Invalidate(); ShowProperties(); } };
        debounce.Tick += (_, _) => { debounce.Stop(); _ = RenderAsync(); };
        source.Changed += SourceChanged;
        FormClosed += (_, _) => { source.Changed -= SourceChanged; debounce.Stop(); debounce.Dispose(); revision++; };
        Shown += (_, _) => Reload();
    }
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { status.Text = e.Message; }
    }
    private static int[] Address(XElement? node)
    {
        if (node == null) return [];
        return node.AncestorsAndSelf().Reverse().Skip(1).Select(n => n.ElementsBeforeSelf().Count()).ToArray();
    }
    private static XElement? Resolve(XElement? root, int[] address)
    {
        foreach (var index in address) root = root?.Elements().ElementAtOrDefault(index);
        return root;
    }
    private void SourceChanged(object? sender, EventArgs e)
    {
        if (!committing) Reload();
    }
    private void Reload()
    {
        Text = "SVG Designer — " + Path.GetFileName(source.Path);
        var address = Address(selected);
        try
        {
            xml = SvgDocument.Parse(source.Text);
            canvas.SetDocument(xml); canvas.SetImage(null);
            RefreshTree(Resolve(xml.Root, address) ?? xml.Root);
            QueueRender();
        }
        catch (Exception e) { xml = null; selected = null; canvas.Selection = null; canvas.SetDocument(null); canvas.SetImage(null); tree.Nodes.Clear(); properties.SelectedObject = null; status.Text = e.Message; revision++; }
    }
    private void RefreshTree(XElement? selection)
    {
        syncing = true;
        tree.BeginUpdate();
        try
        {
            tree.Nodes.Clear();
            TreeNode Build(XElement n)
            {
                var label = n.Name.LocalName + ((string?)n.Attribute("id") is { } id ? " #" + id : "");
                var item = new TreeNode(label) { Tag = n };
                foreach (var child in n.Elements()) item.Nodes.Add(Build(child));
                return item;
            }
            if (xml?.Root != null) { tree.Nodes.Add(Build(xml.Root)); tree.Nodes[0].Expand(); }
        }
        finally { tree.EndUpdate(); syncing = false; }
        SelectElement(selection);
    }
    private static IEnumerable<TreeNode> Nodes(TreeNodeCollection items)
    {
        foreach (TreeNode item in items) { yield return item; foreach (var child in Nodes(item.Nodes)) yield return child; }
    }
    private void SelectElement(XElement? element)
    {
        if (selected != element) canvas.SelectedSegment = -1;
        selected = element; canvas.Selection = element;
        syncing = true;
        tree.SelectedNode = Nodes(tree.Nodes).FirstOrDefault(n => n.Tag == element);
        tree.SelectedNode?.EnsureVisible();
        segments.Items.Clear();
        if (element?.Name.LocalName == "path")
        {
            try
            {
                var path = SvgEditing.Geometry(element);
                for (var i = 0; i < path.Segments.Count; i++) segments.Items.Add($"{i}: {path.Segments[i].Kind}");
                segments.SelectedIndex = canvas.SelectedSegment >= 0 && canvas.SelectedSegment < segments.Items.Count ? canvas.SelectedSegment : -1;
            }
            catch (FormatException e) { status.Text = e.Message; }
        }
        syncing = false; ShowProperties(); canvas.Invalidate();
    }
    private void ShowProperties()
    {
        if (selected == null) { properties.SelectedObject = null; return; }
        var node = selected;
        var model = new PropertyModel();
        var geometry = node.Name.LocalName switch
        {
            "svg" => new[] { "width", "height", "viewBox", "preserveAspectRatio" },
            "rect" => new[] { "x", "y", "width", "height", "rx", "ry" },
            "circle" => new[] { "cx", "cy", "r" },
            "ellipse" => new[] { "cx", "cy", "rx", "ry" },
            "line" => new[] { "x1", "y1", "x2", "y2" },
            "polygon" or "polyline" => new[] { "points" },
            "path" => new[] { "d" },
            _ => Array.Empty<string>()
        };
        void Add(string name, string category)
        {
            model.Add(name, category, "SVG attribute (empty removes it).", () => (string?)node.Attribute(name) ?? "", value =>
            {
                if (name == "d" && value.Length > 0) _ = SvgPath.Parse(value);
                if (name == "transform" && value.Length > 0) _ = SvgMatrix.Parse(value);
                node.SetAttributeValue(name, value.Length == 0 ? null : value);
                // The property grid must finish editing its current descriptor before it is replaced.
                Commit(node, true);
            });
        }
        model.Add("Element", "Identity", "SVG element name", () => node.Name.LocalName);
        foreach (var name in geometry) Add(name, "Geometry");
        foreach (var name in new[] { "id", "class", "transform", "style", "fill", "fill-opacity", "fill-rule", "stroke", "stroke-width", "stroke-opacity", "stroke-linecap", "stroke-linejoin", "stroke-dasharray", "opacity", "display", "visibility", "clip-path", "mask", "filter" }) Add(name, "Appearance / identity");
        if (node.Name.LocalName == "path" && canvas.SelectedSegment >= 0)
        {
            try
            {
                var index = canvas.SelectedSegment;
                var path = SvgEditing.Geometry(node);
                var s = path.Segments[index];
                void SegmentValue(string name, Func<SvgSegment, double> get, Func<SvgSegment, double, SvgSegment> set)
                {
                    model.Add(name, "Selected path segment", "Absolute user coordinates or arc parameters.", () => SvgNumbers.Format(get(SvgEditing.Geometry(node).Segments[index])), value =>
                    {
                        var parsed = SvgNumbers.List(value);
                        if (parsed.Length != 1) throw new FormatException("Expected a number.");
                        var p = SvgEditing.Geometry(node); p.Segments[index] = set(p.Segments[index], parsed[0]); node.SetAttributeValue("d", p.Serialize()); Commit(node, true);
                    });
                }
                model.Add("Command", "Selected path segment", "Normalized SVG command", () => s.Kind.ToString());
                void Coordinate(string name, int handle, bool x)
                {
                    SvgPoint Get(SvgSegment segment) => handle switch { 1 => segment.Control1, 2 => segment.Control2, _ => segment.End };
                    model.Add(name, "Selected path segment", "Absolute user coordinate", () =>
                    {
                        var point = Get(SvgEditing.Geometry(node).Segments[index]); return SvgNumbers.Format(x ? point.X : point.Y);
                    }, value =>
                    {
                        var numbers = SvgNumbers.List(value);
                        if (numbers.Length != 1) throw new FormatException("Expected a number.");
                        var p = SvgEditing.Geometry(node); var point = Get(p.Segments[index]);
                        p.MoveHandle(index, handle, x ? point with { X = numbers[0] } : point with { Y = numbers[0] });
                        node.SetAttributeValue("d", p.Serialize()); Commit(node, true);
                    });
                }
                if (s.Kind != 'Z') { Coordinate("End X", 0, true); Coordinate("End Y", 0, false); }
                if (s.Kind is 'C' or 'Q') { Coordinate("Control 1 X", 1, true); Coordinate("Control 1 Y", 1, false); }
                if (s.Kind == 'C') { Coordinate("Control 2 X", 2, true); Coordinate("Control 2 Y", 2, false); }
                if (s.Kind == 'A')
                {
                    SegmentValue("Radius X", v => v.RadiusX, (v, n) => v with { RadiusX = Math.Abs(n) });
                    SegmentValue("Radius Y", v => v.RadiusY, (v, n) => v with { RadiusY = Math.Abs(n) });
                    SegmentValue("Rotation", v => v.Rotation, (v, n) => v with { Rotation = n });
                    void Flag(string name, Func<SvgSegment, bool> get, Func<SvgSegment, bool, SvgSegment> set) => model.Add(name, "Selected path segment", "SVG arc flag", () => get(SvgEditing.Geometry(node).Segments[index]).ToString(), value =>
                    {
                        var p = SvgEditing.Geometry(node); p.Segments[index] = set(p.Segments[index], bool.Parse(value)); node.SetAttributeValue("d", p.Serialize()); Commit(node, true);
                    }, ["True", "False"]);
                    Flag("Large arc", v => v.LargeArc, (v, n) => v with { LargeArc = n });
                    Flag("Sweep", v => v.Sweep, (v, n) => v with { Sweep = n });
                }
            }
            catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException) { status.Text = e.Message; }
        }
        properties.SelectedObject = model;
    }
    private void Commit(XElement node, bool defer = false)
    {
        if (xml == null) return;
        committing = true;
        try { SvgEditing.Commit(source, xml); }
        finally { committing = false; }
        canvas.SetDocument(xml); canvas.Selection = node;
        if (defer) BeginInvoke(new Action(() => { if (!IsDisposed && node.Document == xml) RefreshTree(node); }));
        else RefreshTree(node);
        QueueRender();
    }
    private void Edit(Func<XElement, XElement> action)
    {
        if (selected == null || selected == xml?.Root) throw new InvalidOperationException("Select a non-root SVG element.");
        Commit(action(selected));
    }
    private void PathEdit(Action<SvgPath> action) => Edit(n =>
    {
        if (n.Name.LocalName != "path") throw new InvalidOperationException("Select a path first.");
        var p = SvgEditing.Geometry(n); action(p); n.SetAttributeValue("d", p.Serialize()); canvas.SelectedSegment = -1; return n;
    });
    private void Reorder(bool raise) => Edit(n =>
    {
        var sibling = raise ? n.ElementsAfterSelf().FirstOrDefault() : n.ElementsBeforeSelf().LastOrDefault();
        if (sibling != null) { n.Remove(); if (raise) sibling.AddAfterSelf(n); else sibling.AddBeforeSelf(n); }
        return n;
    });
    private void Group() => Edit(n =>
    {
        var group = new XElement(n.Name.Namespace + "g"); n.AddBeforeSelf(group); n.Remove(); group.Add(n); return group;
    });
    private void Ungroup() => Edit(n =>
    {
        if (n.Name.LocalName != "g" || n.Attributes().Any()) throw new InvalidOperationException("Only attribute-free groups can be ungrouped without changing styles or references.");
        var parent = n.Parent!; var children = n.Nodes().ToArray(); foreach (var child in children) { child.Remove(); n.AddBeforeSelf(child); } n.Remove(); return children.OfType<XElement>().FirstOrDefault() ?? parent;
    });
    private void Rotate() => Edit(n =>
    {
        if (!SvgEditing.IsShape(n)) throw new InvalidOperationException("Select a shape.");
        var p = SvgEditing.Geometry(n); if (p.Segments.Count == 0) return n;
        var center = canvas.SelectionCenter(n);
        SvgEditing.TransformInRoot(n, SvgMatrix.Translate(center.X, center.Y).Multiply(SvgMatrix.Rotate(90)).Multiply(SvgMatrix.Translate(-center.X, -center.Y))); return n;
    });
    private void SaveSource()
    {
        if (Path.IsPathRooted(source.Path)) { source.Save(); return; }
        using var dialog = new SaveFileDialog { Filter = "SVG image|*.svg", FileName = Path.GetFileName(source.Path), DefaultExt = "svg" };
        if (dialog.ShowDialog(this) == DialogResult.OK) source.Save(dialog.FileName);
    }
    private void CopyElement()
    {
        if (selected == null || selected == xml?.Root) throw new InvalidOperationException("Select an element.");
        Clipboard.SetText(selected.ToString(SaveOptions.DisableFormatting));
    }
    private void PasteElement()
    {
        if (xml?.Root == null || !Clipboard.ContainsText()) return;
        var wrapper = SvgDocument.Parse("<svg xmlns=\"http://www.w3.org/2000/svg\">" + Clipboard.GetText() + "</svg>");
        var node = wrapper.Root!.Elements().Single();
        if (node.Name.Namespace != xml.Root.Name.Namespace || !(SvgEditing.IsShape(node) || node.Name.LocalName == "g")) throw new InvalidOperationException("Paste a shape or group in the document's SVG namespace.");
        var copy = SvgEditing.CloneForInsertion(node, xml.Root);
        var parent = selected?.Name.LocalName == "g" ? selected : xml.Root; parent.Add(copy); Commit(copy);
    }
    private async Task ExportAsync()
    {
        try
        {
            if (xml?.Root == null) return;
            var viewport = SvgViewport.FromRoot(xml.Root);
            var scale = Math.Min(1, 4096 / Math.Max(viewport.PixelWidth, viewport.PixelHeight));
            using var dialog = new SaveFileDialog { Filter = "PNG image|*.png", FileName = Path.GetFileNameWithoutExtension(source.Path) + ".png", DefaultExt = "png" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            using var bitmap = await render(source.Text, Math.Max(1, (int)Math.Round(viewport.PixelWidth * scale)), Math.Max(1, (int)Math.Round(viewport.PixelHeight * scale)));
            if (!IsDisposed) { bitmap.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png); status.Text = "PNG exported."; }
        }
        catch (Exception e) { if (!IsDisposed) status.Text = e.Message; }
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.S)) { Run(SaveSource); return true; }
        if (canvas.ContainsFocus || tree.ContainsFocus)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.Z: Run(source.Undo); return true;
                case Keys.Control | Keys.Y: Run(source.Redo); return true;
                case Keys.Control | Keys.C: Run(CopyElement); return true;
                case Keys.Control | Keys.V: Run(PasteElement); return true;
                case Keys.Delete: Run(() => Edit(n => { var parent = n.Parent!; n.Remove(); return parent; })); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    private void QueueRender()
    {
        canvas.SetImage(null);
        revision++; status.Text = "Rendering native preview…"; debounce.Stop(); debounce.Start();
    }
    private async Task RenderAsync()
    {
        if (rendering || xml?.Root == null || IsDisposed) return;
        rendering = true; var requested = revision;
        try
        {
            var viewport = SvgViewport.FromRoot(xml.Root);
            var scale = 1024 / Math.Max(viewport.PixelWidth, viewport.PixelHeight);
            var w = Math.Max(1, (int)Math.Round(viewport.PixelWidth * scale)); var h = Math.Max(1, (int)Math.Round(viewport.PixelHeight * scale));
            var result = await render(source.Text, w, h);
            if (IsDisposed || requested != revision) result.Dispose();
            else { canvas.SetImage(result); status.Text = "Native librsvg preview · middle-drag pans · Enter finishes a point path"; }
        }
        catch (Exception e) { if (!IsDisposed && requested == revision) { canvas.SetImage(null); status.Text = "Native preview: " + e.Message + " (vector editing remains available)"; } }
        finally { rendering = false; if (!IsDisposed && requested != revision) { debounce.Stop(); debounce.Start(); } }
    }
}
