using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private bool nativeSamples;

    /// <summary>Enable separately installed, trusted Majoris controls by versioned profile.</summary>
    private void ConfigureMajorisControls()
    {
        var profiles = MajorisControlProfiles.Create();
        using var dialog = new Form { Text = "Majoris native controls", Width = 540, Height = 320, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var info = new Label { Dock = DockStyle.Top, Height = 86, Text = "Select installed, trusted GTK4 libraries. This replaces the current native control manifest. Native code runs in WSL; only enable design-safe builds. Toolbar requires GtkBuilder-ready constructors." };
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true };
        foreach (var profile in profiles)
            list.Items.Add(profile.Name + " · " + profile.Control.Namespace + " " + profile.Control.Version, nativeControls.Any(entry => entry.Namespace == profile.Control.Namespace && entry.Version == profile.Control.Version));
        var sample = new CheckBox { Dock = DockStyle.Top, Text = "Populate native controls with synthetic visual samples (preview only)", Checked = nativeSamples, Height = 34 };
        var apply = new Button { Text = "Apply selected profiles", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK, Height = 35 };
        dialog.Controls.Add(list); dialog.Controls.Add(sample); dialog.Controls.Add(info); dialog.Controls.Add(apply);
        dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var entries = list.CheckedIndices.Cast<int>().Select(index => profiles[index].Control).ToArray();
        NativeControl.Validate(entries);
        nativeControls = entries;
        nativeSamples = sample.Checked;
        nativeControlRevision++;
        if (entries.Length > 0 && toolkit.SelectedIndex != 0) toolkit.SelectedIndex = 0;
        if (!rendering) _ = ConnectAsync(); else ScheduleRender();
    }

    /// <summary>Open a bundled visual fixture without executing an application.</summary>
    private void OpenNativeControlFixture()
    {
        using var dialog = new OpenFileDialog { Title = "Open Majoris native control fixture", Filter = "GTK UI|*.ui", InitialDirectory = Path.Combine(AppContext.BaseDirectory, "samples", "majoris-controls") };
        if (dialog.ShowDialog(this) == DialogResult.OK) OpenPath(dialog.FileName);
    }

    /// <summary>Run independent native captures and show the result without changing baselines.</summary>
    private async Task QualifyMajorisControlsAsync()
    {
        using var consumer = PreviewConsumer();
        using var destination = new FolderBrowserDialog { Description = "Choose a parent folder for the native control qualification report" };
        if (destination.ShowDialog(this) != DialogResult.OK) return;
        if (MessageBox.Show(this, "Run all three trusted Majoris control profiles in disposable GTK4 workers? Install the libraries first. This uses the runtime default theme, with no application services or playback.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        var path = Path.Combine(destination.SelectedPath, "native-controls-" + Guid.NewGuid().ToString("N"));
        var script = Path.Combine(AppContext.BaseDirectory, "tools", "qualify_controls.py");
        try
        {
            Log(await RunWslWithTimeoutAsync(TimeSpan.FromMinutes(12), "bash", "-c", "exec /usr/bin/python3 \"$(wslpath -a \"$1\")\" --output \"$(wslpath -a \"$2\")\"", "gnome-designer", script, path));
        }
        catch (Exception error) { if (!IsDisposed) Log("Native control qualification: " + error.Message); }
        if (!IsDisposed && File.Exists(Path.Combine(path, "report.json"))) ShowText("Native control qualification — " + path, File.ReadAllText(Path.Combine(path, "report.json")));
    }
}
