using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Edits a copy of a design policy; cancel never mutates the active configuration.</summary>
internal sealed class DesignPolicyWindow : Form
{
    private readonly DesignRules policy;
    private readonly PropertyGrid properties = new() { Dock = DockStyle.Fill };
    private readonly DataGridView severities = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    private readonly DataGridView exceptions = new() { Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    public DesignRules Policy => policy;
    public bool UseProject { get; private set; }

    public DesignPolicyWindow(DesignRules current, bool projectAvailable)
    {
        policy = current.Copy();
        Text = "Majoris design system policy"; Width = 900; Height = 600; StartPosition = FormStartPosition.CenterParent;
        properties.SelectedObject = policy;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        void Page(string title, Control content) { var page = new TabPage(title); page.Controls.Add(content); tabs.TabPages.Add(page); }
        Page("Design tokens and geometry", properties);
        severities.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rule", HeaderText = "Rule", ReadOnly = true, FillWeight = 40 });
        severities.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Description", ReadOnly = true, FillWeight = 100 });
        severities.Columns.Add(new DataGridViewComboBoxColumn { Name = "Severity", HeaderText = "Severity", DataSource = Enum.GetValues<DesignSeverity>(), FillWeight = 50 });
        foreach (var (id, name) in DesignAudit.RuleNames) severities.Rows.Add(id, name, policy.Severity(id));
        Page("Rule severities", severities);
        exceptions.Columns.Add(new DataGridViewComboBoxColumn { Name = "Rule", HeaderText = "Rule", DataSource = DesignAudit.RuleNames.Keys.ToArray(), FillWeight = 70 });
        exceptions.Columns.Add("Path", "Path wildcard (relative)"); exceptions.Columns.Add("Target", "Target wildcard"); exceptions.Columns.Add("Reason", "Required reason");
        foreach (var e in policy.Exceptions) exceptions.Rows.Add(e.Rule, e.Path, e.Target, e.Reason);
        var exceptionPanel = new Panel { Dock = DockStyle.Fill };
        exceptionPanel.Controls.Add(exceptions);
        exceptionPanel.Controls.Add(new Label { Dock = DockStyle.Top, Height = 46, Text = "Add exceptions for a specific rule. * matches any text; ? matches one character. Use repository-relative paths and the target shown in the audit. Suppressed findings remain available for review." });
        Page("Exceptions", exceptionPanel);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(5) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var ok = new Button { Text = "Apply policy", AutoSize = true };
        var local = new CheckBox { Text = "Save as repository policy (unchecked: workspace default)", Checked = projectAvailable, Enabled = projectAvailable, AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
        ok.Click += (_, _) =>
        {
            try
            {
                ValidateChildren(); severities.EndEdit(); exceptions.EndEdit();
                policy.Severities = severities.Rows.Cast<DataGridViewRow>().ToDictionary(row => (string)row.Cells[0].Value!, row => (DesignSeverity)row.Cells[2].Value!);
                policy.Exceptions = exceptions.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow).Select(r => new DesignException { Rule = Convert.ToString(r.Cells[0].Value) ?? "", Path = Convert.ToString(r.Cells[1].Value) ?? "", Target = Convert.ToString(r.Cells[2].Value) ?? "", Reason = Convert.ToString(r.Cells[3].Value) ?? "" }).ToList();
                policy.Validate(); UseProject = local.Checked; DialogResult = DialogResult.OK; Close();
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        bar.Controls.AddRange([cancel, ok, local]); Controls.Add(tabs); Controls.Add(bar); AcceptButton = ok; CancelButton = cancel;
    }
}
