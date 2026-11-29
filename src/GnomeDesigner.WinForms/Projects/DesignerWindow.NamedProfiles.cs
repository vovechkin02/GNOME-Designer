using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    /// <summary>Reauthorize saved executable preview dependencies when entering a repository.</summary>
    private void RestoreProjectNative(DesignerProject profile)
    {
        try
        {
            var native = profile.Native ?? new();
            native.Validate();
            foreach (var pair in native.Adapters) adapters.Add(pair.Key, pair.Value);
            if (native.Controls.Length + native.ShellExtensions.Length == 0) return;
            var detail = string.Join(Environment.NewLine, native.Controls.Select(c => $"GTK{c.Toolkit}: {c.Namespace} {c.Version}").Concat(native.ShellExtensions));
            if (MessageBox.Show(this, "Enable this repository's saved native libraries and Shell extensions? They execute code in WSL; only enable trusted development builds. Choosing No clears these registrations for this project.\n\n" + detail, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            nativeControls = native.Controls.ToArray(); nativeSamples = native.Samples;
            shellExtensions.AddRange(native.ShellExtensions);
        }
        catch (Exception error) { Log("Saved native configuration not restored: " + error.Message); }
    }

    /// <summary>Manage independent named, portable visual settings for this repository.</summary>
    private void ManageNamedPreviews()
    {
        if (projectProfile == null || rootFolder == null || compilingResources || rendering || shellSession != null || vmClient != null) throw new InvalidOperationException("Open a repository and stop active preview or resource operations first.");
        var profile = projectProfile;
        var root = rootFolder;
        PersistProject(true);
        using var dialog = new Form { Text = "Named preview profiles", Width = 650, Height = 420, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        var name = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Profile name" };
        var note = new Label { Dock = DockStyle.Top, Height = 58, Text = "Save or apply visual settings (toolkit, appearance, dimensions, scale, fonts, icons, CSS and bundles). Import/export contains only repository-relative visual files; native trust and the theme project remain local." };
        void RefreshList(string? selected = null)
        {
            list.Items.Clear(); list.Items.AddRange(profile.NamedPreviews.Keys.Order(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            if (selected != null) list.SelectedItem = selected;
        }
        NamedPreviewProfile Selected() => list.SelectedItem is string key ? profile.NamedPreviews[key] : throw new InvalidOperationException("Select a named profile.");
        void Store(NamedPreviewProfile value)
        {
            var key = name.Text.Trim(); NamedPreviewProfile.ValidateName(key); value.Validate(root);
            var existing = profile.NamedPreviews.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (existing != null && MessageBox.Show(dialog, "Replace the selected name?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (existing != null) profile.NamedPreviews.Remove(existing);
            profile.NamedPreviews[key] = value; PersistProject(true); RefreshList(key);
        }
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 82, Padding = new Padding(4) };
        void Button(string label, Action action)
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += (_, _) => { try { action(); } catch (Exception error) { MessageBox.Show(dialog, error.Message, Text); } };
            buttons.Controls.Add(button);
        }
        list.SelectedIndexChanged += (_, _) => { if (list.SelectedItem is string key) name.Text = key; };
        Button("Save current as…", () => Store(NamedPreviewProfile.Capture(profile)));
        Button("Apply", () =>
        {
            var selected = Selected();
            if (!string.Equals(selected.Distribution, distribution.Text.Trim(), StringComparison.Ordinal) && (nativeControls.Length > 0 || shellExtensions.Count > 0) && MessageBox.Show(dialog, "This changes the WSL distribution used by the project's trusted native controls and extensions. Continue only if the selected environment is trusted.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            selected.Apply(profile, root); ApplyNamedPreview(profile, root); PersistProject(true); dialog.Close();
        });
        Button("Delete", () => { if (list.SelectedItem is string key && MessageBox.Show(dialog, "Delete profile?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) { profile.NamedPreviews.Remove(key); PersistProject(true); RefreshList(); } });
        Button("Export", () => { var value = Selected(); value.Validate(root); using var file = new SaveFileDialog { Filter = "Preview profile|*.json", FileName = "preview-profile.json" }; if (file.ShowDialog(dialog) == DialogResult.OK) ProjectStorage.Write(file.FileName, value); });
        Button("Import", () => { using var file = new OpenFileDialog { Filter = "Preview profile|*.json" }; if (file.ShowDialog(dialog) != DialogResult.OK) return; if (new FileInfo(file.FileName).Length > 256_000) throw new FormatException("Profile is too large."); var value = JsonSerializer.Deserialize<NamedPreviewProfile>(File.ReadAllText(file.FileName)) ?? throw new FormatException("Empty profile."); Store(value); });
        Button("Close", dialog.Close);
        RefreshList(); dialog.Controls.Add(list); dialog.Controls.Add(name); dialog.Controls.Add(note); dialog.Controls.Add(buttons);
        projectTimer.Stop(); debounce.Stop();
        try { dialog.ShowDialog(this); }
        finally { if (!projectClosing) { projectTimer.Start(); ScheduleRender(); } }
    }

    private void ApplyNamedPreview(DesignerProject profile, string root)
    {
        synchronizing = true;
        try
        {
            distribution.Text = profile.Distribution; toolkit.SelectedIndex = profile.Toolkit; scheme.SelectedIndex = profile.Scheme;
            previewWidth.Text = profile.Width; previewHeight.Text = profile.Height;
            settings.PreviewScale = profile.Scale; settings.PreviewTextScale = profile.TextScale; settings.PreviewHighContrast = profile.HighContrast;
            rightToLeftPreview = profile.Rtl;
            styles.Clear(); styles.AddRange(profile.Styles.Select(p => ProjectResources.LocalPath(root, p)));
            resourceFiles.Clear(); resourceFiles.AddRange(profile.ResourceBundles.Select(p => ProjectResources.LocalPath(root, p)));
            nativeControlRevision++; assetRevision++; catalog.Clear(); FillToolbox();
        }
        finally { synchronizing = false; }
        RefreshDocument(); ScheduleRender();
    }
}
