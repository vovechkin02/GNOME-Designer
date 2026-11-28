using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Visual SVG editing workspace. The open source document remains the single undo/save authority.</summary>
internal sealed class SvgEditorWindow : Form
{
    private readonly SourceDocument source;
    private readonly Func<string, int, int, Task<Bitmap>> render;
    private readonly Func<string, string, Task<string>> combine;
    private bool combining;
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

    public SvgEditorWindow(SourceDocument source, Func<string, int, int, Task<Bitmap>> render, Func<string, string, Task<string>> combine)
    {
        this.source = source;
        this.render = render;
        this.combine = combine;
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
        tool.Items.AddRange(new object[] { "Select", "Nodes", "Gradient", "Rectangle", "Ellipse", "Circle", "Line", "Polygon", "Polyline", "Path", "Cubic", "Quadratic", "Arc", "Extend line", "Extend cubic", "Extend quadratic", "Extend arc" });
        tool.SelectedIndex = 0; bar.Items.Add(new ToolStripControlHost(tool));
        tool.SelectedIndexChanged += (_, _) =>
        {
            canvas.CancelGesture(); canvas.Tool = tool.Text;
            if (canvas.Tool != "Select" && canvas.SelectedShapes.Count > 1) canvas.SelectSingle(selected);
            else SelectElement(selected);
            canvas.Invalidate();
        };
        Button("Finish points", canvas.FinishPoints); Button("Cancel", canvas.CancelGesture);
        Button("To path", () => Edit(n => { SvgEditing.ConvertToPath(n); return n; }));
        Button("Split segment", () => PathEdit(p => p.Split(canvas.SelectedSegment)));
        Button("Delete node", () => PathEdit(p => p.RemoveNode(canvas.SelectedSegment)));
        Button("Close path", () => PathEdit(p => p.CloseSubpath()));
        Button("Open path", () => PathEdit(p => p.OpenSubpath()));
        bar.Items.Add(new ToolStripSeparator());
        Button("Group", Group); Button("Ungroup", Ungroup);
        Button("Duplicate", () => Edit(SvgEditing.Duplicate));
        Button("Delete", DeleteSelection);
        Button("Raise", () => Reorder(true)); Button("Lower", () => Reorder(false));
        Button("Rotate 90°", Rotate);
        var arrange = new ToolStripDropDownButton("Arrange");
        bar.Items.Add(arrange);
        foreach (var edge in new[] { "Left", "Center X", "Right", "Top", "Center Y", "Bottom" })
            arrange.DropDownItems.Add("Align " + edge, null, (_, _) => Run(() => Batch(nodes => SvgSelection.Align(nodes, edge))));
        arrange.DropDownItems.Add(new ToolStripSeparator());
        arrange.DropDownItems.Add("Distribute horizontal centers", null, (_, _) => Run(() => Batch(n => SvgSelection.Distribute(n, true, false))));
        arrange.DropDownItems.Add("Distribute vertical centers", null, (_, _) => Run(() => Batch(n => SvgSelection.Distribute(n, false, false))));
        arrange.DropDownItems.Add("Equal horizontal gaps", null, (_, _) => Run(() => Batch(n => SvgSelection.Distribute(n, true, true))));
        arrange.DropDownItems.Add("Equal vertical gaps", null, (_, _) => Run(() => Batch(n => SvgSelection.Distribute(n, false, true))));
        arrange.DropDownItems.Add("Select all shapes", null, (_, _) => Run(() => { tool.SelectedItem = "Select"; if (xml?.Root != null) canvas.SetSelection(SvgEditing.Shapes(xml.Root)); }));
        var boolean = new ToolStripDropDownButton("Boolean");
        bar.Items.Add(boolean);
        foreach (var (label, op) in new[] { ("Union", "union"), ("Subtract upper from lower", "difference"), ("Intersection", "intersection"), ("Exclusion / XOR", "exclusion") })
            boolean.DropDownItems.Add(label, null, (_, _) => _ = BooleanAsync(op));
        var gradients = new ToolStripDropDownButton("Gradient");
        bar.Items.Add(gradients);
        gradients.DropDownItems.Add("New linear fill", null, (_, _) => Run(() => CreateGradient(false)));
        gradients.DropDownItems.Add("New radial fill", null, (_, _) => Run(() => CreateGradient(true)));
        gradients.DropDownItems.Add("Edit fill handles", null, (_, _) => tool.SelectedItem = "Gradient");
        gradients.DropDownItems.Add("Add stop after selected", null, (_, _) => Run(AddStop));
        gradients.DropDownItems.Add("Remove selected stop", null, (_, _) => Run(RemoveStop));
        gradients.DropDownItems.Add("Set selected stop color…", null, (_, _) => Run(SetStopColor));
        Button("Copy XML", CopyElement); Button("Paste XML", PasteElement);
        Button("Export PNG", () => _ = ExportAsync());
        var zoom = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 75 };
        zoom.Items.AddRange(new object[] { "50%", "Fit", "150%", "200%", "400%", "800%" }); zoom.SelectedIndex = 1; bar.Items.Add(zoom);
        zoom.SelectedIndexChanged += (_, _) => { canvas.Zoom = zoom.SelectedIndex switch { 0 => .5, 2 => 1.5, 3 => 2, 4 => 4, 5 => 8, _ => 1 }; if (zoom.SelectedIndex == 1) canvas.Pan = PointF.Empty; canvas.Invalidate(); };
        var snap = new ToolStripButton("Snap") { CheckOnClick = true }; bar.Items.Add(snap); snap.CheckedChanged += (_, _) => canvas.Snap = snap.Checked;
        var grid = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 48 };
        grid.Items.AddRange(new object[] { "1", "2", "4", "8", "16" }); grid.SelectedIndex = 0; bar.Items.Add(grid); grid.SelectedIndexChanged += (_, _) => canvas.GridStep = double.Parse(grid.Text, System.Globalization.CultureInfo.InvariantCulture);
        tree.AfterSelect += (_, e) => { if (!syncing) { canvas.CancelGesture(); canvas.SelectSingle(e.Node?.Tag as XElement); } };
        canvas.SelectionChanged += SelectElement;
        canvas.Edited += node => Commit(node);
        canvas.SegmentChanged += index => { syncing = true; segments.SelectedIndex = index; syncing = false; ShowProperties(); };
        canvas.GradientHandleChanged += handle =>
        {
            syncing = true; segments.SelectedItem = handle; syncing = false; ShowProperties();
        };
        canvas.Error += message => status.Text = message;
        segments.SelectedIndexChanged += (_, _) =>
        {
            if (syncing) return;
            if (canvas.Tool == "Gradient") canvas.PreferredGradientHandle = segments.SelectedItem as string;
            else canvas.SelectedSegment = segments.SelectedIndex;
            canvas.Invalidate(); ShowProperties();
        };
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
        foreach (var item in Nodes(tree.Nodes)) item.BackColor = canvas.SelectedShapes.Count > 1 && item.Tag is XElement shape && canvas.SelectedShapes.Contains(shape) ? Color.FromArgb(224, 224, 255) : tree.BackColor;
        if (canvas.Tool == "Gradient" && element != null && SvgEditing.IsShape(element))
        {
            try
            {
                if (SvgGradient.Find(element) is { } gradient)
                {
                    foreach (var handle in gradient.Handles()) segments.Items.Add(handle.Name);
                    var previous = segments.Items.IndexOf(canvas.PreferredGradientHandle ?? "");
                    segments.SelectedIndex = previous >= 0 ? previous : 0;
                    canvas.PreferredGradientHandle = segments.SelectedItem as string;
                }
            }
            catch (FormatException e) { status.Text = e.Message; }
        }
        else if (element?.Name.LocalName == "path")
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
        var batch = canvas.SelectedShapes.ToArray();
        if (batch.Length > 0)
        {
            try
            {
                var b = SvgSelection.Bounds(batch);
                foreach (var (field, value) in new[] { ("Left", b.Left), ("Top", b.Top), ("Width", b.Width), ("Height", b.Height) })
                {
                    model.Add(field, "Root geometry bounds", "Explicit path bounds, excluding stroke and effects.", () => SvgNumbers.Format(value), text =>
                    {
                        var values = SvgNumbers.List(text);
                        if (values.Length != 1) throw new FormatException("Expected one number.");
                        SvgSelection.SetBounds(batch, field, values[0]); Commit(node, true);
                    });
                }
            }
            catch (FormatException e) { status.Text = e.Message; }
        }
        if (batch.Length > 1)
        {
            model.Add("Selected shapes", "Selection", "Use Arrange or drag the selection.", () => batch.Length.ToString());
            properties.SelectedObject = model;
            return;
        }
        var geometry = node.Name.LocalName switch
        {
            "svg" => new[] { "width", "height", "viewBox", "preserveAspectRatio" },
            "rect" => new[] { "x", "y", "width", "height", "rx", "ry" },
            "circle" => new[] { "cx", "cy", "r" },
            "ellipse" => new[] { "cx", "cy", "rx", "ry" },
            "line" => new[] { "x1", "y1", "x2", "y2" },
            "polygon" or "polyline" => new[] { "points" },
            "path" => new[] { "d" },
            "linearGradient" => new[] { "x1", "y1", "x2", "y2", "gradientUnits", "gradientTransform", "spreadMethod" },
            "radialGradient" => new[] { "cx", "cy", "r", "fx", "fy", "fr", "gradientUnits", "gradientTransform", "spreadMethod" },
            "stop" => new[] { "offset", "stop-color", "stop-opacity" },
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
        if (canvas.Tool == "Gradient" && SvgEditing.IsShape(node))
        {
            try
            {
                if (SvgGradient.Find(node) is { } gradient)
                {
                    model.Add("Gradient ID", "Fill gradient", "Editing changes every shape referencing this definition.", () => (string?)gradient.Definition.Attribute("id") ?? "");
                    if (TryStop(gradient) is { } stop)
                    {
                        foreach (var attr in new[] { "offset", "stop-color", "stop-opacity" })
                        {
                            model.Add(attr, "Selected gradient stop", "SVG presentation attribute.", () => (string?)stop.Attribute(attr) ?? "", value =>
                            {
                                if (attr == "offset")
                                {
                                    var copy = new XElement(stop); copy.SetAttributeValue(attr, value); _ = SvgGradient.Offset(copy);
                                }
                                stop.SetAttributeValue(attr, value.Length == 0 ? null : value); Commit(node, true);
                            });
                        }
                    }
                }
            }
            catch (FormatException e) { status.Text = e.Message; }
        }
        if (canvas.Tool != "Gradient" && node.Name.LocalName == "path" && canvas.SelectedSegment >= 0)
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
        if (canvas.SelectedShapes.Count > 1) throw new InvalidOperationException("This command requires a single element. Use Arrange for batch edits.");
        Commit(action(selected));
    }
    private void Batch(Action<IReadOnlyList<XElement>> action)
    {
        var nodes = canvas.SelectedShapes.ToArray();
        if (nodes.Length == 0 || selected == null) throw new InvalidOperationException("Select shapes first.");
        action(nodes); Commit(selected);
    }
    private void DeleteSelection()
    {
        if (canvas.SelectedShapes.Count <= 1) { Edit(n => { var parent = n.Parent!; n.Remove(); return parent; }); return; }
        var nodes = canvas.SelectedShapes.ToArray();
        var parent = nodes[0].Parent!;
        foreach (var node in nodes) node.Remove();
        Commit(parent);
    }
    private async Task BooleanAsync(string operation)
    {
        if (combining) return;
        try
        {
            var job = new SvgBoolean(canvas.SelectedShapes.ToArray(), operation);
            var snapshot = source.Text;
            var document = xml;
            combining = true;
            status.Text = "Combining filled geometry using Inkscape…";
            var result = await combine(job.Input, job.Operation);
            if (IsDisposed) return;
            if (source.Text != snapshot || document != xml) throw new InvalidOperationException("The source changed while the Boolean job ran. Retry the operation.");
            var node = job.Apply(result);
            canvas.SelectSingle(node); Commit(node);
        }
        catch (Exception e) { if (!IsDisposed) status.Text = e.Message; }
        finally { combining = false; }
    }
    private void CreateGradient(bool radial)
    {
        if (selected == null || canvas.SelectedShapes.Count != 1) throw new InvalidOperationException("Select one shape.");
        SvgGradient.Create(selected, radial); Commit(selected); tool.SelectedItem = "Gradient";
    }
    private SvgGradient CurrentGradient()
    {
        if (selected == null || canvas.SelectedShapes.Count != 1) throw new InvalidOperationException("Select one shape.");
        return SvgGradient.Find(selected) ?? throw new InvalidOperationException("Select a shape with an explicit local fill gradient.");
    }
    private XElement? TryStop(SvgGradient gradient)
    {
        var handle = canvas.PreferredGradientHandle;
        return handle != null && handle.StartsWith("Stop ") && int.TryParse(handle[5..], out var index) ? gradient.Stops.ElementAtOrDefault(index) : null;
    }
    private void AddStop()
    {
        var gradient = CurrentGradient();
        var stops = gradient.Stops;
        var previous = TryStop(gradient) ?? stops.FirstOrDefault();
        var index = Array.IndexOf(stops, previous);
        var offset = previous == null ? 0 : SvgGradient.Offset(previous);
        var next = index + 1 < stops.Length ? SvgGradient.Offset(stops[index + 1]) : 1;
        var stop = new XElement(gradient.Definition.Name.Namespace + "stop", new XAttribute("offset", SvgNumbers.Format((offset + Math.Max(offset, next)) / 2)), new XAttribute("stop-color", (string?)previous?.Attribute("stop-color") ?? "#6366f1"));
        if (previous != null) previous.AddAfterSelf(stop); else gradient.Definition.Add(stop);
        canvas.PreferredGradientHandle = "Stop " + (index + 1); Commit(selected!); tool.SelectedItem = "Gradient";
    }
    private void RemoveStop()
    {
        var gradient = CurrentGradient();
        if (gradient.Stops.Length <= 2) throw new InvalidOperationException("Keep at least two stops in the gradient.");
        var stop = TryStop(gradient) ?? throw new InvalidOperationException("Select a stop from the handle list.");
        stop.Remove(); canvas.PreferredGradientHandle = "Start"; Commit(selected!);
    }
    private void SetStopColor()
    {
        var gradient = CurrentGradient();
        var stop = TryStop(gradient) ?? throw new InvalidOperationException("Select a stop from the handle list.");
        using var picker = new ColorDialog { FullOpen = true };
        try { picker.Color = ColorTranslator.FromHtml((string?)stop.Attribute("stop-color") ?? "#000000"); } catch (Exception) { }
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        stop.SetAttributeValue("stop-color", $"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}"); Commit(selected!);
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
    private void Rotate() => Batch(nodes =>
    {
        var center = SvgSelection.Bounds(nodes).Center;
        SvgSelection.Transform(nodes, SvgMatrix.Translate(center.X, center.Y).Multiply(SvgMatrix.Rotate(90)).Multiply(SvgMatrix.Translate(-center.X, -center.Y)));
    });
    private void SaveSource()
    {
        if (Path.IsPathRooted(source.Path)) { source.Save(); return; }
        using var dialog = new SaveFileDialog { Filter = "SVG image|*.svg", FileName = Path.GetFileName(source.Path), DefaultExt = "svg" };
        if (dialog.ShowDialog(this) == DialogResult.OK) source.Save(dialog.FileName);
    }
    private void CopyElement()
    {
        if (selected == null || selected == xml?.Root || canvas.SelectedShapes.Count > 1) throw new InvalidOperationException("Select a single element to copy.");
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
                case Keys.Delete: Run(DeleteSelection); return true;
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
            else { canvas.SetImage(result); status.Text = "Native librsvg preview · Ctrl-click toggles shapes · drag empty canvas to select · gradient edits affect shared definitions"; }
        }
        catch (Exception e) { if (!IsDisposed && requested == revision) { canvas.SetImage(null); status.Text = "Native preview: " + e.Message + " (vector editing remains available)"; } }
        finally { rendering = false; if (!IsDisposed && requested != revision) { debounce.Stop(); debounce.Start(); } }
    }
}
