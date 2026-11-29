using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Review and filter design findings; selected literal corrections are staged, never saved here.</summary>
internal sealed class DesignAuditWindow : Form
{
    private readonly DesignAuditScope scope;
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    private readonly TextBox detail = new() { Dock = DockStyle.Bottom, Height = 145, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly HashSet<DesignFinding> selected = [];
    private readonly CheckBox suppressed = new() { Text = "Show suppressed / off", AutoSize = true };
    private readonly ComboBox ruleFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 195 };
    private readonly ComboBox severityFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    private readonly TextBox search = new() { Width = 210, PlaceholderText = "Search path, target or message" };
    private readonly Label summary = new() { AutoSize = true };
    private bool updating;
    public ThemeTokenChange[] Changes { get; private set; } = [];
    public DesignFinding? Navigate { get; private set; }

    public DesignAuditWindow(DesignAuditScope scope)
    {
        this.scope = scope;
        Text = "Majoris design audit — " + scope.Documents.Count + " documents"; Width = 1180; Height = 700; StartPosition = FormStartPosition.CenterParent;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Fix", HeaderText = "Fix", FillWeight = 30 });
        foreach (var (name, width) in new[] { ("Severity", 55), ("Rule", 75), ("Path", 160), ("Target", 135), ("Finding", 240), ("Evidence", 85) })
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = name, ReadOnly = true, FillWeight = width });
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.CellValueChanged += (_, e) => { if (updating || e.RowIndex < 0 || e.ColumnIndex != 0 || grid.Rows[e.RowIndex].Tag is not DesignFinding f || !f.CanFix) return; if (grid.Rows[e.RowIndex].Cells[0].Value is true) selected.Add(f); else selected.Remove(f); UpdateSummary(); };
        grid.SelectionChanged += (_, _) => ShowDetail();
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4), WrapContents = false };
        ruleFilter.Items.Add("All rules"); ruleFilter.Items.AddRange(DesignAudit.RuleNames.Keys.Cast<object>().ToArray()); ruleFilter.SelectedIndex = 0;
        severityFilter.Items.AddRange(["All", "Info", "Warning", "Error", "Off"]); severityFilter.SelectedIndex = 0;
        filters.Controls.AddRange([search, ruleFilter, severityFilter, suppressed, summary]);
        search.TextChanged += (_, _) => Populate(); ruleFilter.SelectedIndexChanged += (_, _) => Populate(); severityFilter.SelectedIndexChanged += (_, _) => Populate(); suppressed.CheckedChanged += (_, _) => Populate();
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(4), WrapContents = false };
        void Button(string text, Action action) { var b = new Button { Text = text, AutoSize = true }; b.Click += (_, _) => { try { action(); } catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); } }; bar.Controls.Add(b); }
        Button("Select visible fixes", () => { foreach (DataGridViewRow row in grid.Rows) if (row.Tag is DesignFinding f && f.CanFix) selected.Add(f); Populate(); });
        Button("Clear selection", () => { selected.Clear(); Populate(); });
        Button("Review changes", Review);
        Button("Apply selected fixes", Apply);
        Button("Go to source", () => { if (grid.CurrentRow?.Tag is DesignFinding f && scope.Documents.ContainsKey(f.Path)) { Navigate = f; DialogResult = DialogResult.OK; Close(); } });
        Button("Export JSON", Export);
        Button("Close", () => Close());
        Controls.Add(grid); Controls.Add(detail); Controls.Add(filters); Controls.Add(bar);
        Populate();
    }

    private string Relative(string path) => scope.Root != null && Path.IsPathRooted(path) ? Path.GetRelativePath(scope.Root, path) : path;
    private void Populate()
    {
        updating = true;
        try
        {
            grid.Rows.Clear();
            foreach (var f in scope.Findings)
            {
                if (!suppressed.Checked && f.Suppressed || ruleFilter.SelectedIndex > 0 && f.Rule != ruleFilter.Text || severityFilter.SelectedIndex > 0 && f.Severity.ToString() != severityFilter.Text) continue;
                if (search.Text.Length > 0 && !(f.Path + " " + f.Target + " " + f.Message).Contains(search.Text, StringComparison.OrdinalIgnoreCase)) continue;
                var i = grid.Rows.Add(selected.Contains(f), f.Suppressed ? f.Severity + " (suppressed)" : f.Severity.ToString(), f.Rule, Relative(f.Path), f.Target, f.Message, f.Evidence);
                var row = grid.Rows[i]; row.Tag = f; row.Cells[0].ReadOnly = !f.CanFix;
                if (!f.CanFix) row.Cells[0].Style.BackColor = SystemColors.Control;
                if (f.Suppressed) row.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
        }
        finally { updating = false; }
        UpdateSummary(); ShowDetail();
    }
    private void UpdateSummary() => summary.Text = $"{scope.Findings.Count(f => !f.Suppressed && f.Severity == DesignSeverity.Error)} errors; {scope.Findings.Count(f => !f.Suppressed && f.Severity == DesignSeverity.Warning)} warnings; {selected.Count} fixes selected";
    private void ShowDetail()
    {
        if (grid.CurrentRow?.Tag is not DesignFinding f) { detail.Text = ""; return; }
        var line = f.Offset >= 0 && scope.Snapshots.TryGetValue(f.Path, out var text) && f.Offset <= text.Length ? 1 + text[..f.Offset].Count(c => c == '\n') : 0;
        detail.Text = $"{f.Path}{(line > 0 ? ":" + line : "")}\r\n{f.Target}\r\n{f.Message}\r\n{(f.Exception == null ? "" : "Exception: " + f.Exception + "\r\n")}{(f.CanFix ? "Literal correction: " + f.Original + " → " + f.Replacement : "Review only; no automatic edit.")}";
    }
    private void Review()
    {
        var changes = scope.Plan(selected); scope.Preflight(changes);
        using var window = new Form { Text = "Review staged design changes (not saved)", Width = 960, Height = 620, StartPosition = FormStartPosition.CenterParent };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        foreach (var change in changes)
        {
            var page = new TabPage(Relative(change.Path));
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            TextBox Box(string value) => new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Text = value };
            split.Panel1.Controls.Add(Box(change.Before)); split.Panel2.Controls.Add(Box(change.After)); page.Controls.Add(split); tabs.TabPages.Add(page);
        }
        window.Controls.Add(tabs); window.ShowDialog(this);
    }
    private void Apply()
    {
        grid.EndEdit(); var changes = scope.Plan(selected); scope.Preflight(changes);
        if (changes.Length == 0) return;
        if (MessageBox.Show(this, $"Apply {selected.Count} reviewed literal corrections to {changes.Length} documents? Changes are opened as unsaved edits. Each document has one undo step. No files are written until you save them.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Changes = changes; DialogResult = DialogResult.OK; Close();
    }
    private void Export()
    {
        using var dialog = new SaveFileDialog { Filter = "JSON report|*.json", FileName = "majoris-design-audit.json" };
        if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(new { scope.Root, documentCount = scope.Documents.Count, findings = scope.Findings }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
