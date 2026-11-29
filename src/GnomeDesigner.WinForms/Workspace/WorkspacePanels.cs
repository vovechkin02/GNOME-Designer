using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Materializes a dock layout without recreating its live tool and document controls.</summary>
internal sealed partial class WorkspacePanels : IMessageFilter
{
    private readonly Form owner;
    private readonly Control document;
    private readonly Dictionary<string, Control> tools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GroupView> groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Form> windows = new(StringComparer.Ordinal);
    private readonly List<string> windowOrder = [];
    private readonly Dictionary<DockEdge, ToolStrip> strips = new();
    private readonly TableLayoutPanel table = new() { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, Margin = Padding.Empty, Padding = Padding.Empty };
    private readonly Panel surface = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly System.Windows.Forms.Timer hoverTimer = new() { Interval = 120 };
    private DockLayout layout = DockLayout.Default();
    private bool rebuilding;
    private bool shuttingDown;
    private bool initialized;
    private Control? rootView;

    private sealed record GroupView(Control Host, TabControl? Tabs);

    public WorkspacePanels(Form owner, Control document)
    {
        this.owner = owner;
        this.document = document;
        Host = new Panel { Dock = DockStyle.Fill };
        for (var i = 0; i < 3; i++)
        {
            table.ColumnStyles.Add(new ColumnStyle(i == 1 ? SizeType.Percent : SizeType.Absolute, i == 1 ? 100 : 0));
            table.RowStyles.Add(new RowStyle(i == 1 ? SizeType.Percent : SizeType.Absolute, i == 1 ? 100 : 0));
        }
        table.Controls.Add(surface, 1, 1);
        AddStrip(DockEdge.Left, 0, 1);
        AddStrip(DockEdge.Right, 2, 1);
        AddStrip(DockEdge.Top, 1, 0);
        AddStrip(DockEdge.Bottom, 1, 2);
        Host.Controls.Add(table);
        surface.SizeChanged += (_, _) => PositionFlyout();
        owner.DpiChanged += (_, _) => { if (initialized && !shuttingDown) { RefreshStrips(); PositionFlyout(); } };
        hoverTimer.Tick += (_, _) => PollFlyout();
    }

    public Panel Host { get; }

    public void Register(string name, Control control)
    {
        if (initialized || !DockLayout.ToolNames.Contains(name)) throw new ArgumentException("Unknown or already initialized tool.", nameof(name));
        tools.Add(name, control);
    }

    public void Initialize(WorkspaceSettings settings)
    {
        if (initialized) return;
        if (tools.Count != DockLayout.ToolNames.Count) throw new InvalidOperationException("All workspace tools must be registered.");
        layout = settings.Docking is { } saved && saved.IsValid() ? saved : DockLayout.FromLegacy(settings.DockLocations, settings.Floating);
        initialized = true;
        Application.AddMessageFilter(this);
        hoverTimer.Start();
        Rebuild();
    }

    public DockLayout Snapshot()
    {
        CaptureBounds();
        return layout;
    }

    public void Reset() => Change(_ => DockLayout.Default());
    public void RestoreDocked() => Change(value => value.RestoreAll());

    public void ShowPanel(string name)
    {
        if (!initialized || shuttingDown || !tools.ContainsKey(name)) return;
        if (layout.Parked.FirstOrDefault(item => item.Panel == name) is { } parked)
        {
            if (parked.Hidden) Change(value => value.Restore(name));
            else { OpenFlyout(name, true); return; }
        }
        if (layout.GroupFor(name) is { } group && groups.TryGetValue(group.Id, out var view))
        {
            if (view.Tabs != null) view.Tabs.SelectedTab = view.Tabs.TabPages.Cast<TabPage>().First(page => Equals(page.Tag, name));
            view.Host.FindForm()?.Activate();
            tools[name].Focus();
        }
    }

    private void Change(Func<DockLayout, DockLayout> operation)
    {
        if (!initialized || shuttingDown || rebuilding) return;
        CaptureBounds();
        var next = operation(layout);
        if (ReferenceEquals(next, layout)) return;
        if (!next.IsValid()) throw new InvalidOperationException("The docking operation generated an invalid layout.");
        var previous = layout;
        layout = next;
        try { Rebuild(); }
        catch
        {
            layout = previous;
            Rebuild();
            throw;
        }
    }

