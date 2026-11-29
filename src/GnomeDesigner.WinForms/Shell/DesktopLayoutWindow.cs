using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Typed editor for a cooperating extension's versioned layout configuration.</summary>
internal sealed class DesktopLayoutWindow : Form
{
    private readonly SourceDocument source;
    private readonly string folder;
    private readonly string uuid;
    private readonly ShellPreviewSession? session;
    private readonly Dictionary<DesktopLayoutField, Control> controls = new();
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 52, AutoEllipsis = true };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    private string saved;
    private int previewRevision;
    private bool previewSent;
    private DateTime previewTime;

    public DesktopLayoutWindow(SourceDocument source, string folder, string uuid, ShellPreviewSession? session)
    {
        this.source = source;
        this.folder = folder;
        this.uuid = uuid;
        this.session = session;
        saved = source.Text;
        var values = DesktopLayoutContract.Parse(saved);
        Text = "Persistent desktop layout — " + uuid;
        Width = 820;
        Height = 630;
        MinimumSize = new Size(630, 440);
        StartPosition = FormStartPosition.CenterParent;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        foreach (var (group, label) in DesktopLayoutContract.Groups)
        {
            var page = new TabPage(label) { AutoScroll = true };
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(12) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            foreach (var field in DesktopLayoutContract.Fields.Where(field => field.Group == group))
            {
                var value = values[group][field.Key];
                Control control;
                if (field.Choices is { } choices)
                {
                    var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
                    combo.Items.AddRange(choices.Cast<object>().ToArray());
                    combo.SelectedItem = value.GetString();
                    control = combo;
                }
                else
                {
                    control = new NumericUpDown { Minimum = field.Min!.Value, Maximum = field.Max!.Value, Value = value.GetInt32(), Dock = DockStyle.Fill };
                }
                var row = table.RowCount++;
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
                table.Controls.Add(new Label { Text = field.Label, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, row);
                table.Controls.Add(control, 1, row);
                controls.Add(field, control);
            }
            page.Controls.Add(table);
            tabs.TabPages.Add(page);
        }
        var note = new Label { Dock = DockStyle.Top, Height = 64, Text = "Edit programmatic visual settings, not CSS or application logic. Preview sends a temporary revision only to the selected extension. Save writes the JSON source; production uses it when the extension is enabled. A cooperating runtime must implement the settings." };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, WrapContents = false };
        AddButton(buttons, "Preview", Preview);
        AddButton(buttons, "Restore saved values", Restore);
        AddButton(buttons, "Defaults", Defaults);
        AddButton(buttons, "Save source", SaveSource);
        AddButton(buttons, "Close", Close);
        status.Text = session == null ? "Offline edit. Start a Shell session to preview." : "Preview is optional; source is unchanged until Save source.";
        Controls.Add(tabs);
        Controls.Add(note);
        Controls.Add(status);
        Controls.Add(buttons);
        timer.Tick += (_, _) => Poll();
        FormClosing += (_, e) =>
        {
            if (Draft() != DesktopLayoutContract.Serialize(DesktopLayoutContract.Parse(saved)) && MessageBox.Show(this, "Discard unsaved layout values?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            if (previewSent && session != null && !session.HasExited)
            {
                try { session.PreviewDesktopLayout(folder, uuid, saved); }
                catch (Exception error) { MessageBox.Show(this, "Could not restore preview: " + error.Message); }
            }
            timer.Stop();
        };
    }

    private void AddButton(FlowLayoutPanel panel, string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception error) { status.Text = error.Message; }
        };
        panel.Controls.Add(button);
    }

    private string Draft()
    {
        var values = DesktopLayoutContract.Parse(saved);
        foreach (var (field, control) in controls)
        {
            values[field.Group][field.Key] = control is NumericUpDown number ? JsonSerializer.SerializeToElement((int)number.Value) : JsonSerializer.SerializeToElement(((ComboBox)control).SelectedItem as string);
        }
        return DesktopLayoutContract.Serialize(values);
    }

    private void LoadValues(Dictionary<string, Dictionary<string, JsonElement>> values)
    {
        foreach (var (field, control) in controls)
        {
            var value = values[field.Group][field.Key];
            if (control is NumericUpDown number)
                number.Value = value.GetInt32();
            else
                ((ComboBox)control).SelectedItem = value.GetString();
        }
    }

    private void Restore()
    {
        LoadValues(DesktopLayoutContract.Parse(saved));
        if (previewSent) Preview();
    }

    private void Defaults() => LoadValues(DesktopLayoutContract.Parse("{\"schemaVersion\":1,\"settings\":{}}"));

    private void Preview()
    {
        if (session == null) throw new InvalidOperationException("Start a native Shell preview with this extension first.");
        previewRevision = session.PreviewDesktopLayout(folder, uuid, Draft());
        previewSent = true;
        previewTime = DateTime.UtcNow;
        status.Text = "Waiting for cooperating extension…";
        timer.Start();
    }

    private void Poll()
    {
        try
        {
            if (session == null || session.HasExited) throw new InvalidOperationException("Preview session stopped.");
            status.Text = session.DesktopLayoutStatus(uuid, previewRevision);
            if (!status.Text.StartsWith("Waiting", StringComparison.Ordinal)) timer.Stop();
            else if (DateTime.UtcNow - previewTime > TimeSpan.FromSeconds(10))
            {
                timer.Stop();
                status.Text = "No acknowledgement. Verify the extension implements the runtime contract; native preview not confirmed.";
            }
        }
        catch (Exception error) { timer.Stop(); status.Text = error.Message; }
    }

    private void SaveSource()
    {
        var draft = Draft();
        if (source.Text != saved) throw new InvalidOperationException("Source changed. Reopen the layout editor.");
        source.EnsureUnchangedOnDisk();
        if (draft == DesktopLayoutContract.Serialize(DesktopLayoutContract.Parse(saved))) return;
        if (MessageBox.Show(this, "Write these visual settings to the extension's source JSON?\n" + source.Path, Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        source.Change(draft);
        try { source.Save(); }
        catch { source.Undo(); throw; }
        saved = source.Text;
        status.Text = "Source saved. Re-enable the production extension to load it; preview separately if desired.";
        if (previewSent) Preview();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
