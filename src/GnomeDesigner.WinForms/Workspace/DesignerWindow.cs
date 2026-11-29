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
    private DesignRules designRules => projectProfile?.DesignPolicy ?? settings.Rules;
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
        Shown += (_, _) => Safe(() => { panels.Initialize(settings); InitializeProjectManagement(); });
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
}
