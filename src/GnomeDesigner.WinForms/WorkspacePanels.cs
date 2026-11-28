namespace GnomeDesigner.WinForms;

/// <summary>Hosts panel groups in interchangeable dock slots or owned floating windows.</summary>
internal sealed class WorkspacePanels(Form owner)
{
    private const string DragFormat = "GNOME-Designer.WorkspacePanel";
    private sealed record PanelEntry(Control Control, Panel Host);
    private sealed record Slot(Control Parent, int Index);
    private readonly Dictionary<string, PanelEntry> panels = new();
    private readonly Dictionary<string, Slot> slots = new();
    private readonly Dictionary<string, string> locations = new();
    private readonly Dictionary<string, Form> windows = new();
    public IEnumerable<string> Names => panels.Keys;

    public void Register(string name, Control control)
    {
        var parent = control.Parent!;
        var index = parent.Controls.GetChildIndex(control);
        var host = new Panel { Dock = DockStyle.Fill };
        var header = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = SystemColors.Control };
        var title = new Label { Text = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.SizeAll, AutoEllipsis = true };
        var floatButton = new Button { Text = "↗", Dock = DockStyle.Right, Width = 30, AccessibleName = "Float or dock " + name };
        var origin = Point.Empty;
        title.MouseDown += (_, e) => origin = e.Location;
        title.MouseMove += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || Math.Abs(e.X - origin.X) < 5 && Math.Abs(e.Y - origin.Y) < 5) return;
            var data = new DataObject(); data.SetData(DragFormat, name);
            title.DoDragDrop(data, DragDropEffects.Move);
        };
        title.DoubleClick += (_, _) => Toggle(name);
        floatButton.Click += (_, _) => Toggle(name);
        foreach (var target in new Control[] { header, title })
        {
            target.AllowDrop = true;
            target.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DragFormat) == true ? DragDropEffects.Move : DragDropEffects.None;
            target.DragDrop += (_, e) =>
            {
                if (e.Data?.GetData(DragFormat) is string dragged && panels.ContainsKey(dragged)) Swap(dragged, name);
            };
        }
        header.Controls.Add(title); header.Controls.Add(floatButton);
        parent.Controls.Remove(control);
        host.Controls.Add(control); host.Controls.Add(header);
        panels.Add(name, new(control, host));
        slots.Add(name, new(parent, index));
        locations.Add(name, name);
        Attach(name);
    }

    private void Attach(string name)
    {
        var slot = slots[locations[name]];
        var host = panels[name].Host;
        slot.Parent.Controls.Add(host);
        slot.Parent.Controls.SetChildIndex(host, Math.Min(slot.Index, slot.Parent.Controls.Count - 1));
    }

    private void Swap(string first, string second)
    {
        if (first == second) return;
        if (windows.TryGetValue(first, out var a)) a.Close();
        if (windows.TryGetValue(second, out var b)) b.Close();
        var firstHost = panels[first].Host; var secondHost = panels[second].Host;
        firstHost.Parent?.Controls.Remove(firstHost); secondHost.Parent?.Controls.Remove(secondHost);
        (locations[first], locations[second]) = (locations[second], locations[first]);
        Attach(first); Attach(second);
    }

    public void Toggle(string name, int[]? bounds = null)
    {
        if (windows.TryGetValue(name, out var existing)) { existing.Close(); return; }
        var entry = panels[name];
        var form = new Form { Text = name, Size = new Size(400, 500), StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false };
        if (bounds is { Length: 4 } && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(bounds[0], bounds[1], bounds[2], bounds[3]))))
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Bounds = new Rectangle(bounds[0], bounds[1], Math.Max(200, bounds[2]), Math.Max(150, bounds[3]));
        }
        form.Controls.Add(entry.Host);
        form.FormClosing += (_, _) =>
        {
            form.Controls.Remove(entry.Host);
            Attach(name);
            windows.Remove(name);
        };
        windows.Add(name, form);
        form.Show(owner);
    }

    public Dictionary<string, int[]> Snapshot() => windows.ToDictionary(p => p.Key, p => new[] { p.Value.Left, p.Value.Top, p.Value.Width, p.Value.Height });
    public Dictionary<string, string> SnapshotLocations() => new(locations);

    public void RestoreLocations(IReadOnlyDictionary<string, string> saved)
    {
        if (saved.Count != panels.Count || saved.Keys.Any(k => !panels.ContainsKey(k)) || saved.Values.Any(v => !slots.ContainsKey(v)) || saved.Values.Distinct().Count() != slots.Count) return;
        RestoreDocked();
        foreach (var (name, entry) in panels) entry.Host.Parent?.Controls.Remove(entry.Host);
        foreach (var (name, slot) in saved) locations[name] = slot;
        foreach (var name in panels.Keys) Attach(name);
    }

    public void Reset()
    {
        RestoreLocations(panels.Keys.ToDictionary(name => name, name => name));
    }

    public void RestoreDocked()
    {
        foreach (var window in windows.Values.ToArray()) window.Close();
    }
}
