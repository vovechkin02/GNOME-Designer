using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private CssSourceIndex? inspectedSources;

    /// <summary>Edits preview provider registration order and priority, without changing theme files.</summary>
    private void EditPreviewProviders()
    {
        using var dialog = new Form { Text = "GTK preview providers (later registration wins at equal priority)", Width = 800, Height = 440, StartPosition = FormStartPosition.CenterParent };
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
        list.Columns.Add("Stylesheet", 590);
        list.Columns.Add("Priority", 90);
        var paths = styles.ToList();
        var priorities = new Dictionary<string, int>(settings.PreviewProviderPriorities, ThemeTokenGraph.PathComparer);
        void Fill(int selected = -1)
        {
            list.Items.Clear();
            foreach (var path in paths) list.Items.Add(new ListViewItem([path, priorities.GetValueOrDefault(path, 800).ToString()]));
            if (selected >= 0 && selected < list.Items.Count) list.Items[selected].Selected = true;
        }
        void Move(int delta)
        {
            if (list.SelectedIndices.Count == 0) return;
            var index = list.SelectedIndices[0]; var target = index + delta;
            if (target < 0 || target >= paths.Count) return;
            (paths[index], paths[target]) = (paths[target], paths[index]); Fill(target);
        }
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, AutoSize = false };
        void Button(string text, Action action)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => Safe(action); buttons.Controls.Add(button);
        }
        Button("Earlier", () => Move(-1)); Button("Later", () => Move(1));
        Button("Priority…", () =>
        {
            if (list.SelectedIndices.Count == 0) return;
            var index = list.SelectedIndices[0]; var path = paths[index];
            var value = Ask("Priority 1–1000 (fallback 1, theme 200, settings 400, application 600, user 800)", priorities.GetValueOrDefault(path, 800).ToString());
            if (value == null) return;
            if (!int.TryParse(value, out var priority) || priority is < 1 or > 1000) throw new ArgumentException("Enter an integer from 1 to 1000.");
            priorities[path] = priority; Fill(index);
        });
        Button("Remove", () => { if (list.SelectedIndices.Count != 0) { var index = list.SelectedIndices[0]; paths.RemoveAt(index); Fill(Math.Min(index, paths.Count - 1)); } });
        Button("OK", () => { dialog.DialogResult = DialogResult.OK; dialog.Close(); });
        Button("Cancel", () => { dialog.DialogResult = DialogResult.Cancel; dialog.Close(); });
        dialog.Controls.Add(list); dialog.Controls.Add(buttons);
        dialog.Controls.Add(new Label { Dock = DockStyle.Top, Height = 40, Text = "Only explicitly loaded GTK entry stylesheets are listed. Variant filtering and Shell exclusion still apply. Imports retain their entry provider's priority; built-in theme providers are not listed." });
        Fill();
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        styles.Clear(); styles.AddRange(paths);
        settings.PreviewProviderPriorities = priorities;
        try { settings.Save(); } catch (Exception e) { Log(e.Message); }
        ScheduleRender();
    }

    private async Task InspectCascadeAsync()
    {
        if (renderer == null || rendering || frame == null || frameRevision != revision || selection == null || galleryType != null || inspectedSources == null)
        { Log("Render and select a widget in a current GTK preview before inspecting the cascade."); return; }
        var selected = selection;
        var version = revision;
        var selectedDocument = current;
        var sourceIndex = inspectedSources;
        var geometry = frame.Widgets.FirstOrDefault(w => w.Key == selected);
        if (geometry == null) return;
        try
        {
            var native = await renderer.RequestAsync<NativeCssDump>(new { method = "inspect-css", key = selected, recursive = true });
            if (IsDisposed || revision != version || current != selectedDocument || selection != selected || rendering) return;
            var ancestry = native.Ancestry ?? geometry.Ancestry ?? [];
            if (ancestry.Length == 0) { Log("No native widget ancestry is available."); return; }
            var result = CssCascade.Resolve(sourceIndex, ancestry, native.GtkVersion == 0 ? toolkit.SelectedIndex == 1 ? 3 : 4 : native.GtkVersion);
            using var inspector = new CascadeInspectorWindow(result, sourceIndex, native, geometry, frame!.Warnings);
            if (inspector.ShowDialog(this) != DialogResult.OK || inspector.SelectedCandidate == null && inspector.SelectedNative == null) return;
            if (inspector.SelectedCandidate is { } candidate)
            {
                var source = OpenInspectedSource(candidate.Source.Path, candidate.Source.Text);
                if (inspector.NewValue is { } value) CssCascade.Edit(source, candidate, value);
                else NavigateCssOffset(source, candidate.Location.Offset, candidate.Location.Length);
            }
            else if (inspector.SelectedNative is { } location && CascadeInspectorWindow.FindNativePath(sourceIndex, location) is { } path)
            {
                var source = OpenInspectedSource(path, sourceIndex.Sources[path]);
                // Native columns are byte offsets in staged text; only line navigation is safe.
                var offset = 0;
                for (var line = 1; line < location.Line && offset < source.Text.Length; line++)
                {
                    var next = source.Text.IndexOf('\n', offset);
                    offset = next < 0 ? source.Text.Length : next + 1;
                }
                NavigateCssOffset(source, offset, 0);
            }
        }
        catch (Exception e) { if (!IsDisposed) Log("CSS cascade: " + e.Message); }
    }

    private SourceDocument OpenInspectedSource(string path, string snapshot)
    {
        var source = open.FirstOrDefault(d => ThemeTokenGraph.PathComparer.Equals(d.Path, path));
        source ??= SourceDocument.Open(path);
        if (source.Text != snapshot) throw new InvalidOperationException("Source changed since preview (including unsaved imports). Refresh or save the imported stylesheet and inspect again: " + path);
        source.EnsureUnchangedOnDisk();
        if (!open.Contains(source)) AddDocument(source);
        else documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == source);
        return source;
    }

    private void NavigateCssOffset(SourceDocument source, int offset, int length)
    {
        if (current != source) return;
        views.SelectedIndex = splitView == null ? 1 : 0;
        sourceEditor.Select(Math.Clamp(offset, 0, sourceEditor.TextLength), Math.Clamp(length, 0, Math.Max(0, sourceEditor.TextLength - offset)));
        sourceEditor.Focus(); sourceEditor.ScrollToCaret();
    }
}
