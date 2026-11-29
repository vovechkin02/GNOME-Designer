using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private readonly PreviewCanvas shellCanvas = new() { Dock = DockStyle.Fill, ReadOnlySelection = true, AllowDrop = false, EmptyMessage = "GNOME Shell preview\nOpen a Shell stylesheet and select Start." };
    private readonly TreeView shellTree = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly PropertyGrid shellProperties = new() { Dock = DockStyle.Fill, ToolbarVisible = false };
    private readonly Label shellStatus = new() { Dock = DockStyle.Bottom, Height = 48, AutoEllipsis = true, Text = "No Shell session." };
    private readonly System.Windows.Forms.Timer shellTimer = new() { Interval = 500 };
    private readonly Dictionary<string, TreeNode> shellNodes = new(StringComparer.Ordinal);
    private readonly List<string> shellExtensions = [];
    private readonly HashSet<string> shellStylesheets = new(StringComparer.OrdinalIgnoreCase);
    private TabPage? shellPage;
    private ShellPreviewSession? shellSession;
    private SourceDocument? shellDocument;
    private ShellFrame? shellFrame;
    private string? shellSelection;
    private bool shellUpdating;
    private bool shellPolling;
    private bool shellPaused;
    private bool shellLive = true;
    private ToolStripButton? shellInteract;
    private ToolStripButton? shellFreeze;
    private DateTime shellLastFrame;
    private string? shellTopology;

    /// <summary>Creates a dedicated Shell design surface without reusing the GTK document inspector.</summary>
    private void InitializeShellCanvas()
    {
        var split = Split(Orientation.Vertical, 480, 800, 550);
        var inspector = Split(Orientation.Horizontal, 240, 300, 550);
        split.Panel1.Controls.Add(shellCanvas);
        split.Panel2.Controls.Add(inspector);
        inspector.Panel1.Controls.Add(shellTree);
        inspector.Panel2.Controls.Add(shellProperties);
        var toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden };
        void Button(string name, Action action)
        {
            var button = new ToolStripButton(name);
            button.Click += (_, _) => Safe(action);
            toolbar.Items.Add(button);
        }
        Button("Start", LaunchShellPreview);
        Button("Extensions", ConfigureShellExtensions);
        Button("Stop", StopShellCanvas);
        Button("Theme mode", ChangeShellThemeMode);
        Button("Components", OpenShellComponentEditor);
        Button("Layout settings", OpenDesktopLayoutEditor);
        Button("Apply CSS", () => { if (shellDocument != null) shellSession?.UpdateStyle(shellDocument.Text, true, ThemeDrafts(), ThemeSassRoot(shellDocument.Path)); });
        var liveButton = new ToolStripButton("Live CSS") { CheckOnClick = true, Checked = true };
        liveButton.CheckedChanged += (_, _) => shellLive = liveButton.Checked;
        toolbar.Items.Add(liveButton);
        shellFreeze = new ToolStripButton("Freeze") { CheckOnClick = true };
        shellFreeze.CheckedChanged += (_, _) =>
        {
            shellPaused = shellFreeze.Checked;
            if (shellPaused && shellInteract != null) shellInteract.Checked = false;
        };
        toolbar.Items.Add(shellFreeze);
        shellInteract = new ToolStripButton("Interact") { CheckOnClick = true };
        shellInteract.CheckedChanged += (_, _) =>
        {
            if (shellInteract.Checked && (shellSession == null || shellFrame == null || shellPaused))
            {
                shellInteract.Checked = false;
                return;
            }
            if (shellInteract.Checked && MessageBox.Show(this, "Forward mouse and keyboard actions to the nested desktop? This may open menus or applications in that session. Turn off Interact to resume actor selection.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                shellInteract.Checked = false;
                return;
            }
            shellCanvas.Interactive = shellInteract.Checked;
            if (!shellCanvas.Interactive) Safe(ResetShellPointer);
            shellCanvas.Invalidate();
        };
        toolbar.Items.Add(shellInteract);
        var scenes = new ToolStripDropDownButton("Scene");
        foreach (var (title, value) in new[] { ("Desktop", "desktop"), ("Overview", "overview"), ("Applications", "applications"), ("Calendar", "calendar"), ("Quick settings", "quick-settings") })
            scenes.DropDownItems.Add(title, null, (_, _) => Safe(() => { if (shellSession == null) throw new InvalidOperationException("Start a Shell session first."); shellSession.SelectScene(value); }));
        scenes.DropDownItems.Add("Home menu (mapped launcher)", null, (_, _) => Safe(OpenMappedHomeMenu));
        scenes.DropDownItems.Add("Sample notification…", null, (_, _) => Safe(ShowShellNotification));
        toolbar.Items.Add(scenes);
        Button("Edit style", EditShellStyle);
        Button("+", () => { shellCanvas.Zoom = Math.Min(3, shellCanvas.Zoom + .25f); shellCanvas.Invalidate(); });
        Button("−", () => { shellCanvas.Zoom = Math.Max(.25f, shellCanvas.Zoom - .25f); shellCanvas.Invalidate(); });
        Button("Fit", () => { shellCanvas.Zoom = 1; shellCanvas.Invalidate(); });
        Button("Capture PNG", SaveShellCapture);
        shellPage = new TabPage("GNOME Shell");
        shellPage.Controls.Add(split);
        shellPage.Controls.Add(shellStatus);
        shellPage.Controls.Add(toolbar);
        views.TabPages.Add(shellPage);
        views.SelectedIndexChanged += (_, _) =>
        {
            if (views.SelectedTab != shellPage || shellDocument == null || current == shellDocument) return;
            var tab = documents.TabPages.Cast<TabPage>().FirstOrDefault(candidate => candidate.Tag == shellDocument);
            if (tab != null) documents.SelectedTab = tab;
        };
        shellCanvas.WidgetSelected += key => SelectShellActor(key, true);
        shellCanvas.InputRequested += request => Safe(() => ForwardShellPointer(request));
        shellCanvas.LostFocus += (_, _) => Safe(ResetShellPointer);
        shellTree.AfterSelect += (_, e) => { if (!shellUpdating && e.Node.Tag is ShellActor actor) SelectShellActor(actor.Key, false); };
        shellTimer.Tick += async (_, _) => await PollShellAsync();
    }

    private void ConfigureShellExtensions()
    {
        using var dialog = new Form { Text = "Trusted Shell preview extensions", Width = 660, Height = 360, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.AddRange(shellExtensions.Cast<object>().ToArray());
        var hint = new Label { Dock = DockStyle.Top, Height = 68, Text = "Select built extension directories containing metadata.json and extension.js. They execute native JavaScript as your Linux user in the nested session, not a security sandbox. Only use trusted development copies. Restart the preview to apply changes." };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42 };
        var add = new Button { Text = "Add…" };
        var remove = new Button { Text = "Remove" };
        var accept = new Button { Text = "OK", DialogResult = DialogResult.OK };
        add.Click += (_, _) =>
        {
            using var folder = new FolderBrowserDialog { Description = "Choose a trusted built GNOME Shell 48 extension" };
            if (folder.ShowDialog(dialog) != DialogResult.OK) return;
            if (!File.Exists(Path.Combine(folder.SelectedPath, "metadata.json")) || !File.Exists(Path.Combine(folder.SelectedPath, "extension.js")))
            {
                MessageBox.Show(dialog, "The selected directory must contain metadata.json and extension.js.");
                return;
            }
            if (list.Items.Count >= 8) { MessageBox.Show(dialog, "At most eight extensions are supported."); return; }
            if (!list.Items.Contains(folder.SelectedPath)) list.Items.Add(folder.SelectedPath);
        };
        remove.Click += (_, _) => { if (list.SelectedIndex >= 0) list.Items.RemoveAt(list.SelectedIndex); };
        actions.Controls.AddRange([add, remove, accept]);
        dialog.Controls.Add(list);
        dialog.Controls.Add(hint);
        dialog.Controls.Add(actions);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        shellExtensions.Clear();
        shellExtensions.AddRange(list.Items.Cast<string>());
        if (shellSession != null) shellStatus.Text = "Restart Shell preview to apply extension changes.";
    }

    private bool IsShellStylesheet(string path) => ThemeAssignment(path) is { } assignment ? assignment.Engine is ThemeEngine.Shell or ThemeEngine.Gdm : shellStylesheets.Contains(path) ||
        path.Contains("gnome-shell", StringComparison.OrdinalIgnoreCase) || path.Contains("gdm", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(path).StartsWith("shell-preview", StringComparison.OrdinalIgnoreCase);

    private bool shellStarting;
    private int shellStartRevision;

    private async Task StartShellCanvasAsync(SourceDocument document)
    {
        if (shellStarting || projectClosing || projectSwitching || resourceMaintenance) return;
        using var consumer = PreviewConsumer();
        shellStarting = true;
        try
        {
            StopShellCanvas();
            var start = shellStartRevision;
            await AwaitShellShutdownsAsync();
            if (start != shellStartRevision || projectClosing || !open.Contains(document)) return;
            if (shellFreeze != null) shellFreeze.Checked = false;
            shellSession = new ShellPreviewSession(distribution.Text.Trim(), document.Path, document.Text, shellExtensions.ToArray(), Log, ThemeDrafts(), ThemeSassRoot(document.Path));
            shellDocument = document;
            shellStylesheets.Add(document.Path);
            revision++; // invalidate any in-flight GTK preview of this stylesheet
            shellLastFrame = DateTime.UtcNow;
            shellStatus.Text = "Starting isolated GNOME Shell 48… " + Path.GetFileName(document.Path);
            views.SelectedTab = shellPage;
            shellTimer.Start();
        }
        catch (Exception error) { Log("Shell startup: " + error.Message); }
        finally { shellStarting = false; }
    }

    private void StopShellCanvas()
    {
        shellStartRevision++;
        shellTimer.Stop();
        if (shellInteract != null) shellInteract.Checked = false;
        var session = shellSession;
        shellSession = null;
        shellDocument = null;
        if (session != null)
        {
            shellShutdowns.RemoveAll(task => task.IsCompletedSuccessfully);
            shellShutdowns.Add(ReleaseShellAsync(session));
        }
        shellFrame = null;
        shellSelection = null;
        shellTopology = null;
        shellNodes.Clear();
        shellTree.Nodes.Clear();
        shellProperties.SelectedObject = null;
        shellCanvas.SelectedKey = null;
        shellCanvas.SetFrame(null);
        shellStatus.Text = "No Shell session.";
    }

    private async Task PollShellAsync()
    {
        if (shellPolling || shellSession is not { } session || shellDocument is not { } document) return;
        shellPolling = true;
        try
        {
            if (session.HasExited)
            {
                StopShellCanvas();
                shellStatus.Text = "Nested Shell exited. Check Output for diagnostics.";
                return;
            }
            if (!string.Equals(session.SourcePath, document.Path, StringComparison.OrdinalIgnoreCase))
            {
                StopShellCanvas();
                shellStatus.Text = "Stylesheet path changed. Start a new session to resolve resources correctly.";
                return;
            }
            session.Heartbeat();
            if (shellLive) session.UpdateStyle(document.Text, drafts: ThemeDrafts(), sassRoot: ThemeSassRoot(document.Path), assetRevision: assetRevision);
            if (shellPaused) { shellStatus.Text = "Display frozen; CSS and session remain active."; return; }
            var result = await session.ReadFrameAsync();
            if (IsDisposed || session != shellSession) return;
            if (result != null && (shellFrame == null || result.Sequence > shellFrame.Sequence))
            {
                ApplyShellFrame(result);
                shellLastFrame = DateTime.UtcNow;
            }
            if (DateTime.UtcNow - shellLastFrame > TimeSpan.FromSeconds(15))
                shellStatus.Text = "No new native frames. Check Output and Wayland/GNOME Shell 48 compatibility.";
        }
        catch (Exception error)
        {
            if (session == shellSession && !IsDisposed) shellStatus.Text = "Shell preview: " + error.Message;
        }
        finally { shellPolling = false; }
    }

    private void ResetShellPointer()
    {
        if (shellSession is { } session && !session.HasExited) session.SendPointer("reset");
    }

    private void ForwardShellPointer(object request)
    {
        if (shellSession is not { } session || shellFrame is not { } snapshot || !shellCanvas.Interactive || shellPaused || DateTime.UtcNow - shellLastFrame > TimeSpan.FromSeconds(5)) return;
        var json = JsonSerializer.SerializeToElement(request);
        var kind = json.GetProperty("kind").GetString();
        if (kind is "key" or "text")
        {
            session.SendKey(kind, json.TryGetProperty("key", out var key) ? key.GetString() ?? "" : "",
                json.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "");
            return;
        }
        if (kind is not ("move" or "down" or "up" or "scroll")) return;
        var x = json.GetProperty("x").GetDouble();
        var y = json.GetProperty("y").GetDouble();
        var button = json.TryGetProperty("button", out var value) ? value.GetInt32() : 0;
        if (kind != "up" && (x < 0 || y < 0 || x >= snapshot.Width || y >= snapshot.Height)) return;
        session.SendPointer(kind, Math.Clamp(x, 0, snapshot.Width - 1) + snapshot.OriginX, Math.Clamp(y, 0, snapshot.Height - 1) + snapshot.OriginY, button);
    }

    private void ApplyShellFrame(ShellFrame result)
    {
        shellCanvas.SetFrame(result.ToRenderFrame());
        var old = shellFrame?.Root.Traverse().FirstOrDefault(actor => actor.Key == shellSelection);
        shellFrame = result;
        var actors = result.Root.Traverse().ToArray();
        var topology = string.Join("\n", actors.Select(actor => actor.Identity));
        if (topology != shellTopology)
        {
            var expanded = shellNodes.Values.Where(node => node.IsExpanded).Select(node => ((ShellActor)node.Tag!).Identity).ToHashSet();
            shellUpdating = true;
            shellTree.BeginUpdate();
            try
            {
                shellTree.Nodes.Clear();
                shellNodes.Clear();
                TreeNode Build(ShellActor actor)
                {
                    var node = new TreeNode(string.Join(" ", new[] { actor.Type, actor.Name, actor.Classes }.Where(value => !string.IsNullOrEmpty(value)))) { Tag = actor };
                    shellNodes.Add(actor.Key, node);
                    foreach (var child in actor.Children) node.Nodes.Add(Build(child));
                    return node;
                }
                var root = Build(result.Root);
                shellTree.Nodes.Add(root);
                root.Expand();
                foreach (var node in shellNodes.Values.Where(node => expanded.Contains(((ShellActor)node.Tag!).Identity))) node.Expand();
            }
            finally { shellTree.EndUpdate(); shellUpdating = false; }
            shellTopology = topology;
        }
        foreach (var actor in actors)
        {
            var node = shellNodes[actor.Key];
            node.Tag = actor;
            node.ForeColor = actor.Mapped && actor.Visible && actor.Opacity > 0 ? SystemColors.WindowText : SystemColors.GrayText;
        }
        // Do not silently reuse a path for a different actor after the scene changes.
        var selected = old == null ? null : actors.FirstOrDefault(actor => actor.Identity == old.Identity);
        SelectShellActor(selected?.Key, false);
        var pending = result.Applied == shellSession?.Revision ? "CSS applied" : $"CSS {result.Applied}/{shellSession?.Revision}";
        shellStatus.Text = $"{result.Scene} · {result.Width} × {result.Height} · {actors.Length} actors · {pending} ({result.StyleMode}) · {Path.GetFileName(shellDocument?.Path)}";
        if (!string.IsNullOrEmpty(result.Error)) shellStatus.Text += "\n" + result.Error;
        if (!string.IsNullOrEmpty(result.SceneError)) shellStatus.Text += "\nScene: " + result.SceneError;
        if (!string.IsNullOrEmpty(result.LayoutStatus)) shellStatus.Text += "\n" + result.LayoutStatus;
        if (!string.IsNullOrEmpty(result.InputError)) shellStatus.Text += "\nInput: " + result.InputError;
    }

    private void SelectShellActor(string? key, bool reveal)
    {
        shellSelection = key;
        shellCanvas.SelectedKey = key;
        shellCanvas.Invalidate();
        shellUpdating = true;
        try
        {
            if (key == null || !shellNodes.TryGetValue(key, out var node) || node.Tag is not ShellActor actor)
            {
                shellTree.SelectedNode = null;
                shellProperties.SelectedObject = null;
                return;
            }
            if (shellTree.SelectedNode != node) shellTree.SelectedNode = node;
            if (reveal) node.EnsureVisible();
            var model = new PropertyModel();
            foreach (var (name, value) in new[] { ("Type", actor.Type), ("Name", actor.Name), ("Classes", actor.Classes), ("Pseudo-classes", actor.Pseudo), ("Mapped", actor.Mapped.ToString()), ("Visible", actor.Visible.ToString()), ("Opacity", actor.Opacity.ToString()), ("X", actor.X.ToString("0.##")), ("Y", actor.Y.ToString("0.##")), ("Width", actor.Width.ToString("0.##")), ("Height", actor.Height.ToString("0.##")), ("Foreground", actor.Foreground), ("Background", actor.Background) })
                model.Add(name, "Native actor", "Read-only native St / Clutter measurement", () => value);
            shellProperties.SelectedObject = model;
        }
        finally { shellUpdating = false; }
    }

    private void EditShellStyle()
    {
        if (shellDocument is not { } document || shellSelection == null || !shellNodes.TryGetValue(shellSelection, out var node) || node.Tag is not ShellActor actor)
            throw new InvalidOperationException("Select a native actor first.");
        var selectors = actor.Selectors();
        if (selectors.Length == 0) throw new InvalidOperationException("This actor has no supported CSS class or name. Select a styled ancestor.");
        EditShellStyleRule(document, selectors, "Edit Shell style — " + actor.Type, false);
    }

    /// <summary>Edit a source rule for an actor or manually selected system appearance selector.</summary>
    private void EditShellStyleRule(SourceDocument document, string[] selectors, string title, bool editableSelector)
    {
        using var dialog = new Form { Text = title, Width = 560, Height = 320, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var selector = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = editableSelector ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList };
        selector.Items.AddRange(selectors);
        if (selectors.Length > 0) selector.SelectedIndex = 0;
        var property = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
        property.Items.AddRange(VisualCatalog.For(CssEngine.Shell).Select(p => p.Name).Cast<object>().ToArray());
        property.Text = "background-color";
        var value = new TextBox { Dock = DockStyle.Fill };
        var picker = new Button { Text = "Visual value editor…", Dock = DockStyle.Fill };
        var apply = new Button { Text = "Apply to source", DialogResult = DialogResult.OK, Dock = DockStyle.Fill };
        var hint = new Label { Text = "Edits the last unconditional exact rule, or creates a new rule. A class may style multiple actors. Native measurements are read-only. Save the CSS separately.", Dock = DockStyle.Fill };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(10) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 4; i++) table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        table.Controls.Add(new Label { Text = "Selector", Dock = DockStyle.Fill }, 0, 0); table.Controls.Add(selector, 1, 0);
        table.Controls.Add(new Label { Text = "Property", Dock = DockStyle.Fill }, 0, 1); table.Controls.Add(property, 1, 1);
        table.Controls.Add(new Label { Text = "Value", Dock = DockStyle.Fill }, 0, 2); table.Controls.Add(value, 1, 2);
        table.Controls.Add(picker, 1, 3); table.Controls.Add(hint, 0, 4); table.SetColumnSpan(hint, 2);
        table.Controls.Add(apply, 1, 5);
        dialog.Controls.Add(table);
        dialog.AcceptButton = apply;
        void LoadValue()
        {
            var rule = new Stylesheet(document).Rules.LastOrDefault(candidate => candidate.Selector == selector.Text && (candidate.Context?.Length ?? 0) == 0);
            value.Text = rule?.Declarations.LastOrDefault(candidate => candidate.Name == property.Text)?.Value ?? "";
        }
        selector.TextChanged += (_, _) => Safe(LoadValue);
        property.TextChanged += (_, _) => Safe(LoadValue);
        picker.Click += (_, _) =>
        {
            var initial = value.Text.Length == 0 ? VisualCssValue.DefaultValue(property.Text) : value.Text;
            var next = CssStructuredEditor.TryEdit(property.Text, initial, null, dialog);
            if (next != null) value.Text = next;
        };
        LoadValue();
        var snapshot = document.Text;
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            if (document.Text != snapshot) throw new InvalidOperationException("Stylesheet changed while the value editor was open.");
            if (string.IsNullOrWhiteSpace(value.Text)) throw new InvalidOperationException("Enter a CSS value.");
            document.EnsureUnchangedOnDisk();
            new Stylesheet(document).SetSelectorDeclaration(selector.Text, property.Text.Trim(), value.Text.Trim());
        }
    }

    private void SaveShellCapture()
    {
        if (shellFrame == null) throw new InvalidOperationException("No native Shell capture is available.");
        using var dialog = new SaveFileDialog { Filter = "PNG image|*.png", FileName = "shell-preview.png" };
        if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, Convert.FromBase64String(shellFrame.Png));
    }
}
