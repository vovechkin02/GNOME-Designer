using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private static bool IsUi(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ui" or ".glade";
    private static bool IsCss(string path) => Path.GetExtension(path).ToLowerInvariant() is ".css" or ".scss" or ".sass";
    private void NewUi() => AddDocument(new SourceDocument("untitled.ui", "<interface>\n  " + (toolkit.SelectedIndex == 1 ? "<requires lib=\"gtk+\" version=\"3.24\"/>" : "<requires lib=\"gtk\" version=\"4.0\"/>") + "\n  <object class=\"GtkWindow\" id=\"window\">\n    <child><object class=\"GtkBox\" id=\"content\"><property name=\"orientation\">vertical</property></object></child>\n  </object>\n</interface>\n"));
    private void NewCss() => AddDocument(new SourceDocument("untitled.css", "/* GNOME-Designer stylesheet */\nbutton {\n    border-radius: 8px;\n}\n"));
    private void NewSvg()
    {
        AddDocument(new SourceDocument("untitled.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"128\" height=\"128\" viewBox=\"0 0 128 128\">\n</svg>\n"));
        EditSvg();
    }
    private void OpenFile()
    {
        using var dialog = new OpenFileDialog { Filter = "Design files|*.ui;*.glade;*.css;*.scss;*.sass;*.svg;*.png;*.jpg;*.webp;*.gresource.xml;*.otf;*.ttf|All files|*.*", Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) foreach (var path in dialog.FileNames) OpenPath(path);
    }
    private void OpenFolder()
    {
        using var dialog = new FolderBrowserDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        OpenProject(dialog.SelectedPath);
    }
    private static void Populate(TreeNode parent, string folder, IEnumerable<string> files)
    {
        var directories = new Dictionary<string, TreeNode>(SourcePaths.Comparer) { [folder] = parent };
        foreach (var file in files)
        {
            if (!IsUi(file) && !IsCss(file) && Path.GetExtension(file).ToLowerInvariant() is not (".svg" or ".png" or ".jpg" or ".webp" or ".xml" or ".gresource" or ".ttf" or ".otf" or ".vala" or ".js") && Path.GetFileName(file) is not ("meson.build" or "index.theme")) continue;
            var parts = Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Length > 21) continue;
            var path = folder;
            var owner = parent;
            foreach (var part in parts[..^1])
            {
                path = Path.Combine(path, part);
                if (!directories.TryGetValue(path, out var child))
                {
                    child = new TreeNode(part) { Tag = path };
                    directories.Add(path, child);
                    owner.Nodes.Add(child);
                }
                owner = child;
            }
            owner.Nodes.Add(new TreeNode(parts[^1]) { Tag = file });
        }
        // Preserve folders-before-files ordering without another filesystem traversal.
        foreach (var owner in directories.Values)
        {
            var sorted = owner.Nodes.Cast<TreeNode>().OrderBy(node => directories.ContainsKey((string)node.Tag!) ? 0 : 1).ThenBy(node => node.Text).ToArray();
            owner.Nodes.Clear();
            owner.Nodes.AddRange(sorted);
        }
    }
    private void OpenPath(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".gresource") { if (!resourceFiles.Contains(path)) resourceFiles.Add(path); Log("Registered preview bundle: " + path); ScheduleRender(); return; }
        if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".ttf" or ".otf" or ".svg")
        {
            asset.Image?.Dispose(); asset.Image = null;
            assetInfo.Text = path;
            if (ext is ".png" or ".jpg" or ".jpeg" or ".webp") { using var image = Image.FromFile(path); asset.Image = new Bitmap(image); }
            else if (ext == ".svg") { var doc = open.FirstOrDefault(d => d.Path == path); if (doc == null) AddDocument(SourceDocument.Open(path)); else { documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == doc); } views.SelectedIndex = 1; _ = PreviewSvgAsync(); return; }
            else
            {
                using var collection = new System.Drawing.Text.PrivateFontCollection();
                collection.AddFontFile(path);
                if (collection.Families.Length > 0)
                {
                    var bitmap = new Bitmap(850, 260);
                    using var graphics = Graphics.FromImage(bitmap);
                    graphics.Clear(Color.White);
                    using var font = new Font(collection.Families[0], 24, FontStyle.Regular, GraphicsUnit.Point);
                    graphics.DrawString("The quick brown fox jumps over the lazy dog.\nABCDEFGHIJKLMNOPQRSTUVWXYZ\nabcdefghijklmnopqrstuvwxyz\n0123456789", font, Brushes.Black, new PointF(12, 15));
                    asset.Image = bitmap;
                    assetInfo.Text += "\n" + collection.Families[0].Name;
                }
            }
            views.SelectedIndex = 2;
            return;
        }
        var existing = open.FirstOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == existing); return; }
        AddDocument(SourceDocument.Open(path));
    }
    private void AddDocument(SourceDocument doc)
    {
        open.Add(doc);
        doc.Changed += DocumentChanged;
        var tab = new TabPage(Path.GetFileName(doc.Path)) { Tag = doc };
        documents.TabPages.Add(tab);
        documents.SelectedTab = tab;
        Activate(doc);
    }
    private void Activate(SourceDocument doc)
    {
        current = doc;
        frame = null; canvas.LayoutEditingEnabled = false; canvas.SetFrame(null);
        selection = null;
        multiSelection.Clear(); canvas.SelectedKeys = [];
        galleryMatrix = false; galleryState = "normal";
        selectedRule = -1;
        galleryType = null;
        if (ThemeAssignment(doc.Path)?.Engine == ThemeEngine.Gdm && vmPage != null) views.SelectedTab = vmPage;
        else if (shellDocument == doc || (shellDocument == null && IsCss(doc.Path) && IsShellStylesheet(doc.Path))) views.SelectedTab = shellPage;
        else views.SelectedIndex = IsUi(doc.Path) || IsCss(doc.Path) ? 0 : 1;
        RefreshDocument();
        ScheduleRender();
    }
    private bool documentRefreshPosted;
    private SourceDocument? documentRefreshTarget;

    private void DocumentChanged(object? sender, EventArgs e)
    {
        if (sender is not SourceDocument doc) return;
        if (doc.HistoryWasTrimmed && historyWarnings.Add(doc)) Log("Undo history limit reached for " + Path.GetFileName(doc.Path) + "; older changes were discarded. Current source is retained.");
        if (!doc.HistoryWasTrimmed) historyWarnings.Remove(doc);
        foreach (TabPage tab in documents.TabPages) if (tab.Tag == doc) tab.Text = Path.GetFileName(doc.Path) + (doc.IsDirty ? " *" : "");
        if (doc == current)
        {
            popupDocument = null; popupKey = null;
            canvas.LayoutEditingEnabled = false;
            canvas.Invalidate();
            revision++;
            // Defer refresh until a PropertyGrid edit has returned to the message loop.
            previewPreparation?.Cancel();
            documentRefreshTarget = doc;
            if (!documentRefreshPosted)
            {
                documentRefreshPosted = true;
                BeginInvoke(new Action(() =>
                {
                    documentRefreshPosted = false;
                    var target = documentRefreshTarget;
                    documentRefreshTarget = null;
                    if (IsDisposed || projectClosing) return;
                    if (current == target) RefreshDocument();
                    if (live) ScheduleRender();
                }));
            }
        }
        else if ((IsCss(doc.Path) || IsUi(doc.Path)) && live) ScheduleRender();
    }
    private void RefreshDocument()
    {
        synchronizing = true;
        outline.BeginUpdate(); rules.BeginUpdate(); tokens.BeginUpdate();
        try
        {
            ui = null;
            outline.Nodes.Clear(); rules.Items.Clear(); tokens.Items.Clear(); properties.SelectedObject = null;
            if (current == null) { sourceEditor.Clear(); canvas.SelectedKey = null; canvas.SelectedKeys = []; return; }
            if (sourceEditor.Text != current.Text) sourceEditor.Text = current.Text;
            sourceEditor.ReadOnly = !IsUi(current.Path) && !IsCss(current.Path) && !ProjectResources.IsManifest(current.Path) && Path.GetExtension(current.Path) != ".svg";
            if (IsUi(current.Path))
            {
                ui = new UiDocument(current, toolkit.SelectedIndex == 1 || Path.GetExtension(current.Path).Equals(".glade", StringComparison.OrdinalIgnoreCase));
                var nodes = new Dictionary<XElement, TreeNode>();
                foreach (var element in ui.Objects)
                {
                    var node = new TreeNode(UiDocument.TypeOf(element) + (UiDocument.IdOf(element).Length > 0 ? " · " + UiDocument.IdOf(element) : "")) { Tag = ui.KeyOf(element) };
                    nodes[element] = node;
                    if (UiDocument.ParentOf(element) is { } parent && nodes.TryGetValue(parent, out var owner)) owner.Nodes.Add(node); else outline.Nodes.Add(node);
                    if ((string?)node.Tag == selection) outline.SelectedNode = node;
                }
                outline.ExpandAll();
                if ((selection == null || ui.FindKey(selection) == null) && ui.Objects.Count > 0) selection = ui.KeyOf(ui.Objects[0]);
                multiSelection.RemoveWhere(key => ui.FindKey(key) == null);
                ShowWidget();
            }
            else if (IsCss(current.Path))
            {
                var css = new Stylesheet(current);
                foreach (var rule in css.Rules) rules.Items.Add(rule.Selector);
                foreach (var token in css.Tokens) tokens.Items.Add(token.Name + " = " + token.Value);
                if (rules.Items.Count > 0) { selectedRule = Math.Clamp(selectedRule, 0, rules.Items.Count - 1); rules.SelectedIndex = selectedRule; ShowRule(css); }
            }
            ValidateCurrentDesign();
        }
        catch (Exception e) { AddProblem(e.Message); }
        finally { tokens.EndUpdate(); rules.EndUpdate(); outline.EndUpdate(); synchronizing = false; }
    }
    private void Save(bool saveAs)
    {
        if (current == null) return;
        SaveDocument(current, saveAs);
    }
    private void SaveDocument(SourceDocument doc, bool saveAs)
    {
        if (IsUi(doc.Path)) _ = new UiDocument(doc);
        if (ProjectResources.IsManifest(doc.Path) && XDocument.Parse(doc.Text).Root?.Name != "gresources") throw new FormatException("Expected <gresources> manifest.");
        if (saveAs || !Path.IsPathRooted(doc.Path))
        {
            using var dialog = new SaveFileDialog { FileName = Path.GetFileName(doc.Path), Filter = "All files|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var old = doc.Path;
            doc.Save(dialog.FileName);
            if (styles.Remove(old)) styles.Add(doc.Path);
        }
        else doc.Save();
    }
    private void SaveAll() { foreach (var doc in open.Where(d => d.IsDirty || !Path.IsPathRooted(d.Path))) SaveDocument(doc, false); }
    private bool ConfirmClose(SourceDocument doc)
    {
        if (!doc.IsDirty && Path.IsPathRooted(doc.Path)) return true;
        var result = MessageBox.Show(this, $"Save {Path.GetFileName(doc.Path)}?", Text, MessageBoxButtons.YesNoCancel);
        if (result == DialogResult.Cancel) return false;
        if (result == DialogResult.Yes) { SaveDocument(doc, false); return !doc.IsDirty && Path.IsPathRooted(doc.Path); }
        return true;
    }
    private void CloseDocument()
    {
        if (current == null || !ConfirmClose(current)) return;
        var closing = current;
        if (closing == shellDocument) StopShellCanvas();
        if (closing == vmDocument) vmDocument = null;
        closing.Changed -= DocumentChanged;
        historyWarnings.Remove(closing);
        transientDesignData.Remove(closing);
        if (popupDocument == closing) { popupDocument = null; popupKey = null; }
        open.Remove(closing);
        var closedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == closing);
        documents.TabPages.Remove(closedTab);
        closedTab.Dispose();
        if (open.Count == 0) { current = null; frame = null; multiSelection.Clear(); RefreshDocument(); canvas.SetFrame(null); }
    }
    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (shutdownComplete) return;
        e.Cancel = true;
        if (projectClosing) return;
        if (compilingResources || resourceMaintenance || projectSwitching || previewConsumers != 0) { Log("An auxiliary preview or resource operation is active; close after it completes."); return; }
        if (!CanCloseVm()) { e.Cancel = true; return; }
        try { foreach (var doc in open) if (!ConfirmClose(doc)) { e.Cancel = true; return; } }
        catch (Exception error) { Log(error.Message); e.Cancel = true; return; }
        if (compilingResources || resourceMaintenance || projectSwitching || previewConsumers != 0 || vmBusy) return;
        settings.Distribution = distribution.Text; settings.Toolkit = toolkit.SelectedIndex; settings.Scheme = scheme.SelectedIndex;
        settings.Width = previewWidth.Text; settings.Height = previewHeight.Text; settings.Docking = panels.Snapshot(); settings.Floating = new(); settings.DockLocations = new(); settings.Splitters = new();
        try { settings.Save(); } catch (Exception error) { Log(error.Message); }
        projectClosing = true;
        Enabled = false;
        projectTimer.Stop();
        debounce.Stop();
        previewPreparation?.Cancel();
        revision++;
        try
        {
            StopShellCanvas();
            StopVmCanvas();
            try { await StopRendererAsync(); }
            catch (Exception error) { Log("GTK shutdown: " + error.Message); }
            while (rendering) await Task.Delay(20);
            await AwaitShellShutdownsAsync();
            while (shellPolling) await Task.Delay(20);
        }
        catch (Exception error) { Log("Worker shutdown: " + error.Message); }
        finally
        {
            CloseProjectManagement();
            shellTimer.Dispose();
            debounce.Dispose();
            asset.Image?.Dispose(); asset.Image = null;
            panels.Shutdown();
            shutdownComplete = true;
            BeginInvoke(new Action(Close));
        }
    }
}