    private void Queue(Action action)
    {
        if (shuttingDown || owner.IsDisposed || !owner.IsHandleCreated) return;
        owner.BeginInvoke(new Action(() =>
        {
            if (shuttingDown || owner.IsDisposed) return;
            try { action(); }
            catch (Exception error) { MessageBox.Show(owner, error.Message, "Workspace docking", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }));
    }

    private void CaptureBounds()
    {
        foreach (var (id, window) in windows)
        {
            if (window.IsDisposed) continue;
            var bounds = window.WindowState == FormWindowState.Normal ? window.Bounds : window.RestoreBounds;
            layout = layout.SetBounds(id, new(bounds.X, bounds.Y, Math.Clamp(bounds.Width, 200, 20000), Math.Clamp(bounds.Height, 150, 20000)));
        }
    }

    private void Rebuild()
    {
        rebuilding = true;
        var focused = tools.FirstOrDefault(pair => pair.Value.ContainsFocus).Key;
        Host.SuspendLayout();
        try
        {
            CancelDrag();
            guide?.Dispose(); guide = null;
            indicator?.Dispose(); indicator = null;
            CloseFlyout();
            // Remove the real controls before disposing generated chrome and floating shells.
            foreach (var control in tools.Values.Append(document)) control.Parent?.Controls.Remove(control);
            rootView?.Dispose();
            foreach (var window in windows.Values.ToArray()) window.Dispose();
            windows.Clear();
            windowOrder.Clear();
            groups.Clear();
            RefreshStrips();
            rootView = BuildNode(layout.Root);
            surface.Controls.Add(rootView);
            rootView.Dock = DockStyle.Fill;
            foreach (var floating in layout.Floating) BuildWindow(floating);
        }
        finally
        {
            Host.ResumeLayout(true);
            rebuilding = false;
        }
        if (focused != null && tools[focused].Visible && tools[focused].FindForm() == owner) tools[focused].Focus();
    }

    private Control BuildNode(DockNode node)
    {
        if (node.IsDocument)
        {
            var host = new Panel { Dock = DockStyle.Fill };
            host.Controls.Add(document);
            document.Dock = DockStyle.Fill;
            groups[node.Id] = new(host, null);
            return host;
        }
        if (!node.IsSplit) return BuildGroup(node);
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill, Size = new Size(600, 400), Orientation = node.Axis == DockAxis.Columns ? Orientation.Vertical : Orientation.Horizontal,
            Panel1MinSize = 0, Panel2MinSize = 0, SplitterWidth = 5, TabStop = true, AccessibleName = "Workspace splitter"
        };
        split.Panel1.Controls.Add(BuildNode(node.First!));
        split.Panel2.Controls.Add(BuildNode(node.Second!));
        var applying = false;
        var userMoving = false;
        void Apply()
        {
            var length = (split.Orientation == Orientation.Vertical ? split.ClientSize.Width : split.ClientSize.Height) - split.SplitterWidth;
            if (length <= 1 || applying) return;
            applying = true;
            try
            {
                var ratio = layout.Find(node.Id)?.Ratio ?? node.Ratio;
                var distance = Math.Clamp((int)Math.Round(length * ratio), 0, length);
                if (split.SplitterDistance != distance) split.SplitterDistance = distance;
            }
            finally { applying = false; }
        }
        split.SizeChanged += (_, _) => Apply();
        split.HandleCreated += (_, _) => Apply();
        split.SplitterMoving += (_, _) => { if (!applying && !rebuilding && !shuttingDown) userMoving = true; };
        split.SplitterMoved += (_, _) =>
        {
            if (applying || rebuilding || shuttingDown || !userMoving) return;
            userMoving = false;
            var length = (split.Orientation == Orientation.Vertical ? split.ClientSize.Width : split.ClientSize.Height) - split.SplitterWidth;
            if (length > 1) { layout = layout.Resize(node.Id, (double)split.SplitterDistance / length); Apply(); }
        };
        Apply();
        return split;
    }

    private Control BuildGroup(DockNode node)
    {
        var host = new Panel { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle };
        var tabs = new TabControl { Dock = DockStyle.Fill, AccessibleName = "Workspace tool tabs", HotTrack = true };
        var title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Cursor = Cursors.SizeAll, Padding = new Padding(5, 0, 0, 0), Text = node.Selected };
        var header = MakeHeader(title, () => Active(tabs), () => node.Id, false);
        foreach (var name in node.Tabs)
        {
            var page = new TabPage(name) { Tag = name, Padding = Padding.Empty };
            page.Controls.Add(tools[name]);
            tools[name].Dock = DockStyle.Fill;
            tabs.TabPages.Add(page);
            if (name == node.Selected) tabs.SelectedTab = page;
        }
        if (node.Selected != null) tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().First(page => Equals(page.Tag, node.Selected));
        tabs.SelectedIndexChanged += (_, _) =>
        {
            if (Active(tabs) is not { } name) return;
            title.Text = name;
            if (!rebuilding && !shuttingDown) layout = layout.Select(node.Id, name);
        };
        AttachDrag(title, () => layout.Find(node.Id)?.Tabs ?? [], node.Id, () => Active(tabs));
        AttachDrag(tabs, () => TabAt(tabs, tabs.PointToClient(Cursor.Position)) is { } name ? [name] : [], node.Id, () => TabAt(tabs, tabs.PointToClient(Cursor.Position)));
        host.Controls.Add(tabs);
        host.Controls.Add(header);
        groups[node.Id] = new(host, tabs);
        return host;
    }

