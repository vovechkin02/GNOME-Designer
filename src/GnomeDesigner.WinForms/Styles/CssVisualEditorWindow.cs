using System.ComponentModel;
using System.Drawing.Design;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Opens a source-preserving structured editor for a single CSS declaration.</summary>
internal sealed class CssStructuredEditor(string property, Func<string, Task<RenderFrame>>? preview) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;
    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value) => Edit(property, value?.ToString() ?? "", preview);

    public static string Edit(string property, string original, Func<string, Task<RenderFrame>>? preview, IWin32Window? owner = null)
        => TryEdit(property, original, preview, owner) ?? original;

    public static string? TryEdit(string property, string original, Func<string, Task<RenderFrame>>? preview, IWin32Window? owner = null)
    {
        var model = VisualCssValue.Parse(property, original);
        if (model == null)
        {
            MessageBox.Show(owner, "This value uses syntax that the structured editor cannot round-trip safely. Edit the original value in the property grid or source editor.", property);
            return null;
        }
        using var window = new CssVisualEditorWindow(model, original, preview);
        return window.ShowDialog(owner) == DialogResult.OK ? window.Result : null;
    }
}

/// <summary>Structured CSS fields and an isolated native GTK sample. No source writes occur until Apply.</summary>
internal sealed class CssVisualEditorWindow : Form
{
    private readonly VisualCssValue model;
    private readonly string original;
    private readonly string canonical;
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false };
    private readonly TextBox heading = new() { Width = 230 };
    private readonly ComboBox gradientKind = new() { Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox generated = new() { Dock = DockStyle.Bottom, Height = 64, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly Label message = new() { Dock = DockStyle.Bottom, Height = 42 };
    private readonly PreviewCanvas canvas = new() { Dock = DockStyle.Fill, ReadOnlySelection = true, EmptyMessage = "Native sample\nChoose Preview to render the staged value." };
    private readonly Func<string, Task<RenderFrame>>? preview;
    private GradientStopStrip? gradientStrip;
    private bool updating;
    public string Result { get; private set; }

    public CssVisualEditorWindow(VisualCssValue model, string original, Func<string, Task<RenderFrame>>? preview)
    {
        this.model = model;
        this.original = Result = original;
        this.preview = preview;
        canonical = model.Serialize();
        Text = "Visual CSS — " + model.Property;
        Width = 940; Height = 590; MinimumSize = new Size(700, 420); StartPosition = FormStartPosition.CenterParent;
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 76, AutoScroll = true, Padding = new Padding(4) };
        void Tool(string text, Action action)
        {
            var button = new Button { Text = text, AutoSize = true, Height = 28 };
            button.Click += (_, _) => action(); tools.Controls.Add(button);
        }
        if (model.Mode == "gradient")
        {
            gradientKind.Items.AddRange(["linear-gradient", "radial-gradient", "repeating-linear-gradient", "repeating-radial-gradient"]);
            gradientKind.SelectedItem = model.GradientKind;
            heading.Text = model.Heading;
            heading.PlaceholderText = "Angle or radial shape / position";
            tools.Controls.Add(gradientKind); tools.Controls.Add(heading);
            gradientKind.SelectedIndexChanged += (_, _) => UpdateValue(); heading.TextChanged += (_, _) => UpdateValue();
        }
        if (model.Repeatable)
        {
            Tool("Add row", () => { if (grid.Rows.Count < 128) { grid.Rows.Add(model.NewRow().Cast<object>().ToArray()); UpdateValue(); } });
            Tool("Remove row", () => { if (grid.CurrentCell is { } cell) { grid.Rows.RemoveAt(cell.RowIndex); UpdateValue(); } });
            Tool("Move up", () => Move(-1)); Tool("Move down", () => Move(1));
        }
        Tool("Edit selected field…", EditField);
        var render = new Button { Text = "Native preview", AutoSize = true, Enabled = preview != null };
        tools.Controls.Add(render);
        render.Click += async (_, _) => await RenderAsync(render);
        foreach (var field in model.Fields)
        {
            DataGridViewColumn column = field.Kind == "choice" && field.Choices is { Length: > 0 }
                ? new DataGridViewComboBoxColumn { DataSource = field.Choices, FlatStyle = FlatStyle.Flat }
                : new DataGridViewTextBoxColumn();
            column.HeaderText = field.Name;
            column.ReadOnly = field.Kind == "label";
            grid.Columns.Add(column);
        }
        foreach (var row in model.Rows) grid.Rows.Add(row.Cast<object>().ToArray());
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewComboBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.CellValueChanged += (_, _) => UpdateValue();
        grid.DataError += (_, e) => { e.ThrowException = false; message.Text = "Select a supported value."; };
        grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && model.Fields[e.ColumnIndex].Kind == "color" && ThemeColor.TryParse(Convert.ToString(e.Value) ?? "", out var color) && color.Alpha == 255)
            {
                e.CellStyle.BackColor = Color.FromArgb(color.Red, color.Green, color.Blue);
                e.CellStyle.ForeColor = color.Red * 0.299 + color.Green * 0.587 + color.Blue * 0.114 > 140 ? Color.Black : Color.White;
            }
        };
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(910, 360), SplitterDistance = 560, Panel1MinSize = 300, Panel2MinSize = 140 };
        split.Panel1.Controls.Add(grid); split.Panel2.Controls.Add(canvas);
        if (model.Mode == "gradient")
        {
            gradientStrip = new GradientStopStrip();
            gradientStrip.StopSelected += i => { if (i < grid.Rows.Count) grid.CurrentCell = grid.Rows[i].Cells[1]; };
            gradientStrip.PositionEdited += (i, value) => { if (i < grid.Rows.Count) { grid.Rows[i].Cells[1].Value = value; UpdateValue(); } };
            split.Panel1.Controls.Add(gradientStrip);
        }
        var buttons = EditorButtons.Create(this, out var apply);
        apply.Click += (_, _) =>
        {
            if (!UpdateValue(true)) return;
            // Preserve the exact lexical source if no semantic fields changed.
            Result = generated.Text == canonical && original is not "none" and not "" ? original : generated.Text;
            if (original == "none" && model.Mode != "gradient" && generated.Text == canonical) Result = original;
            DialogResult = DialogResult.OK;
        };
        Controls.Add(split); Controls.Add(tools); Controls.Add(generated); Controls.Add(message); Controls.Add(buttons);
        UpdateValue();
    }

    private void Move(int delta)
    {
        grid.EndEdit();
        if (grid.CurrentCell is not { } cell) return;
        var index = cell.RowIndex; var next = index + delta;
        if (next < 0 || next >= grid.Rows.Count) return;
        updating = true;
        try
        {
            var values = grid.Rows[index].Cells.Cast<DataGridViewCell>().Select(c => c.Value).ToArray();
            grid.Rows.RemoveAt(index); grid.Rows.Insert(next, values);
            grid.CurrentCell = grid.Rows[next].Cells[0];
        }
        finally { updating = false; }
        UpdateValue();
    }

    private bool UpdateValue(bool commit = false)
    {
        if (updating) return false;
        updating = true;
        try
        {
            if (commit && !grid.EndEdit()) return false;
            model.Rows.Clear();
            foreach (DataGridViewRow row in grid.Rows) model.Rows.Add(row.Cells.Cast<DataGridViewCell>().Select(cell => Convert.ToString(cell.Value) ?? "").ToArray());
            if (model.Mode == "gradient") { model.GradientKind = Convert.ToString(gradientKind.SelectedItem) ?? ""; model.Heading = heading.Text; }
            generated.Text = model.Serialize();
            gradientStrip?.UpdateRows(model.Rows);
            message.Text = preview == null ? "Structured source preview. Use the corresponding native Shell/SCSS workflow to validate." : "Staged value. Native sample is refreshed explicitly; Apply updates the selected declaration.";
            return true;
        }
        catch (ArgumentException error) { generated.Clear(); gradientStrip?.UpdateRows([]); message.Text = error.Message; return false; }
        finally { updating = false; }
    }

    private void EditField()
    {
        grid.EndEdit();
        if (grid.CurrentCell is not { } cell || cell.ReadOnly) return;
        var field = model.Fields[cell.ColumnIndex]; var text = Convert.ToString(cell.Value) ?? "";
        if (field.Kind == "color")
        {
            var next = CssColorValueDialog.Pick(this, text);
            if (next != null) cell.Value = next;
        }
        else if (field.Kind == "font")
        {
            using var picker = new FontDialog { FontMustExist = true };
            if (picker.ShowDialog(this) == DialogResult.OK) cell.Value = "\"" + picker.Font.FontFamily.Name + "\"";
        }
        else if (field.Kind is "length" or "length-optional" or "time" or "duration" or "delay" or "number" or "iteration")
        {
            var next = CssNumericFieldDialog.Pick(this, field, text);
            if (next != null) cell.Value = next;
        }
        else if (field.Kind == "timing")
        {
            var next = TimingCurveDialog.Pick(this, text);
            if (next != null) cell.Value = next;
        }
        else grid.BeginEdit(true);
        UpdateValue();
    }

    private async Task RenderAsync(Button render)
    {
        if (preview == null || !UpdateValue(true)) return;
        var value = generated.Text;
        render.Enabled = false; message.Text = "Rendering isolated native GTK sample…";
        try
        {
            var frame = await preview(value);
            if (IsDisposed) return;
            if (value != generated.Text) { message.Text = "Fields changed while rendering; request a new sample."; return; }
            canvas.SetFrame(frame);
            message.Text = frame.Warnings.Length == 0 ? "Native GTK sample (not the selected application's cascade)." : string.Join(" | ", frame.Warnings);
        }
        catch (Exception error) { if (!IsDisposed) { canvas.SetFrame(null); message.Text = error.Message; } }
        finally { if (!IsDisposed) render.Enabled = true; }
    }
}
