using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();
        ToolStripMenuItem Group(string name, params ToolStripMenuItem[] items)
        {
            var group = new ToolStripMenuItem(name);
            group.DropDownItems.AddRange(items);
            menu.Items.Add(group);
            return group;
        }
        ToolStripMenuItem Item(string name, Action action, Keys shortcut = Keys.None)
        {
            var item = new ToolStripMenuItem(name) { ShortcutKeys = shortcut };
            item.Click += (_, _) => Safe(action);
            return item;
        }
        Group("File", Item("New UI", NewUi, Keys.Control | Keys.N), Item("New CSS", NewCss), Item("New SVG", NewSvg), Item("New GResource manifest", NewResourceManifest), Item("Open file", OpenFile, Keys.Control | Keys.O), Item("Open repository", OpenFolder), Item("Reopen last repository", ReopenLastProject), Item("Save", () => Save(false), Keys.Control | Keys.S), Item("Save As", () => Save(true)), Item("Save all", SaveAll), Item("Close document", CloseDocument), Item("Exit", Close));
        Group("Project", Item("Preview profile / resource source directories", ConfigureProject), Item("Named preview profiles / import / export", ManageNamedPreviews), Item("Resource inventory / dependencies", OpenResourceWorkspace), Item("Refresh resource index", RefreshProjectIndex), Item("Compile and register project resources", () => _ = CompileProjectResourcesAsync()), Item("Reload selected clean document", ReloadProjectDocument));
        Group("Edit", Item("Undo", () => current?.Undo(), Keys.Control | Keys.Z), Item("Redo", () => current?.Redo(), Keys.Control | Keys.Y), Item("Rename widget ID…", RenameWidgetId), Item("Duplicate widget", Duplicate), Item("Delete widget", Delete), Item("Move up", () => Move(-1)), Item("Move down", () => Move(1)), Item("Copy widget XML", CopyWidget), Item("Paste widget XML", PasteWidget), Item("Reparent widget", ReparentWidget), Item("Add CSS class / rule", AddClassRule), Item("Wrap selection in horizontal box", () => WrapSelection("horizontal")), Item("Wrap selection in vertical box", () => WrapSelection("vertical")), Item("Unwrap selected box", UnwrapSelection));
        Group("Layout", Item("Edit selected grid cell / span", EditGridCell), Item("Insert or remove grid track", EditGridTrack), Item("Move selected child to slot", MoveChildSlot), Item("Responsive breakpoint editor", EditResponsiveBreakpoints), Item("Constraint layout editor", EditConstraintRules), Item("Visual constraint anchors", EditConstraintAnchors), Item("Responsive preview size", ResponsiveSize));
        Group("View", Item("Refresh preview", ScheduleRender, Keys.F5), Item("Design-time sample values", EditDesignData), Item("Toggle repository template expansion", ToggleTemplateExpansion), Item("Inspect template definitions", InspectTemplateSources), Item("Show selected popup / dialog", ShowSelectedPopup), Item("Clear popup scene", ClearPopupScene), Item("Control gallery", () => _ = OpenControlGalleryAsync()), Item("Widget factory sample", OpenGallery), Item("Preview toolbox control", PreviewControl), Item("Control state matrix", ShowGalleryMatrix), Item("Select preview state", ChooseGalleryState), Item("Toggle RTL preview", () => { rightToLeftPreview = !rightToLeftPreview; ScheduleRender(); }), Item("Zoom in", () => Zoom(.25f)), Item("Zoom out", () => Zoom(-.25f)), Item("Reset zoom", () => { canvas.Zoom = 1; canvas.Invalidate(); }));
        Group("Theme", Item("Theme project / installed themes", () => _ = ConfigureThemeProjectAsync()), Item("Validate theme package / dependencies", () => _ = ValidateThemeProjectAsync()), Item("Load preview stylesheet", LoadStyles), Item("Clear preview styles", () => { styles.Clear(); ScheduleRender(); }), Item("Add CSS rule", AddRule), Item("Add CSS declaration", AddDeclaration), Item("Edit selected color", EditColor), Item("Visual declaration editor", EditVisualDeclaration), Item("Animation keyframes / timeline", EditAnimation), Item("Design system settings", EditDesignRules), Item("Validate open documents", ValidateAll), Item("Validate repository", ValidateProject), Item("Design audit / repository corrections", OpenDesignAudit), Item("Inspect native design compliance", InspectNativeDesign), Item("Review current document corrections", CorrectDesign), Item("Preview provider order / priority", EditPreviewProviders), Item("Inspect selected widget cascade", () => _ = InspectCascadeAsync()), Item("Inspect native CSS node tree", () => _ = InspectNativeCssAsync()), Item("Theme token workspace", OpenTokenWorkspace), Item("Toggle preview variant filtering", ToggleVariantPreview), Item("Find selected token usages", FindTokenUses), Item("Compile SCSS preview", () => _ = CompileScssAsync()));
        Group("Tools", Item("Connect GTK renderer", () => _ = ConnectAsync()), Item("Start integrated Shell preview", LaunchShellPreview), Item("Desktop layout settings", OpenDesktopLayoutEditor), Item("Stop Shell preview", StopShellCanvas), Item("Inspect saved Shell actors", InspectShellActors), Item("System appearance / live VM", ShowVmCanvas), Item("Open VM / GDM reference capture", OpenReferenceCapture), Item("Shell / GDM preview guidance", ShellHelp));
        var workspace = Group("Workspace", Item("Show and dock all tools", panels.RestoreDocked), Item("Reset dock layout", panels.Reset), Item("Split source and preview", ToggleSplitView));
        var showTool = new ToolStripMenuItem("Show tool");
        foreach (var name in DockLayout.ToolNames) showTool.DropDownItems.Add(Item(name, () => panels.ShowPanel(name)));
        workspace.DropDownItems.Insert(0, showTool);
        Group("Visual QA", Item("Compare GTK3 / GTK4 or light / dark", () => _ = ComparePreviewAsync()), Item("Save preview baseline", SaveBaseline), Item("Compare against baseline", CompareBaseline), Item("Accessibility audit", AuditAccessibility), Item("Inspect native AT-SPI tree", () => _ = InspectAtspiAsync()), Item("Measure next focus indicator", () => _ = ProbeFocusAsync()), Item("Sample rendered pixel contrast", SampleRenderedContrast), Item("Qualify fractional Wayland scaling", () => _ = QualifyFractionalAsync()), Item("Display / text scale and contrast", ConfigurePreviewQuality), Item("Toggle focus overlay", ToggleFocusOverlay), Item("Focus next", () => _ = StepFocusAsync(false)), Item("Focus previous", () => _ = StepFocusAsync(true)), Item("Focus trace", ShowFocusTrace), Item("Text contrast calculator", ContrastCalculator), Item("Compare display sizes / text scale", () => _ = CompareQualityAsync()), Item("Run visual regression suite", () => _ = RunVisualSuiteAsync(false)), Item("Update visual suite baselines", () => _ = RunVisualSuiteAsync(true)));
        Group("Resources", Item("Edit GResource manifest", EditResourceManifest), Item("Select native GTK icon", () => _ = PickProjectIconAsync()), Item("Select project resource", PickProjectResource), Item("Register preview GResource", RegisterResources), Item("Load design adapters", LoadAdapters), Item("Load trusted native controls / layout managers", LoadNativeControls), Item("Configure Majoris native controls", ConfigureMajorisControls), Item("Open Majoris control fixture", OpenNativeControlFixture), Item("Toggle native visual samples", () => { nativeSamples = !nativeSamples; ScheduleRender(); }), Item("Qualify Majoris native controls", () => _ = QualifyMajorisControlsAsync()), Item("Clear native controls", ClearNativeControls), Item("Open SVG Designer", EditSvg), Item("Preview SVG", () => _ = PreviewSvgAsync()));
        Group("Help", Item("About", () => MessageBox.Show(this, "GNOME-Designer\nVisual GTK and GNOME theme editing\n.NET 11 / WinForms", Text)));
        return menu;
    }

    private ToolStrip BuildToolbar()
    {
        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        void Add(string name, Action action)
        {
            var button = new ToolStripButton(name);
            button.Click += (_, _) => Safe(action);
            bar.Items.Add(button);
        }
        Add("Open", OpenFile); Add("Save", () => Save(false)); Add("Undo", () => current?.Undo()); Add("Redo", () => current?.Redo());
        bar.Items.Add(new ToolStripSeparator());
        toolkit.Items.AddRange(["GTK 4", "GTK 3"]);
        toolkit.SelectedIndex = 0;
        scheme.Items.AddRange(["Light", "Dark"]);
        scheme.SelectedIndex = 0;
        bar.Items.AddRange([new ToolStripLabel("WSL"), distribution, toolkit, scheme, new ToolStripLabel("Size"), previewWidth, new ToolStripLabel("×"), previewHeight]);
        Add("Connect", () => _ = ConnectAsync()); Add("Render", ScheduleRender);
        bar.Items.Add(interactive);
        var liveButton = new ToolStripButton("Live") { Checked = true, CheckOnClick = true };
        liveButton.CheckedChanged += (_, _) => { live = liveButton.Checked; if (live) ScheduleRender(); };
        bar.Items.Add(liveButton);
        return bar;
    }

    private void WireEvents()
    {
        documents.SelectedIndexChanged += (_, _) => { if (!synchronizing && documents.SelectedTab?.Tag is SourceDocument doc) Activate(doc); };
        project.NodeMouseDoubleClick += (_, e) => { if (e.Node.Tag is string path && File.Exists(path)) Safe(() => OpenPath(path)); };
        search.TextChanged += (_, _) => FillToolbox();
        toolbox.DoubleClick += (_, _) => Safe(() => { if (toolbox.SelectedItem is string type) Insert(type, selection); });
        toolbox.MouseDown += (_, e) => { var i = toolbox.IndexFromPoint(e.Location); if (i >= 0) toolbox.SelectedIndex = i; };
        toolbox.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left && toolbox.SelectedItem is string type) toolbox.DoDragDrop(type, DragDropEffects.Copy); };
        outline.AfterSelect += (_, e) => { if (!synchronizing && e.Node.Tag is string key) SelectWidget(key); };
        outline.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.Text) == true ? DragDropEffects.Copy : DragDropEffects.None;
        outline.DragDrop += (_, e) => Safe(() => { if (e.Data?.GetData(DataFormats.Text) is string type) Insert(type, outline.GetNodeAt(outline.PointToClient(new Point(e.X, e.Y)))?.Tag as string); });
        canvas.WidgetSelected += key => { if (galleryType != null || !canvas.LayoutEditingEnabled) return; if (key != null && (ModifierKeys & Keys.Control) != 0) ToggleSelection(key); else SelectWidget(key); };
        canvas.WidgetDropped += (type, key, position, native) => Safe(() => DropWidget(type, key, position, native));
        canvas.CanMoveLayout = CanMoveLayoutWidget;
        canvas.LayoutMoveRequested += (key, dx, dy, end) => Safe(() => MoveLayoutWidget(key, dx, dy, end));
        canvas.ResizeRequested += (key, w, h) => Safe(() => { if (canvas.LayoutEditingEnabled && galleryType == null && ui?.FindKey(key) is { } node) { ui.SetProperties(node, new Dictionary<string, string> { ["width-request"] = w.ToString(), ["height-request"] = h.ToString() }); } });
        canvas.InputRequested += request => _ = ForwardInputAsync(request);
        rules.SelectedIndexChanged += (_, _) => { if (!synchronizing) { tokens.ClearSelected(); selectedRule = rules.SelectedIndex; ShowRule(); } };
        tokens.SelectedIndexChanged += (_, _) => { if (!synchronizing && tokens.SelectedIndex >= 0) ShowToken(); };
        sourceEditor.TextChanged += (_, _) => { if (!synchronizing && current != null) current.Change(sourceEditor.Text); };
        toolkit.SelectedIndexChanged += (_, _) => { if (!synchronizing) { catalog.Clear(); FillToolbox(); if (current != null && IsUi(current.Path)) RefreshDocument(); ScheduleRender(); } };
        scheme.SelectedIndexChanged += (_, _) => ScheduleRender();
        previewWidth.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ScheduleRender(); };
        previewHeight.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ScheduleRender(); };
        interactive.CheckedChanged += (_, _) => { canvas.Interactive = interactive.Checked; canvas.Invalidate(); };
        debounce.Tick += (_, _) => { debounce.Stop(); _ = RenderAsync(); };
    }

    private void Safe(Action action)
    {
        if (projectClosing || projectSwitching || resourceMaintenance) return;
        try { action(); } catch (Exception e) { Log(e.Message); MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
    private readonly object diagnosticLock = new();
    private readonly Queue<string> pendingDiagnostics = new();
    private bool diagnosticPosted;
    private int droppedDiagnostics;

    private void Log(string text)
    {
        if (IsDisposed || !IsHandleCreated) return;
        lock (diagnosticLock)
        {
            if (pendingDiagnostics.Count >= 128)
            {
                pendingDiagnostics.Dequeue();
                droppedDiagnostics++;
            }
            pendingDiagnostics.Enqueue(BoundedDiagnostics.LimitMessage(text));
            if (diagnosticPosted) return;
            diagnosticPosted = true;
        }
        try { BeginInvoke(new Action(FlushDiagnostics)); }
        catch (InvalidOperationException)
        {
            lock (diagnosticLock) { diagnosticPosted = false; pendingDiagnostics.Clear(); }
        }
    }

    private void FlushDiagnostics()
    {
        string[] messages;
        int dropped;
        lock (diagnosticLock)
        {
            messages = pendingDiagnostics.ToArray();
            pendingDiagnostics.Clear();
            dropped = droppedDiagnostics;
            droppedDiagnostics = 0;
            diagnosticPosted = false;
        }
        if (IsDisposed || messages.Length == 0) return;
        var batch = (dropped > 0 ? $"[{dropped} queued diagnostics dropped]\r\n" : "") + string.Join(Environment.NewLine, messages) + Environment.NewLine;
        var combined = output.Text + batch;
        var cut = BoundedDiagnostics.TrimPrefix(combined);
        output.Text = combined[cut..];
        output.SelectionStart = output.TextLength;
        output.ScrollToCaret();
        var last = messages[^1].Replace('\n', ' ').Replace('\r', ' ');
        status.Text = last.Length > 512 ? last[..512] + " …" : last;
    }
}
