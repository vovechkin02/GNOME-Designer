using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

/// <summary>Hosts the visual workspace and coordinates document and preview operations.</summary>
internal sealed partial class DesignerWindow : Form
{
    private readonly TreeView project = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly TreeView outline = new() { Dock = DockStyle.Fill, HideSelection = false, AllowDrop = true };
    private readonly ListBox toolbox = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new() { Dock = DockStyle.Top, PlaceholderText = "Find a control..." };
    private readonly PropertyGrid properties = new() { Dock = DockStyle.Fill, ToolbarVisible = true };
    private readonly ListBox rules = new() { Dock = DockStyle.Fill };
    private readonly ListBox tokens = new() { Dock = DockStyle.Fill };
    private readonly TextBox output = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly ListBox problems = new() { Dock = DockStyle.Fill };
    private readonly TabControl documents = new() { Dock = DockStyle.Top, Height = 30 };
    private readonly TabControl views = new() { Dock = DockStyle.Fill };
    private readonly TextBox sourceEditor = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsTab = true, AcceptsReturn = true, WordWrap = false, ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 11) };
    private readonly PreviewCanvas canvas = new() { Dock = DockStyle.Fill };
    private readonly PictureBox asset = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label assetInfo = new() { Dock = DockStyle.Top, Height = 40 };
    private readonly ToolStripStatusLabel status = new("Ready");
    private readonly ToolStripComboBox toolkit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 75 };
    private readonly ToolStripComboBox scheme = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 78 };
    private readonly ToolStripTextBox distribution = new() { Text = "Debian", Width = 90 };
    private readonly ToolStripTextBox previewWidth = new() { Text = "800", Width = 48 };
    private readonly ToolStripTextBox previewHeight = new() { Text = "600", Width = 48 };
    private readonly ToolStripButton interactive = new("Interact") { CheckOnClick = true };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 350 };
    private readonly List<SourceDocument> open = [];
    private readonly List<string> styles = [];
    private readonly DesignRules designRules;
    private readonly WorkspaceSettings settings;
    private readonly WorkspacePanels panels;
    private readonly HashSet<string> multiSelection = new();
    private string galleryState = "normal";
    private bool rightToLeftPreview;
    private bool galleryMatrix;
    private readonly List<string> resourceFiles = [];
    private readonly Dictionary<string, string> adapters = new();
    private NativeControl[] nativeControls = [];
    private int nativeControlRevision;
    private readonly Dictionary<string, WidgetType> catalog = new(StringComparer.Ordinal);
    private readonly string[] fallback = ["GtkWindow", "GtkBox", "GtkGrid", "GtkFixed", "GtkPaned", "GtkStack", "GtkNotebook", "GtkCenterBox", "GtkActionBar", "AdwToolbarView", "AdwNavigationView", "AdwNavigationPage", "AdwNavigationSplitView", "AdwOverlaySplitView", "AdwViewStack", "GtkOverlay", "GtkScrolledWindow", "GtkButton", "GtkToggleButton", "GtkLabel", "GtkEntry", "GtkSearchEntry", "GtkSwitch", "GtkCheckButton", "GtkScale", "GtkProgressBar", "GtkListBox", "GtkGridView", "GtkColumnView", "GtkImage", "GtkPicture", "GtkHeaderBar", "AdwApplicationWindow", "AdwHeaderBar", "AdwActionRow", "AdwPreferencesGroup", "AdwPreferencesPage", "AdwClamp"];
    private RendererClient? renderer;
    private string? rendererIdentity;
    private SourceDocument? current;
    private UiDocument? ui;
    private string? selection;
    private RenderFrame? frame;
    private bool synchronizing;
    private bool rendering;
    private bool renderPending;
    private bool live = true;
    private int revision;
    private int frameRevision = -1;
    private string? galleryType;
    private int selectedRule = -1;
    private string? rootFolder;

    public DesignerWindow()
    {
        try { settings = WorkspaceSettings.Load(); } catch (Exception) { settings = new(); }
        designRules = settings.Rules;
        var documentHost = new Panel { Dock = DockStyle.Fill };
        panels = new WorkspacePanels(this, documentHost);
        Text = "GNOME-Designer";
        Width = 1500;
        Height = 900;
        MinimumSize = new Size(950, 650);
        StartPosition = FormStartPosition.CenterScreen;
        var menu = BuildMenu();
        var toolbar = BuildToolbar();
        var statusBar = new StatusStrip();
        statusBar.Items.Add(status);
        var toolboxHost = new Panel { Dock = DockStyle.Fill };
        toolboxHost.Controls.Add(toolbox);
        toolboxHost.Controls.Add(search);
        var designPage = Page("Design", canvas);
        views.TabPages.Add(designPage);
        views.TabPages.Add(Page("Source", sourceEditor));
        var assetPage = Page("Asset", asset);
        assetPage.Controls.Add(assetInfo);
        asset.DoubleClick += (_, _) => Safe(EditSvg);
        views.TabPages.Add(assetPage);
        InitializeShellCanvas();
        InitializeVmCanvas();
        documentHost.Controls.Add(views);
        documentHost.Controls.Add(documents);
        panels.Register("Project", project);
        panels.Register("Toolbox", toolboxHost);
        panels.Register("Outline", outline);
        panels.Register("CSS rules", rules);
        panels.Register("Tokens", tokens);
        panels.Register("Properties", properties);
        panels.Register("Problems", problems);
        panels.Register("Output", output);
        Controls.Add(panels.Host);
        Controls.Add(statusBar);
        Controls.Add(toolbar);
        Controls.Add(menu);
        MainMenuStrip = menu;
        menu.Dock = DockStyle.Top;
        toolbar.Dock = DockStyle.Top;
        statusBar.Dock = DockStyle.Bottom;
        WireEvents();
        distribution.Text = settings.Distribution; toolkit.SelectedIndex = Math.Clamp(settings.Toolkit, 0, 1); scheme.SelectedIndex = Math.Clamp(settings.Scheme, 0, 1);
        previewWidth.Text = settings.Width; previewHeight.Text = settings.Height;
        Shown += (_, _) => Safe(() => panels.Initialize(settings));
        FillToolbox();
        FormClosing += OnClosing;
    }

    private static SplitContainer Split(Orientation orientation, int distance, int w, int h)
        => new() { Dock = DockStyle.Fill, Orientation = orientation, Size = new Size(w, h), SplitterDistance = distance, Panel1MinSize = 100, Panel2MinSize = 100 };
    private static TabPage Page(string title, Control child)
    {
        var page = new TabPage(title);
        page.Controls.Add(child);
        return page;
    }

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
        Group("File", Item("New UI", NewUi, Keys.Control | Keys.N), Item("New CSS", NewCss), Item("New SVG", NewSvg), Item("Open file", OpenFile, Keys.Control | Keys.O), Item("Open repository", OpenFolder), Item("Save", () => Save(false), Keys.Control | Keys.S), Item("Save As", () => Save(true)), Item("Save all", SaveAll), Item("Close document", CloseDocument), Item("Exit", Close));
        Group("Edit", Item("Undo", () => current?.Undo(), Keys.Control | Keys.Z), Item("Redo", () => current?.Redo(), Keys.Control | Keys.Y), Item("Duplicate widget", Duplicate), Item("Delete widget", Delete), Item("Move up", () => Move(-1)), Item("Move down", () => Move(1)), Item("Copy widget XML", CopyWidget), Item("Paste widget XML", PasteWidget), Item("Reparent widget", ReparentWidget), Item("Add CSS class / rule", AddClassRule), Item("Wrap selection in horizontal box", () => WrapSelection("horizontal")), Item("Wrap selection in vertical box", () => WrapSelection("vertical")), Item("Unwrap selected box", UnwrapSelection));
        Group("Layout", Item("Edit selected grid cell / span", EditGridCell), Item("Insert or remove grid track", EditGridTrack), Item("Move selected child to slot", MoveChildSlot));
        Group("View", Item("Refresh preview", ScheduleRender, Keys.F5), Item("Control gallery", OpenGallery), Item("Preview toolbox control", PreviewControl), Item("Control state matrix", ShowGalleryMatrix), Item("Select preview state", ChooseGalleryState), Item("Toggle RTL preview", () => { rightToLeftPreview = !rightToLeftPreview; ScheduleRender(); }), Item("Zoom in", () => Zoom(.25f)), Item("Zoom out", () => Zoom(-.25f)), Item("Reset zoom", () => { canvas.Zoom = 1; canvas.Invalidate(); }));
        Group("Theme", Item("Load preview stylesheet", LoadStyles), Item("Clear preview styles", () => { styles.Clear(); ScheduleRender(); }), Item("Add CSS rule", AddRule), Item("Add CSS declaration", AddDeclaration), Item("Edit selected color", EditColor), Item("Design system settings", EditDesignRules), Item("Validate open documents", ValidateAll), Item("Validate repository", ValidateProject), Item("Correct current spacing / radius / duration", CorrectDesign), Item("Preview provider order / priority", EditPreviewProviders), Item("Inspect selected widget cascade", () => _ = InspectCascadeAsync()), Item("Inspect native CSS node tree", () => _ = InspectNativeCssAsync()), Item("Theme token workspace", OpenTokenWorkspace), Item("Toggle preview variant filtering", ToggleVariantPreview), Item("Find selected token usages", FindTokenUses), Item("Compile SCSS preview", () => _ = CompileScssAsync()));
        Group("Tools", Item("Connect GTK renderer", () => _ = ConnectAsync()), Item("Start integrated Shell preview", LaunchShellPreview), Item("Stop Shell preview", StopShellCanvas), Item("Inspect saved Shell actors", InspectShellActors), Item("System appearance / live VM", ShowVmCanvas), Item("Open VM / GDM reference capture", OpenReferenceCapture), Item("Shell / GDM preview guidance", ShellHelp));
        var workspace = Group("Workspace", Item("Show and dock all tools", panels.RestoreDocked), Item("Reset dock layout", panels.Reset), Item("Split source and preview", ToggleSplitView));
        var showTool = new ToolStripMenuItem("Show tool");
        foreach (var name in DockLayout.ToolNames) showTool.DropDownItems.Add(Item(name, () => panels.ShowPanel(name)));
        workspace.DropDownItems.Insert(0, showTool);
        Group("Visual QA", Item("Compare GTK3 / GTK4 or light / dark", () => _ = ComparePreviewAsync()), Item("Save preview baseline", SaveBaseline), Item("Compare against baseline", CompareBaseline), Item("Accessibility audit", AuditAccessibility), Item("Inspect native AT-SPI tree", () => _ = InspectAtspiAsync()), Item("Measure next focus indicator", () => _ = ProbeFocusAsync()), Item("Sample rendered pixel contrast", SampleRenderedContrast), Item("Qualify fractional Wayland scaling", () => _ = QualifyFractionalAsync()), Item("Display / text scale and contrast", ConfigurePreviewQuality), Item("Toggle focus overlay", ToggleFocusOverlay), Item("Focus next", () => _ = StepFocusAsync(false)), Item("Focus previous", () => _ = StepFocusAsync(true)), Item("Focus trace", ShowFocusTrace), Item("Text contrast calculator", ContrastCalculator), Item("Compare display sizes / text scale", () => _ = CompareQualityAsync()), Item("Run visual regression suite", () => _ = RunVisualSuiteAsync(false)), Item("Update visual suite baselines", () => _ = RunVisualSuiteAsync(true)));
        Group("Resources", Item("Register preview GResource", RegisterResources), Item("Load design adapters", LoadAdapters), Item("Load trusted native controls / layout managers", LoadNativeControls), Item("Configure Majoris native controls", ConfigureMajorisControls), Item("Open Majoris control fixture", OpenNativeControlFixture), Item("Toggle native visual samples", () => { nativeSamples = !nativeSamples; ScheduleRender(); }), Item("Qualify Majoris native controls", () => _ = QualifyMajorisControlsAsync()), Item("Clear native controls", ClearNativeControls), Item("Open SVG Designer", EditSvg), Item("Preview SVG", () => _ = PreviewSvgAsync()));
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
        try { action(); } catch (Exception e) { Log(e.Message); MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
    private void Log(string text)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(() => Log(text))); } catch (InvalidOperationException) { } return; }
        output.AppendText(text + Environment.NewLine);
        status.Text = text.Replace('\n', ' ').Replace('\r', ' ');
    }
    private static bool IsUi(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ui" or ".glade";
    private static bool IsCss(string path) => Path.GetExtension(path).ToLowerInvariant() is ".css" or ".scss";
    private void NewUi() => AddDocument(new SourceDocument("untitled.ui", "<interface>\n  " + (toolkit.SelectedIndex == 1 ? "<requires lib=\"gtk+\" version=\"3.24\"/>" : "<requires lib=\"gtk\" version=\"4.0\"/>") + "\n  <object class=\"GtkWindow\" id=\"window\">\n    <child><object class=\"GtkBox\" id=\"content\"><property name=\"orientation\">vertical</property></object></child>\n  </object>\n</interface>\n"));
    private void NewCss() => AddDocument(new SourceDocument("untitled.css", "/* GNOME-Designer stylesheet */\nbutton {\n    border-radius: 8px;\n}\n"));
    private void NewSvg()
    {
        AddDocument(new SourceDocument("untitled.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"128\" height=\"128\" viewBox=\"0 0 128 128\">\n</svg>\n"));
        EditSvg();
    }
    private void OpenFile()
    {
        using var dialog = new OpenFileDialog { Filter = "Design files|*.ui;*.glade;*.css;*.scss;*.svg;*.png;*.jpg;*.webp;*.gresource.xml;*.otf;*.ttf|All files|*.*", Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) foreach (var path in dialog.FileNames) OpenPath(path);
    }
    private void OpenFolder()
    {
        using var dialog = new FolderBrowserDialog();
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        rootFolder = dialog.SelectedPath;
        project.Nodes.Clear();
        var root = project.Nodes.Add(Path.GetFileName(rootFolder));
        Populate(root, rootFolder, 0);
        root.Expand();
    }
    private static void Populate(TreeNode parent, string folder, int depth)
    {
        if (depth > 20) return;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(folder).Order())
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.') || name is "bin" or "obj" or "build" or "node_modules" || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                var child = new TreeNode(name);
                Populate(child, dir, depth + 1);
                if (child.Nodes.Count > 0) parent.Nodes.Add(child);
            }
            foreach (var file in Directory.EnumerateFiles(folder).Order())
                if (IsUi(file) || IsCss(file) || Path.GetExtension(file).ToLowerInvariant() is ".svg" or ".png" or ".jpg" or ".webp" or ".xml" or ".ttf" or ".otf" or ".vala" or ".js" || Path.GetFileName(file) == "meson.build")
                    parent.Nodes.Add(new TreeNode(Path.GetFileName(file)) { Tag = file });
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }
    private void OpenPath(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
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
        if (shellDocument == doc || (shellDocument == null && IsCss(doc.Path) && IsShellStylesheet(doc.Path))) views.SelectedTab = shellPage;
        else views.SelectedIndex = IsUi(doc.Path) || IsCss(doc.Path) ? 0 : 1;
        RefreshDocument();
        ScheduleRender();
    }
    private void DocumentChanged(object? sender, EventArgs e)
    {
        if (sender is not SourceDocument doc) return;
        foreach (TabPage tab in documents.TabPages) if (tab.Tag == doc) tab.Text = Path.GetFileName(doc.Path) + (doc.IsDirty ? " *" : "");
        if (doc == current)
        {
            canvas.LayoutEditingEnabled = false;
            canvas.Invalidate();
            revision++;
            // Defer refresh until a PropertyGrid edit has returned to the message loop.
            BeginInvoke(new Action(() => { if (current == doc) RefreshDocument(); if (live) ScheduleRender(); }));
        }
        else if (styles.Contains(doc.Path) && live) ScheduleRender();
    }
    private void RefreshDocument()
    {
        synchronizing = true;
        try
        {
            ui = null;
            outline.Nodes.Clear(); rules.Items.Clear(); tokens.Items.Clear(); properties.SelectedObject = null;
            if (current == null) { sourceEditor.Clear(); canvas.SelectedKey = null; canvas.SelectedKeys = []; return; }
            if (sourceEditor.Text != current.Text) sourceEditor.Text = current.Text;
            sourceEditor.ReadOnly = !IsUi(current.Path) && !IsCss(current.Path) && Path.GetExtension(current.Path) != ".svg";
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
                if (rules.Items.Count > 0) { selectedRule = Math.Clamp(selectedRule, 0, rules.Items.Count - 1); rules.SelectedIndex = selectedRule; ShowRule(); }
            }
            ValidateAll();
        }
        catch (Exception e) { problems.Items.Add(e.Message); }
        finally { synchronizing = false; }
    }
    private void Save(bool saveAs)
    {
        if (current == null) return;
        SaveDocument(current, saveAs);
    }
    private void SaveDocument(SourceDocument doc, bool saveAs)
    {
        if (IsUi(doc.Path)) _ = new UiDocument(doc);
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
        open.Remove(closing);
        documents.TabPages.Remove(documents.TabPages.Cast<TabPage>().First(p => p.Tag == closing));
        if (open.Count == 0) { current = null; frame = null; multiSelection.Clear(); RefreshDocument(); canvas.SetFrame(null); }
    }
    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (!CanCloseVm()) { e.Cancel = true; return; }
        try { foreach (var doc in open) if (!ConfirmClose(doc)) { e.Cancel = true; return; } }
        catch (Exception error) { Log(error.Message); e.Cancel = true; return; }
        settings.Distribution = distribution.Text; settings.Toolkit = toolkit.SelectedIndex; settings.Scheme = scheme.SelectedIndex;
        settings.Width = previewWidth.Text; settings.Height = previewHeight.Text; settings.Docking = panels.Snapshot(); settings.Floating = new(); settings.DockLocations = new(); settings.Splitters = new();
        try { settings.Save(); } catch (Exception error) { Log(error.Message); }
        StopShellCanvas();
        StopVmCanvas();
        shellTimer.Dispose();
        debounce.Stop();
        if (renderer != null) _ = renderer.DisposeAsync();
        panels.Shutdown();
    }

    private void FillToolbox()
    {
        var types = (catalog.Count > 0 ? catalog.Keys.AsEnumerable() : fallback.AsEnumerable()).Concat(adapters.Keys).Distinct().Order().ToArray();
        toolbox.Items.Clear();
        toolbox.Items.AddRange(types.Where(t => t.Contains(search.Text, StringComparison.OrdinalIgnoreCase)).Cast<object>().ToArray());
    }
    private void SelectWidget(string? key)
    {
        if (key == null || ui?.FindKey(key) == null) return;
        if (galleryType != null) { galleryType = null; galleryMatrix = false; ScheduleRender(); }
        var previousRoot = RootKey(selection);
        selection = key;
        multiSelection.Clear(); multiSelection.Add(key); canvas.SelectedKeys = multiSelection.ToArray();
        if (RootKey(selection) != previousRoot) ScheduleRender();
        synchronizing = true;
        try { foreach (var node in AllNodes(outline.Nodes)) if ((string?)node.Tag == key) { outline.SelectedNode = node; break; } ShowWidget(); }
        finally { synchronizing = false; }
    }
    private string? RootKey(string? key)
    {
        if (key == null || ui?.FindKey(key) is not { } node) return null;
        return ui.KeyOf(node.Ancestors().Where(UiDocument.IsObject).LastOrDefault() ?? node);
    }
    private static IEnumerable<TreeNode> AllNodes(TreeNodeCollection nodes)
    {
        foreach (TreeNode node in nodes) { yield return node; foreach (var child in AllNodes(node.Nodes)) yield return child; }
    }
    private void ShowWidget()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        canvas.SelectedKey = selection; canvas.SelectedKeys = multiSelection.ToArray(); canvas.Invalidate();
        if (multiSelection.Count > 1) { ShowBatchProperties(); return; }
        var model = new PropertyModel();
        model.Add("ID", "Identity", "Builder ID (read-only to preserve application references)", () => UiDocument.IdOf(node));
        model.Add("Class", "Identity", "GTK type", () => UiDocument.TypeOf(node));
        model.Add("CSS classes", "Styles", "Space-separated style classes", () => string.Join(" ", UiDocument.Classes(node)), value => ui.SetClasses(node, value));
        var listed = new HashSet<string>();
        var kind = UiDocument.EffectiveType(node);
        AddAccessibilityProperties(model, node, kind);
        if (catalog.TryGetValue(catalog.ContainsKey(kind) ? kind : adapters.GetValueOrDefault(kind, kind), out var metadata))
            foreach (var p in metadata.Properties)
            {
                var scalar = p.Type is "gboolean" or "gchararray" or "gint" or "guint" or "gdouble" or "gfloat" or "glong" or "gulong" or "gint64" or "guint64" || p.Choices.Length > 0;
                var references = ui.Objects.Where(o => IsAssignable(UiDocument.EffectiveType(o), p.Type) && UiDocument.IdOf(o).Length > 0 && o != node).Select(UiDocument.IdOf).ToArray();
                if (p.Name is "action-name" or "action-target" or "application" or "css-classes" or "session") continue;
                listed.Add(p.Name);
                var choices = p.Type == "gboolean" ? new[] { "true", "false" } : scalar ? p.Choices : references;
                var existing = node.Elements("property").FirstOrDefault(prop => (string?)prop.Attribute("name") == p.Name);
                var editable = (p.Writable || p.ConstructOnly) && (scalar || references.Length > 0) && (existing == null || !existing.HasElements && !existing.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")));
                model.Add(p.Name, Category(p.Name), p.Description + (p.Minimum.Length > 0 ? $" Range: {p.Minimum} to {p.Maximum}." : "") + (p.ConstructOnly ? " Construct-only." : ""), () => UiDocument.Get(node, p.Name) ?? p.Default, editable ? value => { ValidateRange(p, value); ui.Set(node, p.Name, value); } : null, choices, p.Default);
            }
        foreach (var prop in node.Elements("property"))
        {
            var name = (string?)prop.Attribute("name") ?? "";
            if (!listed.Add(name) || name == "") continue;
            var editable = !prop.HasElements && !prop.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")) && name is not ("action-name" or "application" or "action-target" or "session");
            model.Add(name, Category(name), "Existing XML property", () => prop.Value, editable ? value => ui.Set(node, name, value) : null);
        }
        var pageFields = ContainerLayout.PageFields(kind);
        foreach (var field in pageFields)
            if (listed.Add(field.Name))
            {
                var property = node.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == field.Name);
                var editable = property == null || !property.HasElements && !property.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-", StringComparison.Ordinal));
                model.Add(field.Name, "Page metadata", "Page presentation property", () => UiDocument.Get(node, field.Name) ?? field.Default, editable ? value => { ContainerLayout.Validate(field, value); ui.Set(node, field.Name, value); } : null, field.Choices, field.Default);
            }
        foreach (var name in pageFields.Count == 0 && kind != "GtkNotebookPage" ? new[] { "width-request", "height-request", "margin-start", "margin-end", "margin-top", "margin-bottom", "halign", "valign", "hexpand", "vexpand", "visible", "sensitive" } : Array.Empty<string>())
            if (listed.Add(name)) model.Add(name, Category(name), "Common widget property; verify against the target toolkit", () => UiDocument.Get(node, name) ?? "", value => ui.Set(node, name, value), name is "halign" or "valign" ? ["fill", "start", "end", "center", "baseline"] : name is "visible" or "sensitive" or "hexpand" or "vexpand" ? ["true", "false"] : null);
        if (ui.ChildSlot(node) is { } childSlot) model.Add("Slot", "Container layout", "Current source slot; change using the Layout menu", () => childSlot);
        foreach (var field in ui.LayoutFields(node))
            model.Add("Child " + field.Name, "Container layout", "Container-specific child property", () => ui.GetLayout(node, field), value => ui.SetLayout(node, field.Name, value), field.Choices, field.Default);
        if (frameRevision == revision && frame?.Widgets.FirstOrDefault(w => w.Key == selection) is { } geometry)
        {
            if (geometry.LayoutEvidence is { } layoutEvidence)
            {
                model.Add("Layout manager", "Native child layout", "Actual GTK4 layout manager type", () => layoutEvidence.ManagerType);
                model.Add("Layout child type", "Native child layout", "Actual GTK4 layout-child type", () => layoutEvidence.ChildType);
                var document = ui;
                var evidenceRevision = revision;
                foreach (var field in document.NativeLayoutFields(node, layoutEvidence))
                    model.Add("Native child " + field.Name, "Native child layout", field.Description + " (observed: " + field.Observed + ")", () => document.GetNativeLayout(node, field), field.Editable ? value =>
                    {
                        if (ui != document || frameRevision != evidenceRevision || revision != evidenceRevision) throw new InvalidOperationException("Refresh the native layout evidence before editing.");
                        document.SetNativeLayout(node, layoutEvidence, field.Name, value);
                    } : null, field.Type == "gboolean" ? ["true", "false"] : field.Choices, field.Default);
            }
            if (!string.IsNullOrEmpty(geometry.NativeOrigin)) model.Add("Native origin", "Computed", "Registered native GType provider", () => geometry.NativeOrigin);
            foreach (var pair in geometry.NativeValues ?? new Dictionary<string, string>()) model.Add("Native " + pair.Key, "Computed", "Observed native visual property", () => pair.Value);
            model.Add("Allocated width", "Computed", "Native allocated size", () => geometry.Width.ToString("0.##"));
            model.Add("Allocated height", "Computed", "Native allocated size", () => geometry.Height.ToString("0.##"));
            model.Add("Runtime CSS classes", "Computed", "Classes reported by GTK", () => string.Join(" ", geometry.Classes));
            model.Add("Foreground", "Computed", "Native style context foreground", () => geometry.Foreground);
            model.Add("Font", "Computed", "Native Pango font description", () => geometry.Font);
            model.Add("State", "Computed", "Native widget state flags", () => geometry.State);
            if (geometry.Accessibility is { } accessible)
            {
                model.Add("Runtime role", "Accessibility (preview)", "Native GTK/ATK role", () => accessible.Role);
                model.Add("Name / hint", "Accessibility (preview)", accessible.NameOrigin, () => accessible.Name);
                model.Add("Description / hint", "Accessibility (preview)", accessible.NameOrigin, () => accessible.Description);
                model.Add("Labeling relations", "Accessibility (preview)", "Native ATK or source labeling relations", () => string.Join(", ", accessible.Relations ?? []));
                model.Add("Focusable", "Accessibility (preview)", "Native direct focus eligibility", () => accessible.Focusable.ToString());
                model.Add("Focused", "Accessibility (preview)", "Native focus, including internal target mapping", () => (geometry.Key == frame.Quality?.FocusKey).ToString());
            }
            foreach (var entry in geometry.ComputedStyle ?? new Dictionary<string, string>())
                model.Add("CSS " + entry.Key, "Computed", "Native GtkStyleContext value", () => entry.Value);
        }
        properties.SelectedObject = model;
    }
    private static string Category(string name) => name.StartsWith("margin") || name.Contains("spacing") || name.Contains("align") || name.Contains("expand") || name.Contains("width") || name.Contains("height") || name == "orientation" ? "Layout" : name.Contains("accessible") || name.Contains("tooltip") ? "Accessibility" : "Appearance";
    private void Insert(string type, string? key, int? position = null)
    {
        if (ui == null) { PreviewControl(); return; }
        var model = ui;
        var parent = key == null ? null : model.FindKey(key);
        while (parent != null && (!ContainerLayout.CanContain(model.IsGtk3, UiDocument.EffectiveType(parent)) || UiDocument.EffectiveType(parent) == "GtkButton" && UiDocument.Get(parent, "label") != null)) parent = UiDocument.ParentOf(parent);
        ChildPlacement? placement = null;
        if (parent != null && !ChoosePlacement(parent, out placement)) return;
        multiSelection.Clear(); selection = model.Add(type, parent, position, placement);
        RefreshDocument();
    }
    private void Duplicate() { if (ui != null && selection != null && ui.FindKey(selection) is { } node) { multiSelection.Clear(); selection = ui.Duplicate(node); RefreshDocument(); } }
    private void Delete() { if (ui != null && selection != null && ui.FindKey(selection) is { } node && MessageBox.Show(this, "Remove selected widget and its children? Existing code references are not updated.", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) { ui.Delete(node); multiSelection.Clear(); selection = null; RefreshDocument(); } }
    private void Move(int direction) { if (ui != null && selection != null && ui.FindKey(selection) is { } node) { multiSelection.Clear(); ui.Move(node, direction); selection = ui.KeyOf(node); RefreshDocument(); } }
    private void CopyWidget() { if (ui != null && selection != null && ui.FindKey(selection) is { } node) Clipboard.SetText(node.ToString()); }
    private void PasteWidget()
    {
        if (ui == null) return;
        var text = Clipboard.GetText();
        if (text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)) throw new FormatException("DTD is not allowed.");
        var element = XElement.Parse(text, LoadOptions.PreserveWhitespace);
        multiSelection.Clear(); selection = ui.Paste(element, selection == null ? null : ui.FindKey(selection));
        RefreshDocument();
    }
    private void ReparentWidget()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        var model = ui;
        var candidates = model.Objects.Where(n => n != node && !n.Ancestors().Contains(node) && ContainerLayout.CanContain(model.IsGtk3, UiDocument.EffectiveType(n))).ToArray();
        using var dialog = new Form { Text = "Move widget to container", Width = 540, Height = 430, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.AddRange(candidates.Select(n => (object)(UiDocument.TypeOf(n) + " · " + UiDocument.IdOf(n))).ToArray());
        var button = new Button { Text = "Move", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(list); dialog.Controls.Add(button); dialog.AcceptButton = button;
        if (dialog.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0)
        {
            var target = candidates[list.SelectedIndex];
            if (!ChoosePlacement(target, out var placement, UiDocument.ParentOf(node) == target && UiDocument.EffectiveType(target) == "GtkGrid" ? model.GetGridPlacement(node) : null, UiDocument.ParentOf(node) == target ? model.KeyOf(node) : null)) return;
            multiSelection.Clear(); selection = model.Reparent(node, target, placement);
            RefreshDocument();
        }
    }
    private void AddClassRule()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        var name = Ask("CSS class", "custom-class");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_-]*$")) throw new ArgumentException("Invalid CSS class name.");
        ui.SetClasses(node, string.Join(" ", UiDocument.Classes(node).Append(name)));
        var target = open.FirstOrDefault(d => IsCss(d.Path));
        if (target != null) new Stylesheet(target).AddRule("." + name);
    }
    private void LoadStyles()
    {
        using var dialog = new OpenFileDialog { Filter = "GTK CSS|*.css", Multiselect = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (var path in dialog.FileNames) if (!styles.Contains(path)) styles.Add(path);
        ScheduleRender();
    }
    private void ShowRule()
    {
        if (current == null || !IsCss(current.Path) || selectedRule < 0) return;
        var css = new Stylesheet(current);
        if (selectedRule >= css.Rules.Count) return;
        var rule = css.Rules[selectedRule];
        var model = new PropertyModel();
        model.Add("Selector", "Identity", "CSS selector", () => rule.Selector);
        var index = 0;
        foreach (var declaration in rule.Declarations)
        {
            var name = declaration.Name;
            var display = rule.Declarations.Count(d => d.Name == name) > 1 ? $"{name} ({++index})" : name;
            model.Add(display, Category(name), "Raw GTK CSS value", () => declaration.Value, value => css.Set(declaration, value), VisualCatalog.Choices(name));
        }
        properties.SelectedObject = model;
    }
    private void ShowToken()
    {
        if (current == null || !IsCss(current.Path) || tokens.SelectedIndex < 0) return;
        var css = new Stylesheet(current);
        var token = css.Tokens[tokens.SelectedIndex];
        var model = new PropertyModel();
        model.Add("Name", "Token", "Named CSS color or custom property", () => token.Name);
        model.Add("Value", "Token", "CSS token value", () => token.Value, value => css.Set(token, value));
        properties.SelectedObject = model;
    }
    private void AddRule()
    {
        if (current == null || !IsCss(current.Path)) return;
        var value = Ask("CSS selector", "button.suggested-action");
        if (value != null) new Stylesheet(current).AddRule(value);
    }
    private void AddDeclaration()
    {
        if (current == null || !IsCss(current.Path) || selectedRule < 0) return;
        var css = new Stylesheet(current);
        var name = PickCssProperty();
        if (name == null) return;
        var value = Ask("CSS value", "#6366F1");
        if (value != null) css.AddDeclaration(css.Rules[selectedRule], name, value);
    }
    private void EditColor()
    {
        if (current == null || !IsCss(current.Path)) return;
        var css = new Stylesheet(current);
        var token = tokens.SelectedIndex >= 0 ? css.Tokens[tokens.SelectedIndex] : null;
        var declaration = token == null && selectedRule >= 0 ? css.Rules[selectedRule].Declarations.FirstOrDefault(d => d.Name == properties.SelectedGridItem?.Label) : null;
        if (token == null && declaration == null) return;
        using var dialog = new ColorDialog { FullOpen = true };
        try { dialog.Color = ColorTranslator.FromHtml(token?.Value ?? declaration!.Value); } catch (Exception) { }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var value = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        if (token != null) css.Set(token, value); else css.Set(declaration!, value);
    }
    private string? Ask(string title, string value)
    {
        using var dialog = new Form { Text = title, Width = 480, Height = 150, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var box = new TextBox { Dock = DockStyle.Top, Text = value };
        var button = new Button { Text = "OK", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(box); dialog.Controls.Add(button); dialog.AcceptButton = button;
        return dialog.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }
    private void EditDesignRules()
    {
        using var dialog = new Form { Text = "Design system rules", Width = 560, Height = 440, StartPosition = FormStartPosition.CenterParent };
        var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = designRules };
        dialog.Controls.Add(grid);
        dialog.ShowDialog(this);
        ValidateAll();
    }
    private void ValidateAll()
    {
        problems.Items.Clear();
        foreach (var doc in open)
        {
            try { foreach (var problem in designRules.Check(doc)) problems.Items.Add(Path.GetFileName(doc.Path) + ": " + problem); }
            catch (Exception e) { problems.Items.Add(Path.GetFileName(doc.Path) + ": " + e.Message); }
        }
    }
    private void ValidateProject()
    {
        ValidateAll();
        if (rootFolder == null) return;
        foreach (var node in AllNodes(project.Nodes))
        {
            if (node.Tag is not string path || (!IsUi(path) && !IsCss(path)) || open.Any(d => d.Path == path)) continue;
            try { foreach (var problem in designRules.Check(SourceDocument.Open(path))) problems.Items.Add(Path.GetFileName(path) + ": " + problem); }
            catch (Exception e) { problems.Items.Add(path + ": " + e.Message); }
        }
    }
    private void OpenGallery()
    {
        galleryType = null; galleryMatrix = false; galleryState = "normal";
        if (current == null || !IsCss(current.Path)) OpenPath(Path.Combine(AppContext.BaseDirectory, "samples", "widget-gallery.ui"));
        else { views.SelectedIndex = 0; ScheduleRender(); }
    }
    private void PreviewControl()
    {
        if (toolbox.SelectedItem is not string type) return;
        galleryType = type; galleryMatrix = false; galleryState = "normal";
        views.SelectedIndex = 0;
        ScheduleRender();
    }
    private void Zoom(float delta) { canvas.Zoom = Math.Clamp(canvas.Zoom + delta, .25f, 3f); canvas.Invalidate(); }
    private void LaunchShellPreview()
    {
        if (current == null || !current.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || !Path.IsPathRooted(current.Path) || !File.Exists(current.Path))
            throw new InvalidOperationException("Open an existing GNOME Shell CSS file first. Unsaved edits can be previewed.");
        if (MessageBox.Show(this, "Start a disposable nested GNOME Shell 48 preview? Native screenshots of this nested desktop are transferred to Windows. Use a trusted development environment and stylesheet; do not open private content in the preview. The parent desktop theme is not changed.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        StartShellCanvas(current);
    }
    private void ShellHelp() => MessageBox.Show(this, "The GNOME Shell tab captures and inspects a separate native GNOME Shell 48 session. Use the scene toolbar or interact with the external nested window. GTK cannot render St or GDM; use Tools > System appearance / live VM for real login and lock-screen captures in a provisioned disposable guest. See docs/PREVIEW.md.", Text);

    private void ScheduleRender()
    {
        revision++;
        canvas.LayoutEditingEnabled = false;
        canvas.Invalidate();
        debounce.Stop();
        debounce.Start();
    }
    private async Task<RendererClient> GetRendererAsync()
    {
        var identity = distribution.Text.Trim() + ":" + toolkit.SelectedIndex + ":" + nativeControlRevision + ":" + DisplayScale + ":" + settings.PreviewHighContrast;
        if (renderer != null && rendererIdentity == identity) return renderer;
        if (renderer != null) await renderer.DisposeAsync();
        renderer = new RendererClient(distribution.Text.Trim(), toolkit.SelectedIndex == 1 ? 3 : 4, DisplayScale, settings.PreviewHighContrast);
        rendererIdentity = identity;
        renderer.Diagnostic += Log;
        catalog.Clear();
        return renderer;
    }
    private async Task ConnectAsync()
    {
        if (rendering) { renderPending = true; return; }
        rendering = true;
        try
        {
            status.Text = "Connecting to WSL...";
            var client = await GetRendererAsync();
            var types = await client.RequestAsync<WidgetType[]>(new { method = "catalog", nativeControls });
            catalog.Clear();
            foreach (var type in types) catalog[type.Name] = type;
            FillToolbox();
            ShowWidget();
            Log($"Connected: {types.Length} native widget types.");
        }
        catch (Exception e) { Log("Renderer: " + e.Message); }
        finally { rendering = false; renderPending = false; ScheduleRender(); }
    }
    private async Task RenderAsync()
    {
        if (rendering) { renderPending = true; return; }
        if (current == null && galleryType == null) return;
        if (galleryType == null && current != null && !IsUi(current.Path) && !IsCss(current.Path)) return;
        if (galleryType == null && current != null && IsShellStylesheet(current.Path)) return;
        rendering = true;
        var version = revision;
        try
        {
            var client = await GetRendererAsync();
            if (catalog.Count == 0)
            {
                var types = await client.RequestAsync<WidgetType[]>(new { method = "catalog", nativeControls });
                foreach (var type in types) catalog[type.Name] = type;
                FillToolbox();
            }
            var gtk3 = toolkit.SelectedIndex == 1;
            var previewDoc = current != null && IsUi(current.Path) ? current : open.LastOrDefault(d => IsUi(d.Path));
            var xml = galleryType != null ? (galleryMatrix ? GalleryDocuments.Matrix(galleryType, gtk3) : SingleWidgetXml(galleryType, gtk3)) : previewDoc?.Text ?? (gtk3 ? SingleWidgetXml("GtkButton", true) : File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "widget-gallery.ui")));
            var activeStyles = PreviewThemeSheets(scheme.SelectedIndex == 1);
            var cascadeSources = new CssSourceIndex(activeStyles);
            if (current != null && Path.GetExtension(current.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase)) Log("Use Theme > Compile SCSS preview to produce a separate CSS file.");
            status.Text = "Rendering native GTK...";
            var result = await client.RequestAsync<RenderFrame>(new { method = "render", xml, rootKey = galleryType == null && previewDoc == current ? RootKey(selection) : null, styles = activeStyles, resources = resourceFiles.ToArray(), adapters, nativeControls, nativeSamples, state = galleryState, matrix = galleryMatrix, gallery = galleryType != null, rtl = rightToLeftPreview, dark = scheme.SelectedIndex == 1, textScale = TextScale, highContrast = settings.PreviewHighContrast, width = int.TryParse(previewWidth.Text, out var w) ? w : 800, height = int.TryParse(previewHeight.Text, out var h) ? h : 600 });
            if (version != revision || IsDisposed) return;
            inspectedSources = cascadeSources;
            focusTrace.Clear();
            ApplyFrame(result);
        }
        catch (Exception e) { if (!IsDisposed) { Log("Preview: " + e.Message); frame = null; canvas.LayoutEditingEnabled = false; canvas.SetFrame(null); } }
        finally { rendering = false; if (renderPending) { renderPending = false; ScheduleRender(); } }
    }
    private static string SingleWidgetXml(string type, bool gtk3)
    {
        var node = new XElement("object", new XAttribute("class", type), new XAttribute("id", "sample"));
        if (type is "GtkButton" or "GtkLabel" or "GtkCheckButton" or "GtkToggleButton") node.Add(new XElement("property", new XAttribute("name", "label"), type));
        if (type == "GtkEntry") node.Add(new XElement("property", new XAttribute("name", "placeholder-text"), "Sample input"));
        if (type == "GtkProgressBar") node.Add(new XElement("property", new XAttribute("name", "fraction"), "0.6"));
        if (type == "GtkSwitch") node.Add(new XElement("property", new XAttribute("name", "active"), "true"));
        if (type == "GtkListBox")
            for (var index = 1; index <= 4; index++) node.Add(new XElement("child", new XElement("object", new XAttribute("class", "GtkLabel"), new XElement("property", new XAttribute("name", "label"), $"Sample item {index}"))));
        return new XElement("interface", new XElement("requires", new XAttribute("lib", gtk3 ? "gtk+" : "gtk"), new XAttribute("version", gtk3 ? "3.24" : "4.0")), node).ToString();
    }
    private void ApplyFrame(RenderFrame result)
    {
        frame = result;
        frameRevision = revision;
        canvas.LayoutEditingEnabled = galleryType == null && ui != null && current != null && IsUi(current.Path);
        canvas.SetFrame(result);
        if (galleryType == null) ShowWidget();
        else { canvas.SelectedKey = null; canvas.SelectedKeys = []; canvas.Invalidate(); }
        foreach (var warning in result.Warnings) { problems.Items.Add(warning); Log(warning); }
        if (result.Quality is { } quality)
        {
            if (focusTrace.Count == 0 || focusTrace[^1] != (quality.FocusKey ?? "(none)"))
            {
                focusTrace.Add(quality.FocusKey ?? "(none)");
                if (focusTrace.Count > 500) focusTrace.RemoveAt(0);
            }
            status.Text = $"GTK · {result.Width} × {result.Height} logical · {quality.PixelWidth} × {quality.PixelHeight} px · {quality.Scale}× · text {quality.TextScale}% · {(quality.HighContrast ? "high contrast" : "standard contrast")}";
        }
        else status.Text = $"Native preview · {result.Width} × {result.Height} · {result.Widgets.Length} widgets";
    }
    private async Task ForwardInputAsync(object request)
    {
        if (renderer == null || rendering || frame == null || frameRevision != revision) return;
        // The renderer client serializes press/release messages in order.
        var version = revision;
        try { var result = await renderer.RequestAsync<RenderFrame>(request); if (version == revision && !IsDisposed) ApplyFrame(result); }
        catch (Exception e) { Log("Input: " + e.Message); }
    }
}
