using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class DesignAuditTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is FormatException or InvalidOperationException or IOException) { return; }
        throw new Exception("Invalid operation was accepted.");
    }

    private static void WithProject(Action<string> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "design-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root); } finally { Directory.Delete(root, true); }
    }

    public static void DefaultsAndPersistence() => WithProject(root =>
    {
        var rules = new DesignRules(); rules.Validate();
        Require(rules.TitlebarHeight == 30 && rules.HeaderbarMaximum == 47 && rules.DockIconSize == 0 && rules.Primary == "#6366F1" && rules.Radius == 8, "Incorrect Majoris defaults.");
        rules.Severities["spacing"] = DesignSeverity.Error;
        rules.Exceptions.Add(new() { Rule = "spacing", Path = "legacy/*", Reason = "Legacy layout", Target = "*" });
        var copy = rules.Copy(); copy.Spacing[0] = 1; copy.Exceptions[0].Reason = "Changed";
        Require(rules.Spacing[0] == 0 && rules.Exceptions[0].Reason == "Legacy layout", "Policy edit leaked into original.");
        var path = Path.Combine(root, "profile.json"); ProjectStorage.Write(path, new DesignerProject { DesignPolicy = rules });
        var restored = ProjectStorage.Read<DesignerProject>(path)!.DesignPolicy!;
        Require(restored.Severity("spacing") == DesignSeverity.Error && restored.Exceptions.Single().Path == "legacy/*", "Policy did not persist.");
        rules.Spacing = []; Reject(rules.Validate);
    });

    public static void SeverityAndExceptions() => WithProject(root =>
    {
        var rules = new DesignRules(); rules.Severities["radius"] = DesignSeverity.Off; rules.Severities["spacing"] = DesignSeverity.Error;
        rules.Exceptions.Add(new() { Rule = "spacing", Path = "legacy/*.css", Target = "button/padding", Reason = "Legacy spacing exception" });
        var document = new SourceDocument(Path.Combine(root, "legacy", "test.css"), "button { padding: 3px; margin: 5px; border-radius: 5px; }");
        var findings = DesignAudit.Scan(document, rules, root);
        Require(findings.Count == 3 && findings.Single(f => f.Target == "button/padding").Exception == "Legacy spacing exception", "Path or target suppression failed.");
        Require(findings.Single(f => f.Target == "button/margin").Severity == DesignSeverity.Error && findings.Single(f => f.Rule == "radius").Suppressed, "Severity not applied.");
        var corrected = DesignAudit.CorrectText(document.Text, findings);
        Require(corrected.Contains("padding: 3px") && corrected.Contains("margin: 4px") && corrected.Contains("border-radius: 5px"), "Suppressed correction was applied.");
    });

    public static void SourceChrome()
    {
        var xml = new SourceDocument("window.ui", """
            <interface>
              <object class="GtkHeaderBar" id="header"><property name="height-request">60</property><property name="decoration-layout">close,minimize:maximize</property></object>
              <object class="GtkBox" id="titlebar"><property name="height-request">34</property></object>
              <object class="GtkWindowControls" id="controls"><property name="side">start</property></object>
            </interface>
            """);
        var findings = DesignAudit.Scan(xml, new());
        Require(findings.Count(f => f.Rule == "controls") == 2 && findings.Count(f => f.Rule == "headerbar") == 1 && findings.Count(f => f.Rule == "titlebar") == 1, "Chrome rules missing.");
        Require(findings.All(f => !f.CanFix), "Geometry or control layout was automatically rewritten.");
        var css = new SourceDocument("style.css", "headerbar { min-height: 60px; } .titlebar { min-height: 20px; } .titlebar button { min-height: 48px; } .titlebar { min-height: 34px; }");
        var style = DesignAudit.Scan(css, new());
        Require(style.Count(f => f.Rule == "headerbar") == 1 && style.Count(f => f.Rule == "titlebar") == 1, "Minimum height mistaken for allocated height or descendant was misclassified.");
    }

    public static void ContextMenuAndDock()
    {
        var source = new SourceDocument("menu.ui", """
            <interface>
              <menu id="context_menu"><item><attribute name="label">Open</attribute><attribute name="icon">folder</attribute></item></menu>
              <menu id="application_menu"><item><attribute name="icon">folder</attribute></item></menu>
              <object class="GtkImage" id="dock_icon"><property name="pixel-size">32</property></object>
            </interface>
            """);
        var rules = new DesignRules { DockIconSize = 48, MenuItemPadding = "4px 8px" };
        var findings = DesignAudit.Scan(source, rules);
        Require(findings.Count(f => f.Rule == "menu-icons") == 1 && findings.Count(f => f.Rule == "dock-size") == 1, "Context/menu distinction or dock size missing.");
        var css = new SourceDocument("shell.css", ".context-menu .menu-item { padding: 4px 8px 4px 8px; } .context-menu button { padding: 8px; } .dock-icon { width: 32px; }");
        var style = DesignAudit.Scan(css, rules);
        Require(style.Count(f => f.Rule == "menu-spacing") == 1 && style.Count(f => f.Rule == "dock-size") == 1, "Padding normalization or dock check failed.");
    }

    public static void SourcePreservation()
    {
        const string original = "<interface>\r\n  <!--keep-->\r\n  <object class='GtkBox' id='box'>\r\n    <property name='spacing'>  13  </property>\r\n    <property name='margin-top' bind-source='other' bind-property='margin-top'>3</property>\r\n    <property name='margin-bottom'>4<!--keep-->3</property>\r\n  </object>\r\n</interface>";
        var source = new SourceDocument("box.ui", original); new DesignRules().Correct(source);
        Require(source.Text == original.Replace(">  13  <", ">  16  <"), "Correction did not preserve exact XML surrounding source.");
        source.Undo(); Require(source.Text == original, "Undo did not restore exact input.");
        var css = new SourceDocument("style.css", "/* keep */\n@define-color majoris_primary #112233;\nbutton { padding: 13px 3px; margin: calc(3px + 5px); }");
        new DesignRules().Correct(css);
        Require(css.Text.Contains("majoris_primary #6366F1") && css.Text.Contains("padding: 16px 2px") && css.Text.Contains("calc(3px + 5px)"), "Token or literal correction failed.");
        var seconds = new SourceDocument("seconds.css", "button { animation-duration: .17s; transition-duration: 0.128s, 0.256s; }");
        new DesignRules().Correct(seconds);
        Require(seconds.Text.Contains("animation-duration: 128ms") && seconds.Text.Contains("0.128s, 0.256s"), "Second-based duration validation failed.");
        var scss = new SourceDocument("style.scss", "button { padding: 3px; }");
        Require(DesignAudit.Scan(scss, new()).All(f => !f.CanFix), "Sass was auto-edited.");
    }

    public static void VariantConsistency()
    {
        var a = new SourceDocument("a.css", "button { padding: 4px 8px; } .dock-icon { width: 32px; height: 48px; } button:hover { padding: 2px; }");
        var b = new SourceDocument("b.css", "button { padding: 8px; }");
        var c = new SourceDocument("c.css", "button { padding: 16px; }");
        var variants = new Dictionary<string, ThemeVariant> { [a.Path] = ThemeVariant.Light, [b.Path] = ThemeVariant.Light, [c.Path] = ThemeVariant.Dark };
        var findings = DesignAudit.Compare([a, b, c], new(), null, variants);
        Require(findings.Count(f => f.Rule == "consistency") == 2 && findings.Count(f => f.Rule == "dock-size") == 2 && findings.All(f => f.Path != c.Path && !f.CanFix), "Variant/state isolation or uniformity comparison failed.");
        var equal = new SourceDocument("equal.css", "button { padding: 4px 8px 4px 8px; }");
        Require(!DesignAudit.Compare([a, equal], new(), null).Any(f => f.Rule == "consistency"), "Equivalent edges treated as inconsistent.");
    }

    public static void NativeGeometry()
    {
        var source = new SourceDocument("window.ui", "<interface><object class='GtkHeaderBar' id='header'/><object class='GtkBox' id='titlebar'/></interface>");
        var frame = new RenderFrame("", 400, 300, [new("n0", "GtkHeaderBar", 0, 0, 400, 60, [], "", "Plus Jakarta Sans 11", "", "headerbar"), new("n1", "GtkBox", 0, 60, 400, 36, [], "", "Sans 11", "")], []);
        var findings = DesignAudit.Native(source, frame, new());
        Require(findings.Count == 3 && findings.All(f => f.Evidence == "Native GTK allocation" && !f.CanFix), "Native geometry/font findings missing.");
        Require(DesignAudit.Native(source, frame, new(), standardTextScale: false).All(f => f.Rule == "font"), "Text scaling should not trigger chrome geometry rules.");
    }

    public static void ShellGeometry()
    {
        var a = new ShellActor("stage/0", "dock-icon", "Icon", "", "", 0, 0, 48, 48, true, true, []);
        var b = a with { Key = "stage/1", Width = 40 };
        var hidden = a with { Key = "stage/2", Width = 20, Visible = false };
        var root = new ShellActor("stage", "", "Stage", "", "", 0, 0, 800, 600, true, true, [a, b, hidden]);
        var frame = new ShellFrame(1, 1, 800, 600, 0, 0, "", root, 1, 1, "", "desktop", 1, "");
        Require(DesignAudit.NativeShell("shell.css", frame, new()).Count == 2, "Uniform icon allocation or visibility filtering failed.");
        Require(DesignAudit.NativeShell("shell.css", frame, new() { UniformDockIcons = false }).Count == 0, "Disabled uniformity rule ignored.");
    }

    public static void ScopeAndBatch() => WithProject(root =>
    {
        var a = Path.Combine(root, "a.css"); var b = Path.Combine(root, "b.css");
        File.WriteAllText(a, "button { margin: 3px; }"); File.WriteAllText(b, "button { border-radius: 5px; }");
        Directory.CreateDirectory(Path.Combine(root, "build-debug")); File.WriteAllText(Path.Combine(root, "build-debug", "generated.css"), "button { padding: 3px; }");
        var draft = SourceDocument.Open(a); draft.Change("button { margin: 13px; }");
        var scope = DesignAuditScope.Capture(root, [draft], new(), true);
        Require(scope.Documents.Count == 2 && scope.Snapshots[a].Contains("13px"), "Build output or unsaved source handling failed.");
        var changes = scope.Plan(scope.Findings.Where(f => f.CanFix)); scope.Preflight(changes); ThemeTokenScope.Apply(changes, scope.Documents);
        Require(changes.Length == 2 && draft.Text.Contains("16px") && File.ReadAllText(a).Contains("3px") && scope.Documents[b].IsDirty, "Batch was not staged in memory.");
        draft.Undo(); Require(draft.Text.Contains("13px"), "Batch did not preserve prior draft history.");
    });

    public static void StaleAndMalformed() => WithProject(root =>
    {
        var a = Path.Combine(root, "a.css"); var b = Path.Combine(root, "b.css"); var invalid = Path.Combine(root, "bad.ui");
        File.WriteAllText(a, "button { padding: 3px; }"); File.WriteAllText(b, "button { padding: 5px; }"); File.WriteAllText(invalid, "<interface>");
        var scope = DesignAuditScope.Capture(root, [], new(), true);
        Require(scope.Findings.Any(f => f.Path == invalid && f.Rule == "scan"), "Malformed XML not reported.");
        var changes = scope.Plan(scope.Findings.Where(f => f.CanFix));
        File.WriteAllText(b, "outside edit"); Reject(() => scope.Preflight(changes));
        Require(!scope.Documents[a].IsDirty && File.ReadAllText(b) == "outside edit", "Stale batch modified another file.");
        Reject(() => DesignAudit.CorrectText("stale", scope.Findings.Where(f => f.Path == a)));
        Reject(() => scope.Plan([scope.Findings.First(f => f.Rule == "scan")]));
    });
}