    private static string? Active(TabControl tabs) => tabs.SelectedTab?.Tag as string;
    private static string? TabAt(TabControl tabs, Point point)
    {
        for (var i = 0; i < tabs.TabCount; i++)
            if (tabs.GetTabRect(i).Contains(point)) return tabs.TabPages[i].Tag as string;
        return null;
    }

    private Panel MakeHeader(Label title, Func<string?> active, Func<string?> group, bool flyout)
    {
        var header = new Panel { Dock = DockStyle.Top, Height = Scale(28), BackColor = SystemColors.Control };
        Button ActionButton(string text, string accessibleName, Action action)
        {
            var button = new Button { Text = text, AccessibleName = accessibleName, Dock = DockStyle.Right, Width = Scale(30), FlatStyle = FlatStyle.System };
            button.Click += (_, _) => action();
            return button;
        }
        header.Controls.Add(title);
        header.Controls.Add(ActionButton("⋯", "Docking options", () => { if (active() is { } panel) ShowMenu(panel, group(), Cursor.Position); }));
        header.Controls.Add(ActionButton(flyout ? "⇥" : "⌖", flyout ? "Pin tool" : "Auto-hide tool", () =>
        {
            if (active() is not { } panel) return;
            Queue(() => Change(value => flyout ? value.Restore(panel) : value.Park(panel, PreferredEdge(panel), false)));
        }));
        header.Controls.Add(ActionButton("×", "Hide tool", () => { if (active() is { } panel) Queue(() => Change(value => value.Park(panel, PreferredEdge(panel), true))); }));
        return header;
    }

    private DockEdge PreferredEdge(string panel) => layout.PreferredEdge(panel);

    private void BuildWindow(DockFloat floating)
    {
        var window = new Form
        {
            Text = "GNOME-Designer — " + string.Join(" / ", floating.Root.Descendants().SelectMany(node => node.Tabs)),
            StartPosition = FormStartPosition.Manual, Bounds = SafeBounds(floating.Bounds), MinimumSize = new Size(200, 150),
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.SizableToolWindow,
            AutoScaleMode = AutoScaleMode.Dpi
        };
        window.Controls.Add(BuildNode(floating.Root));
        window.Activated += (_, _) => { windowOrder.Remove(floating.Id); windowOrder.Add(floating.Id); };
        window.FormClosing += (_, e) =>
        {
            if (rebuilding || shuttingDown || e.CloseReason == CloseReason.FormOwnerClosing || e.CloseReason == CloseReason.ApplicationExitCall || e.CloseReason == CloseReason.WindowsShutDown) return;
            e.Cancel = true;
            Queue(() => Change(value =>
            {
                var current = value.Floating.FirstOrDefault(item => item.Id == floating.Id);
                if (current == null) return value;
                foreach (var panel in current.Root.Descendants().SelectMany(node => node.Tabs).ToArray()) value = value.Restore(panel);
                return value;
            }));
        };
        windows.Add(floating.Id, window);
        windowOrder.Add(floating.Id);
        window.Show(owner);
        window.Bounds = SafeBounds(floating.Bounds);
    }

    private static Rectangle SafeBounds(DockBounds bounds)
    {
        var requested = new Rectangle(Math.Clamp(bounds.X, -100000, 100000), Math.Clamp(bounds.Y, -100000, 100000), Math.Clamp(bounds.Width, 200, 20000), Math.Clamp(bounds.Height, 150, 20000));
        var area = Screen.FromRectangle(requested).WorkingArea;
        var width = Math.Min(requested.Width, area.Width);
        var height = Math.Min(requested.Height, area.Height);
        return new Rectangle(Math.Clamp(requested.X, area.Left, area.Right - width), Math.Clamp(requested.Y, area.Top, area.Bottom - height), width, height);
    }

    private int Scale(int value) => Math.Max(1, value * owner.DeviceDpi / 96);

    public void Shutdown()
    {
        if (shuttingDown) return;
        shuttingDown = true;
        Application.RemoveMessageFilter(this);
        hoverTimer.Stop();
        hoverTimer.Dispose();
        CancelDrag();
        guide?.Dispose();
        indicator?.Dispose();
        CloseFlyout();
        // Unparent tools in owned windows so closing them cannot dispose live controls before main shutdown.
        foreach (var control in tools.Values)
        {
            control.Parent?.Controls.Remove(control);
            control.Dispose();
        }
        foreach (var window in windows.Values.ToArray()) window.Dispose();
        windows.Clear();
        groups.Clear();
    }
}
