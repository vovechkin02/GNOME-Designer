using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Edits a staged copy of a repository's ordered theme package configuration.</summary>
internal sealed class ThemeProjectWindow : Form
{
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false };
    private readonly CheckBox enabled = new() { Text = "Use explicit theme package entries", AutoSize = true };
    private readonly ComboBox gtk3 = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly ComboBox gtk4 = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly string root;
    private readonly ComboBox packages = new() { Width = 210, DropDownStyle = ComboBoxStyle.DropDownList };
    public ThemeProject? Result { get; private set; }

    public ThemeProjectWindow(string root, ThemeProject profile, ThemeSheet[] discovered, string[] themes3, string[] themes4)
    {
        this.root = root;
        Text = "Theme project — " + Path.GetFileName(root); Width = 1050; Height = 620; StartPosition = FormStartPosition.CenterParent;
        enabled.Checked = profile.Enabled || profile.Sheets.Length == 0;
        gtk3.Items.AddRange(themes3); gtk4.Items.AddRange(themes4); gtk3.Text = profile.Gtk3Theme; gtk4.Text = profile.Gtk4Theme;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Repository stylesheet", FillWeight = 220, ReadOnly = true });
        foreach (var (title, values) in new[] { ("Engine", Enum.GetNames<ThemeEngine>()), ("Variant", Enum.GetNames<ThemeVariant>()), ("Mode", Enum.GetNames<ThemeEntryMode>()) })
        {
            var column = new DataGridViewComboBoxColumn { HeaderText = title }; column.Items.AddRange(values); grid.Columns.Add(column);
        }
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Priority", FillWeight = 55 });
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        var candidates = ThemeProject.Packages(root, discovered);
        packages.Items.AddRange(candidates.Select(p => p.Name + " — " + p.Path).ToArray());
        if (candidates.Length > 0) packages.SelectedIndex = 0;
        var configured = profile.Sheets.Select(s => s.Path).ToHashSet(SourcePaths.Comparer);
        foreach (var sheet in profile.Sheets.Concat(discovered.Where(s => !configured.Contains(s.Path)).Select(s => profile.Sheets.Length == 0 && candidates.Length == 1 ? s : s with { Mode = ThemeEntryMode.Reference }))) Add(sheet);
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false };
        header.Controls.AddRange([enabled, new Label { Text = "Installed GTK3", AutoSize = true }, gtk3, new Label { Text = "Installed GTK4", AutoSize = true }, gtk4]);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44 };
        void Button(string label, Action action)
        {
            var button = new Button { Text = label, AutoSize = true }; button.Click += (_, _) => { try { action(); } catch (Exception error) { MessageBox.Show(this, error.Message, Text); } }; actions.Controls.Add(button);
        }
        actions.Controls.Add(packages);
        Button("Use package", () =>
        {
            if (packages.SelectedIndex < 0) return;
            var paths = candidates[packages.SelectedIndex].Sheets.ToDictionary(s => s.Path, SourcePaths.Comparer);
            grid.EndEdit();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (paths.TryGetValue((string)row.Cells[0].Value, out var entry))
                {
                    row.Cells[3].Value = entry.Mode.ToString(); row.Cells[4].Value = entry.Priority;
                }
                else row.Cells[3].Value = ThemeEntryMode.Reference.ToString();
            }
        });
        Button("Earlier", () => Move(-1)); Button("Later", () => Move(1));
        Button("Validate", () => { var errors = Read().Validate(root); MessageBox.Show(this, errors.Length == 0 ? "Package paths and entry configuration are valid. Native parsing occurs during preview." : string.Join(Environment.NewLine, errors), Text); });
        Button("OK", () => { var result = Read(); var errors = result.Validate(root); if (errors.Length > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors)); Result = result; DialogResult = DialogResult.OK; Close(); });
        Button("Cancel", () => { DialogResult = DialogResult.Cancel; Close(); });
        Controls.Add(grid); Controls.Add(actions); Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 56, Text = "Reference = assignment only; Overlay = provider; NativeBase = GTK theme entry (one per toolkit/variant). Blank installed name uses the renderer default. Shell/GDM assignments identify source files; use their dedicated preview workspaces. Suggested entries must be reviewed before activation." }); Controls.Add(header);
    }

    private void Add(ThemeSheet sheet) => grid.Rows.Add(sheet.Path, sheet.Engine.ToString(), sheet.Variant.ToString(), sheet.Mode.ToString(), sheet.Priority);
    private void Move(int offset)
    {
        grid.EndEdit(); if (grid.SelectedRows.Count == 0) return;
        var row = grid.SelectedRows[0]; var target = row.Index + offset;
        if (target < 0 || target >= grid.Rows.Count) return;
        var values = row.Cells.Cast<DataGridViewCell>().Select(c => c.Value).ToArray();
        grid.Rows.Remove(row); grid.Rows.Insert(target, values); grid.ClearSelection(); grid.Rows[target].Selected = true;
    }
    private ThemeProject Read()
    {
        grid.EndEdit();
        return new ThemeProject { Enabled = enabled.Checked, Gtk3Theme = gtk3.Text.Trim(), Gtk4Theme = gtk4.Text.Trim(), Sheets = grid.Rows.Cast<DataGridViewRow>().Select(row => new ThemeSheet(
            (string)row.Cells[0].Value, Enum.Parse<ThemeEngine>((string)row.Cells[1].Value), Enum.Parse<ThemeVariant>((string)row.Cells[2].Value), Enum.Parse<ThemeEntryMode>((string)row.Cells[3].Value), int.Parse(row.Cells[4].Value.ToString()!))).ToArray() };
    }
}
