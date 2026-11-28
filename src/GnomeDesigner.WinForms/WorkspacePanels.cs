namespace GnomeDesigner.WinForms;

/// <summary>Moves existing workspace controls between docked and owned floating windows.</summary>
internal sealed class WorkspacePanels(Form owner)
{
    private sealed record PanelEntry(Control Control, Control Parent, int Index);
    private readonly Dictionary<string, PanelEntry> panels = new();
    private readonly Dictionary<string, Form> windows = new();
    public IEnumerable<string> Names => panels.Keys;

    public void Register(string name, Control control)
        => panels.Add(name, new(control, control.Parent!, control.Parent!.Controls.GetChildIndex(control)));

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
        form.Controls.Add(entry.Control);
        form.FormClosing += (_, _) =>
        {
            form.Controls.Remove(entry.Control);
            entry.Parent.Controls.Add(entry.Control);
            entry.Parent.Controls.SetChildIndex(entry.Control, Math.Min(entry.Index, entry.Parent.Controls.Count - 1));
            windows.Remove(name);
        };
        windows.Add(name, form);
        form.Show(owner);
    }

    public Dictionary<string, int[]> Snapshot() => windows.ToDictionary(p => p.Key, p => new[] { p.Value.Left, p.Value.Top, p.Value.Width, p.Value.Height });
    public void RestoreDocked() { foreach (var window in windows.Values.ToArray()) window.Close(); }
}
