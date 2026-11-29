using System.Text.Json;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private DesignerProject? projectProfile;
    private ProjectResources? projectResources;
    private FileSystemWatcher? projectWatcher;
    private FileStream? projectLock;
    private readonly System.Windows.Forms.Timer projectTimer = new() { Interval = 3000 };
    private readonly HashSet<string> externalWarnings = new(SourcePaths.Comparer);
    private string[] projectBundles = [];
    private string[] compiledIconPaths = [];
    private string? projectCache;
    private ResourceGenerationCache? resourceGenerations;
    private int projectChanged;
    private int assetRevision;
    private bool compilingResources;
    private bool projectClosing;
    private ProjectSession? lastSession;
    private string? lastProfileSignature;

    private string[] PreviewResources => resourceFiles.Concat(projectBundles).Distinct(SourcePaths.Comparer).ToArray();
    private string[] PreviewFonts => projectProfile?.LoadFonts == true ? projectResources?.Fonts ?? [] : [];
    private string[] PreviewIconPaths => projectProfile?.LoadIcons == true ? projectResources?.IconDirectories ?? [] : [];
    private string[] PreviewResourceIconPaths => projectProfile?.LoadIcons == true ? compiledIconPaths : [];
    private string PreviewIconTheme => projectProfile?.LoadIcons == true ? projectProfile.IconTheme : "";

    private void InitializeProjectManagement()
    {
        projectTimer.Tick += (_, _) => ProjectTick();
        projectTimer.Start();
    }

    private async void OpenProject(string folder)
    {
        try { await OpenProjectAsync(folder); }
        catch (Exception error) { if (!IsDisposed) { Log(error.Message); MessageBox.Show(this, error.Message, Text); } }
    }

    private async Task OpenProjectAsync(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (projectClosing || projectSwitching || resourceMaintenance || previewConsumers != 0 || compilingResources || rendering) throw new InvalidOperationException("A preview operation is active; try opening the project again after it completes.");
        if (SourcePaths.Comparer.Equals(rootFolder, folder)) { RefreshProjectIndex(); return; }
        if (!CanCloseVm() || open.Any(d => !ConfirmClose(d))) return;
        if (projectClosing || projectSwitching || resourceMaintenance || previewConsumers != 0 || compilingResources || rendering || vmBusy) throw new InvalidOperationException("A preview operation started during confirmation; retry after it completes.");
        var local = DesignerProject.LocalDirectory(folder);
        Directory.CreateDirectory(local);
        var nextLock = new FileStream(Path.Combine(local, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        projectTimer.Stop();
        projectSwitching = true;
        try
        {
            var nextProfile = DesignerProject.Load(folder);
            var session = ProjectStorage.Read<ProjectSession>(Path.Combine(local, "session.json"));
            PersistProject(false);
            StopShellCanvas(); shellStylesheets.Clear(); ClearVmCanvas();
            debounce.Stop(); revision++;
            previewPreparation?.Cancel();
            Enabled = false;
            try { await StopRendererAsync(); await AwaitShellShutdownsAsync(); }
            finally { Enabled = true; }
            ReleaseProject();
            foreach (var doc in open) doc.Changed -= DocumentChanged;
            historyWarnings.Clear();
            synchronizing = true;
            try
            {
                foreach (TabPage tab in documents.TabPages.Cast<TabPage>().ToArray()) { documents.TabPages.Remove(tab); tab.Dispose(); }
            }
            finally { synchronizing = false; }
            transientDesignData.Clear(); popupDocument = null; popupKey = null; open.Clear(); documents.TabPages.Clear(); current = null; ui = null; frame = null; galleryType = null; selection = null; multiSelection.Clear(); canvas.SetFrame(null);
            rootFolder = folder; projectLock = nextLock; nextLock = null!;
            projectProfile = nextProfile;
            projectCache = Path.Combine(local, "preview-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(projectCache);
            resourceGenerations = new ResourceGenerationCache(projectCache);
            styles.Clear(); resourceFiles.Clear(); adapters.Clear(); shellExtensions.Clear(); nativeControls = []; nativeSamples = false; nativeControlRevision++;
            RestoreProjectNative(nextProfile);
            rightToLeftPreview = nextProfile.Rtl;
            catalog.Clear(); FillToolbox();
            distribution.Text = nextProfile.Distribution; toolkit.SelectedIndex = Math.Clamp(nextProfile.Toolkit, 0, 1); scheme.SelectedIndex = Math.Clamp(nextProfile.Scheme, 0, 1);
            previewWidth.Text = nextProfile.Width; previewHeight.Text = nextProfile.Height;
            settings.PreviewScale = nextProfile.Scale; settings.PreviewTextScale = nextProfile.TextScale; settings.PreviewHighContrast = nextProfile.HighContrast;
            foreach (var path in nextProfile.Styles)
            {
                try { var file = ProjectResources.LocalPath(folder, path); if (File.Exists(file) && IsCss(file)) styles.Add(file); }
                catch (Exception error) { Log(error.Message); }
            }
            foreach (var path in nextProfile.ResourceBundles)
            {
                try { var file = ProjectResources.LocalPath(folder, path); if (File.Exists(file) && Path.GetExtension(file) == ".gresource") resourceFiles.Add(file); }
                catch (Exception error) { Log(error.Message); }
            }
            settings.LastProject = folder;
            try { settings.Save(); } catch (Exception error) { Log(error.Message); }
            RefreshProjectIndex();
            projectWatcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            projectWatcher.Changed += ProjectFileChanged; projectWatcher.Created += ProjectFileChanged; projectWatcher.Deleted += ProjectFileChanged; projectWatcher.Renamed += ProjectFileChanged;
            projectWatcher.Error += (_, _) => Interlocked.Exchange(ref projectChanged, 1);
            projectWatcher.EnableRaisingEvents = true;
            if (session != null && session.Documents.Length > 0 && MessageBox.Show(this, "Restore the previous document session, including any recovered unsaved changes?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                SourceDocument? selected = null;
                for (var i = 0; i < session.Documents.Length; i++)
                {
                    try { var doc = ProjectSession.Restore(session.Documents[i]); AddDocument(doc); if (i == session.ActiveIndex) selected = doc; }
                    catch (Exception error) { Log("Session: " + error.Message); }
                }
                if (selected != null) documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == selected);
            }
            RefreshDocument();
            PersistProject(true);
            if (nextProfile.AutoResources) _ = CompileProjectResourcesAsync();
            else ScheduleRender();
        }
        finally { nextLock?.Dispose(); projectSwitching = false; if (!projectClosing) { projectTimer.Start(); ScheduleRender(); } }
    }

    private void ProjectFileChanged(object sender, FileSystemEventArgs e)
    {
        var parts = e.FullPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Any(p => p is ".git" or "bin" or "obj" or "build" or "node_modules" || p.StartsWith("build-", StringComparison.OrdinalIgnoreCase))) return;
        Interlocked.Exchange(ref projectChanged, 1);
    }

    private void RefreshProjectIndex()
    {
        if (rootFolder == null || projectProfile == null) return;
        projectResources = ProjectResources.Discover(rootFolder, projectProfile.SourceDirectories);
        var expanded = AllNodes(project.Nodes).Where(n => n.IsExpanded && n.Tag is string).Select(n => (string)n.Tag!).ToHashSet(SourcePaths.Comparer);
        var selected = project.SelectedNode?.Tag as string;
        project.BeginUpdate();
        try
        {
            project.Nodes.Clear();
            var root = project.Nodes.Add(Path.GetFileName(rootFolder)); root.Tag = rootFolder;
            Populate(root, rootFolder, projectResources.Files);
            root.Expand();
            foreach (var node in AllNodes(project.Nodes)) if (node.Tag is string path) { if (expanded.Contains(path)) node.Expand(); if (SourcePaths.Comparer.Equals(path, selected)) project.SelectedNode = node; }
        }
        finally { project.EndUpdate(); }
        assetRevision++;
        foreach (var warning in projectResources.Diagnostics.Take(30)) Log(warning);
        Log($"Project: {projectResources.Manifests.Count} manifests, {projectResources.Entries.Count} resources, {projectResources.Fonts.Length} fonts.");
    }

    private void ProjectTick()
    {
        if (projectClosing || projectSwitching || resourceMaintenance || rootFolder == null || projectProfile == null) return;
        try
        {
            foreach (var doc in open.Where(d => Path.IsPathRooted(d.Path)))
            {
                try { doc.EnsureUnchangedOnDisk(); externalWarnings.Remove(doc.Path); }
                catch (IOException) { if (externalWarnings.Add(doc.Path)) Log("External change: " + doc.Path + " — use Project > Reload selected clean document, or Save As to preserve your draft."); }
                catch (UnauthorizedAccessException error) { if (externalWarnings.Add(doc.Path)) Log(error.Message); }
            }
            if (!compilingResources && Interlocked.Exchange(ref projectChanged, 0) != 0)
            {
                RefreshProjectIndex();
                if (projectProfile.AutoResources) _ = CompileProjectResourcesAsync(); else ScheduleRender();
            }
            PersistProject(true);
            _ = CollectRetiredResourcesAsync();
        }
        catch (Exception error) { Log("Project monitor: " + error.Message); }
    }

    private void PersistProject(bool drafts)
    {
        if (rootFolder == null || projectProfile == null || projectLock == null) return;
        var profile = projectProfile;
        profile.Distribution = distribution.Text.Trim(); profile.Toolkit = toolkit.SelectedIndex; profile.Scheme = scheme.SelectedIndex;
        profile.Rtl = rightToLeftPreview;
        profile.Native = new() { Controls = nativeControls.ToArray(), Adapters = new(adapters), ShellExtensions = shellExtensions.ToArray(), Samples = nativeSamples };
        profile.Width = previewWidth.Text; profile.Height = previewHeight.Text; profile.Scale = DisplayScale; profile.TextScale = TextScale; profile.HighContrast = settings.PreviewHighContrast;
        profile.Styles = styles.Where(p => Path.IsPathRooted(p) && Path.GetRelativePath(rootFolder, p) is var rel && !Path.IsPathRooted(rel) && !rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("..")).Select(p => Path.GetRelativePath(rootFolder, p)).ToArray();
        profile.ResourceBundles = resourceFiles.Where(p => Path.IsPathRooted(p) && Path.GetRelativePath(rootFolder, p) is var rel && !Path.IsPathRooted(rel) && !rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains("..")).Select(p => Path.GetRelativePath(rootFolder, p)).ToArray();
        var session = ProjectSession.Capture(open, current, drafts);
        // Draft text may be megabytes: compare immutable records before serializing recovery files.
        var signature = JsonSerializer.Serialize(profile);
        if (signature == lastProfileSignature && lastSession != null && session.ActiveIndex == lastSession.ActiveIndex && session.Documents.SequenceEqual(lastSession.Documents)) return;
        profile.Save(rootFolder);
        ProjectStorage.Write(Path.Combine(DesignerProject.LocalDirectory(rootFolder), "session.json"), session);
        lastProfileSignature = signature;
        lastSession = session;
    }

    private void ReleaseProject()
    {
        projectWatcher?.Dispose(); projectWatcher = null;
        projectBundles = []; compiledIconPaths = []; externalWarnings.Clear(); lastSession = null; lastProfileSignature = null;
        Interlocked.Exchange(ref projectChanged, 0);
        if (projectCache != null && !resourceCleanupBlocked)
        {
            try { Directory.Delete(projectCache, true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log("Preview cache cleanup: " + error.Message); }
        }
        if (resourceCleanupBlocked && projectCache != null) Log("Retaining preview cache after worker shutdown failure: " + projectCache);
        projectCache = null; resourceGenerations = null; resourceCleanupBlocked = false;
        projectLock?.Dispose(); projectLock = null;
    }

    private void CloseProjectManagement()
    {
        projectClosing = true; projectTimer.Stop(); projectTimer.Dispose();
        try { PersistProject(false); } catch (Exception error) { Log("Project session: " + error.Message); }
        ReleaseProject();
    }

    private void ReloadProjectDocument()
    {
        if (current == null || !Path.IsPathRooted(current.Path)) return;
        current.Reload(); externalWarnings.Remove(current.Path); RefreshDocument(); ScheduleRender();
    }

    private void ConfigureProject()
    {
        if (projectProfile == null || rootFolder == null) throw new InvalidOperationException("Open a repository first.");
        if (compilingResources) throw new InvalidOperationException("Resource compilation is active.");
        using var dialog = new ProjectProfileDialog(projectProfile, projectResources!);
        projectTimer.Stop();
        DialogResult result;
        try { result = dialog.ShowDialog(this); }
        finally { if (!projectClosing) projectTimer.Start(); }
        if (result != DialogResult.OK) return;
        RefreshProjectIndex(); PersistProject(true);
        if (projectProfile.AutoResources) _ = CompileProjectResourcesAsync(); else { projectBundles = []; compiledIconPaths = []; resourceGenerations?.RetireCurrent(); assetRevision++; ScheduleRender(); }
    }

    private async Task CompileProjectResourcesAsync()
    {
        if (compilingResources || resourceMaintenance || projectProfile == null || projectResources == null || rootFolder == null || projectCache == null || projectClosing) return;
        if (!projectProfile.AutoResources && MessageBox.Show(this, "Compile the saved resource manifests of this trusted project and register their bundles in the disposable GTK worker?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        if (open.Any(d => d.IsDirty && ProjectResources.IsManifest(d.Path))) { Log("Save modified resource manifests before compiling. Existing preview bundles retained."); return; }
        var index = projectResources; var root = rootFolder;
        var manifests = index.Manifests.Where(p => !projectProfile.ExcludedManifests.Contains(Path.GetRelativePath(root, p), SourcePaths.Comparer)).ToArray();
        var cache = resourceGenerations ?? throw new InvalidOperationException("Resource cache is unavailable.");
        string? directory = null;
        compilingResources = true;
        try
        {
            directory = cache.Create();
            var specs = manifests.Select(p => new { manifest = Path.GetRelativePath(root, p).Replace('\\', '/'), sourceDirectories = index.SourceDirectories[p].Select(d => Path.GetRelativePath(root, d).Replace('\\', '/')).ToArray() }).ToArray();
            var request = Path.Combine(directory, "request.json"); File.WriteAllText(request, JsonSerializer.Serialize(specs));
            var script = Path.Combine(AppContext.BaseDirectory, "renderers", "project_resources.py");
            var result = await RunWslWithTimeoutAsync(TimeSpan.FromMinutes(3), "bash", "-c", "exec /usr/bin/python3 \"$(wslpath -a \"$1\")\" \"$(wslpath -a \"$2\")\" \"$(wslpath -a \"$3\")\" \"$(wslpath -a \"$4\")\"", "gnome-designer", script, request, root, directory);
            if (projectClosing || rootFolder != root || IsDisposed) return;
            var names = JsonSerializer.Deserialize<string[]>(result) ?? throw new IOException("Empty resource compiler response.");
            if (names.Length != specs.Length || names.Where((name, i) => name != $"{i}.gresource" || !File.Exists(Path.Combine(directory, name))).Any()) throw new IOException("Incomplete resource generation.");
            var bundles = names.Select(n => Path.Combine(directory, n)).ToArray();
            var iconPaths = index.Entries.Where(e => manifests.Contains(e.Manifest, SourcePaths.Comparer) && e.File != null && e.Uri.Contains("/icons/", StringComparison.Ordinal)).Select(e => e.Uri[..(e.Uri.IndexOf("/icons/", StringComparison.Ordinal) + 6)]).Distinct().ToArray();
            cache.Publish(directory);
            projectBundles = bundles; compiledIconPaths = iconPaths;
            assetRevision++; revision++;
            Log($"Registered {projectBundles.Length} project resource bundles for the next native preview."); ScheduleRender();
        }
        catch (Exception error) { if (!IsDisposed) Log("Resource compilation failed; previous bundles retained: " + error.Message); }
        finally
        {
            if (directory != null)
                foreach (var error in cache.Collect(directory)) Log("Resource cleanup deferred: " + error);
            compilingResources = false;
            _ = CollectRetiredResourcesAsync();
        }
    }

    private void ReopenLastProject()
    {
        if (settings.LastProject is not { Length: > 0 } path || !Directory.Exists(path)) throw new InvalidOperationException("No previous repository is available.");
        OpenProject(path);
    }

    private void NewResourceManifest()
    {
        AddDocument(new SourceDocument("untitled.gresource.xml", "<gresources>\n  <gresource prefix=\"/com/majoris\">\n  </gresource>\n</gresources>\n"));
        EditResourceManifest();
    }

    private void OpenResourceWorkspace()
    {
        if (projectResources == null) throw new InvalidOperationException("Open a repository first.");
        using var dialog = new ProjectResourceWindow(projectResources);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedPath == null) return;
        OpenPath(dialog.SelectedPath);
        if (dialog.EditManifest) EditResourceManifest();
    }

    private void EditResourceManifest()
    {
        if (current == null || !ProjectResources.IsManifest(current.Path)) throw new InvalidOperationException("Select a GResource manifest first.");
        var target = current;
        using var dialog = new ResourceManifestWindow(target);
        dialog.ShowDialog(this);
        RefreshDocument();
    }

    private async Task PickProjectIconAsync()
    {
        using var consumer = PreviewConsumer();
        if (current == null || ui?.FindKey(selection ?? "") is not { } node) return;
        var target = current; var key = selection; var before = target.Text;
        try
        {
            await using var worker = new RendererClient(distribution.Text.Trim(), toolkit.SelectedIndex == 1 ? 3 : 4, DisplayScale, settings.PreviewHighContrast);
            var names = await worker.RequestAsync<string[]>(new { method = "icons", resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, assetRevision });
            if (IsDisposed || target != current || before != target.Text || key != selection) return;
            async Task<RenderFrame> RenderIcon(string name)
            {
                using var iconConsumer = PreviewConsumer();
                var image = new XElement("object", new XAttribute("class", "GtkImage"), new XAttribute("id", "icon"), new XElement("property", new XAttribute("name", "icon-name"), name), new XElement("property", new XAttribute("name", "pixel-size"), "64"));
                var xml = new XElement("interface", new XElement("requires", new XAttribute("lib", toolkit.SelectedIndex == 1 ? "gtk+" : "gtk"), new XAttribute("version", toolkit.SelectedIndex == 1 ? "3.24" : "4.0")), image).ToString();
                return await worker.RequestAsync<RenderFrame>(new { method = "render", xml, gallery = true, width = 160, height = 160, resources = PreviewResources, fonts = PreviewFonts, iconPaths = PreviewIconPaths, resourceIconPaths = PreviewResourceIconPaths, iconTheme = PreviewIconTheme, assetRevision, dark = scheme.SelectedIndex == 1 });
            }
            using var dialog = new AssetPickerWindow("Select native GTK icon", names, "icon-name", RenderIcon);
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedValue == null) return;
            ApplyAssetProperty(target, before, key!, dialog.PropertyName, dialog.SelectedValue);
        }
        catch (Exception error) { if (!IsDisposed) Log("Icon browser: " + error.Message); }
    }

    private void PickProjectResource()
    {
        if (current == null || ui?.FindKey(selection ?? "") == null || projectResources == null) return;
        var target = current; var key = selection!; var before = target.Text;
        var names = projectResources.Entries.Where(e => e.File != null).Select(e => e.Uri).Distinct().Order().ToArray();
        using var dialog = new AssetPickerWindow("Select project resource", names, "resource");
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedValue != null) ApplyAssetProperty(target, before, key, dialog.PropertyName, dialog.SelectedValue);
    }

    private void ApplyAssetProperty(SourceDocument target, string before, string key, string property, string value)
    {
        if (target != current || target.Text != before || ui?.FindKey(key) is not { } node) throw new InvalidOperationException("Widget source changed while choosing an asset.");
        var type = UiDocument.EffectiveType(node);
        var existing = node.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == property);
        if (existing?.HasElements == true || existing?.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")) == true) throw new InvalidOperationException("Bound or complex properties cannot be replaced.");
        if (!catalog.TryGetValue(type, out var metadata) || !metadata.Properties.Any(p => p.Name == property && p.Type == "gchararray" && (p.Writable || p.ConstructOnly))) throw new InvalidOperationException("The selected widget has no writable native string property of that name. Connect the GTK renderer first.");
        ui.Set(node, property, value);
    }
}
