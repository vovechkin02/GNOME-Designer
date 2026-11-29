using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Staged keyframe editing and native paused-timeline preview.</summary>
internal sealed class CssAnimationWindow : Form
{
    private readonly SourceDocument staging;
    private readonly CssAnimationEditor animation;
    private readonly ComboBox blocks = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ListBox frames = new() { Dock = DockStyle.Left, Width = 155 };
    private readonly DataGridView declarations = new() { Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AllowUserToAddRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false };
    private readonly TrackBar timeline = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 280, Height = 45 };
    private readonly NumericUpDown duration = new() { Minimum = 1, Maximum = 60000, Value = 256, Width = 90 };
    private readonly Label position = new() { AutoSize = true };
    private readonly Label message = new() { Dock = DockStyle.Bottom, Height = 42 };
    private readonly PreviewCanvas canvas = new() { Dock = DockStyle.Fill, ReadOnlySelection = true, EmptyMessage = "Native animation sample\nScrub the timeline and render." };
    private readonly Func<string, Task<RenderFrame>>? preview;
    private readonly CssEngine engine;
    public string Result => staging.Text;

    public CssAnimationWindow(SourceDocument document, CssEngine engine, Func<string, Task<RenderFrame>>? preview)
    {
        this.engine = engine; this.preview = preview;
        staging = new SourceDocument(document.Path, document.Text);
        animation = new CssAnimationEditor(staging);
        Text = "CSS keyframes and timeline"; Width = 1050; Height = 660; MinimumSize = new Size(770, 480); StartPosition = FormStartPosition.CenterParent;
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 72, Padding = new Padding(4), AutoScroll = true };
        tools.Controls.Add(blocks);
        void Tool(string name, Action action)
        {
            var button = new Button { Text = name, AutoSize = true }; button.Click += (_, _) => Guard(action); tools.Controls.Add(button);
        }
        Tool("New animation", () => { if (Prompt("Animation name", "majoris-fade") is { } name) { animation.Add(name); Reload(name); } });
        Tool("Add frame", () => { var name = SelectedName(); animation.AddFrame(name, timeline.Value); Reload(name); });
        Tool("Remove frame", () => { var name = SelectedName(); if (frames.SelectedIndex >= 0 && MessageBox.Show(this, "Remove this complete keyframe?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) { animation.RemoveFrame(name, frames.SelectedIndex); Reload(name); } });
        Tool("Edit declaration", () => EditDeclaration(false)); Tool("Add declaration", () => EditDeclaration(true));
        Tool("Undo", () => { staging.Undo(); Reload(blocks.Text); }); Tool("Redo", () => { staging.Redo(); Reload(blocks.Text); });
        declarations.Columns.Add("property", "Property"); declarations.Columns.Add("value", "Value");
        declarations.CellDoubleClick += (_, _) => Guard(() => EditDeclaration(false));
        blocks.SelectedIndexChanged += (_, _) => RefreshFrames(); frames.SelectedIndexChanged += (_, _) => RefreshDeclarations();
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1000, 430), SplitterDistance = 600, Panel1MinSize = 360, Panel2MinSize = 160 };
        split.Panel1.Controls.Add(declarations); split.Panel1.Controls.Add(frames); split.Panel2.Controls.Add(canvas);
        var scrub = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(4) };
        var render = new Button { Text = "Render time", AutoSize = true, Enabled = preview != null };
        scrub.Controls.Add(timeline); scrub.Controls.Add(position); scrub.Controls.Add(new Label { Text = "Duration (ms)", AutoSize = true }); scrub.Controls.Add(duration); scrub.Controls.Add(render);
        timeline.ValueChanged += (_, _) => UpdatePosition(); duration.ValueChanged += (_, _) => UpdatePosition();
        render.Click += async (_, _) =>
        {
            if (preview == null) return;
            render.Enabled = false;
            try
            {
                var name = SelectedName(); var source = staging.Text; var percent = timeline.Value; var ms = (int)duration.Value;
                var frame = await preview(animation.Sample(name, percent, ms));
                if (!IsDisposed && staging.Text == source && blocks.Text == name && timeline.Value == percent && duration.Value == ms)
                { canvas.SetFrame(frame); message.Text = frame.Warnings.Length == 0 ? "Paused native animation sample. Other widget/theme states may differ." : string.Join(" | ", frame.Warnings); }
            }
            catch (Exception error) { if (!IsDisposed) message.Text = error.Message; }
            finally { if (!IsDisposed) render.Enabled = true; }
        };
        var buttons = EditorButtons.Create(this, out var apply); apply.Click += (_, _) => DialogResult = DialogResult.OK;
        Controls.Add(split); Controls.Add(tools); Controls.Add(scrub); Controls.Add(message); Controls.Add(buttons);
        Reload(null); UpdatePosition();
    }

    private void Guard(Action action)
    {
        try { action(); } catch (Exception error) { message.Text = error.Message; }
    }
    private string SelectedName() => blocks.SelectedItem as string ?? throw new InvalidOperationException("Select an animation first.");
    private CssKeyframes? SelectedBlock() => animation.Blocks.FirstOrDefault(b => b.Name == blocks.Text && animation.Blocks.Count(other => other.Name == b.Name) == 1);
    private void Reload(string? name)
    {
        blocks.Items.Clear(); blocks.Items.AddRange(animation.Blocks.Select(b => b.Name).Distinct().Cast<object>().ToArray());
        if (name != null && blocks.Items.Contains(name)) blocks.SelectedItem = name;
        else if (blocks.Items.Count > 0) blocks.SelectedIndex = 0;
        RefreshFrames(); canvas.SetFrame(null);
    }
    private void RefreshFrames()
    {
        frames.Items.Clear();
        if (SelectedBlock() is { } block) frames.Items.AddRange(block.Frames.Select(f => f.Selector).Cast<object>().ToArray());
        if (frames.Items.Count > 0) frames.SelectedIndex = 0;
        RefreshDeclarations();
    }
    private void RefreshDeclarations()
    {
        declarations.Rows.Clear();
        if (SelectedBlock() is not { } block || frames.SelectedIndex < 0 || frames.SelectedIndex >= block.Frames.Count) return;
        var frame = block.Frames[frames.SelectedIndex];
        foreach (var declaration in frame.Declarations) declarations.Rows.Add(declaration.Name, declaration.Value);
        if (CssAnimationEditor.Positions(frame.Selector) is { Length: > 0 } positions) timeline.Value = (int)Math.Round(positions[0]);
    }
    private void UpdatePosition()
    {
        position.Text = $"{timeline.Value}% · {duration.Value * timeline.Value / 100:0.#} ms";
        canvas.SetFrame(null);
    }
    private void EditDeclaration(bool add)
    {
        var name = SelectedName(); var index = frames.SelectedIndex;
        if (index < 0 || SelectedBlock() is not { } block) return;
        string? property;
        if (add) property = Prompt("Property", "opacity", VisualCatalog.For(engine).Select(p => p.Name).ToArray());
        else property = declarations.CurrentRow?.Cells[0].Value as string;
        if (string.IsNullOrWhiteSpace(property)) return;
        var before = block.Frames[index].Declarations.LastOrDefault(d => d.Name == property)?.Value ?? VisualCssValue.DefaultValue(property);
        string? value = VisualCssValue.Parse(property, before) != null ? CssStructuredEditor.TryEdit(property, before, null, this) : Prompt("CSS value", before);
        if (value == null || !add && value == before) return;
        animation.SetDeclaration(name, index, property, value);
        Reload(name); if (index < frames.Items.Count) frames.SelectedIndex = index;
    }
    private string? Prompt(string title, string initial, string[]? choices = null)
    {
        using var form = new Form { Text = title, Width = 490, Height = 145, StartPosition = FormStartPosition.CenterParent };
        var field = new ComboBox { Dock = DockStyle.Top, Text = initial, DropDownStyle = ComboBoxStyle.DropDown };
        if (choices != null) field.Items.AddRange(choices.Cast<object>().ToArray());
        var buttons = EditorButtons.Create(form, out var apply); apply.Click += (_, _) => form.DialogResult = DialogResult.OK;
        form.Controls.Add(field); form.Controls.Add(buttons);
        return form.ShowDialog(this) == DialogResult.OK ? field.Text.Trim() : null;
    }
}
