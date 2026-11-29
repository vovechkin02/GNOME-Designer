using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class DocumentCompletionTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException) { return; }
        throw new InvalidOperationException("Expected rejection.");
    }

    public static void LexicalScalar()
    {
        var original = "<?xml version='1.0'?>\r\n<!-- keep -->\r\n<interface><object class='GtkLabel' id = 'label'><property name = 'label'>A &amp; B</property><property name='tooltip-text'>&#65;</property></object></interface>\r\n";
        var source = new SourceDocument("test.ui", original);
        var ui = new UiDocument(source);
        ui.Set(ui.Objects[0], "label", "X & Y");
        Require(source.Text == original.Replace("A &amp; B", "X &amp; Y"), "Unrelated lexical content changed.");
        source.Undo(); Require(source.Text == original, "Undo lost lexical source.");
    }

    public static void LexicalStructure()
    {
        var original = "<interface><object class='GtkLabel' id='a'/><!-- keep --><object class='GtkLabel' id='b'><property name='label'>&#66;</property></object></interface>";
        var source = new SourceDocument("test.ui", original);
        var ui = new UiDocument(source);
        ui.Set(ui.Objects[0], "label", "A");
        Require(source.Text.Contains("<!-- keep --><object class='GtkLabel' id='b'><property name='label'>&#66;</property></object>"), "Unchanged sibling was rewritten.");
    }

    public static void RenameReferences()
    {
        var original = "<interface><object class='GtkAdjustment' id = 'a'/><object class='GtkSpinButton' id='b'><property name='adjustment'>a</property><property name='tooltip-text'>a</property><property name='value' bind-source='a' bind-property='value'/></object><object class='GtkBox' id='c'><child><object class='AdwBreakpoint'><setter object='a' property='value'>2</setter></object></child></object><!-- a --></interface>";
        var source = new SourceDocument("test.ui", original); var ui = new UiDocument(source);
        var plan = ui.PlanRename("n0", "renamed");
        Require(plan.After == original.Replace("id = 'a'", "id = 'renamed'").Replace("name='adjustment'>a", "name='adjustment'>renamed").Replace("bind-source='a'", "bind-source='renamed'").Replace("object='a'", "object='renamed'"), "Recognized rename did not preserve source.");
        Require(plan.References.Length == 3 && plan.Review.Length > 0, "Reference review missing.");
        ui.ApplyRename(plan); Require(source.Text == plan.After, "Rename was not applied."); source.Undo(); Require(source.Text == original, "Rename undo was not atomic.");
    }

    public static void RenameGuards()
    {
        var source = new SourceDocument("test.ui", "<interface><object class='GtkLabel' id='a'/><object class='GtkLabel' id='b'/></interface>");
        var ui = new UiDocument(source);
        Reject(() => ui.PlanRename("n0", "b")); Reject(() => ui.PlanRename("n0", "bad id"));
        var plan = ui.PlanRename("n0", "c"); source.Change(source.Text + "\n"); Reject(() => ui.ApplyRename(plan));
    }

    public static void TypedReferenceReview()
    {
        var source = new SourceDocument("test.ui", "<interface><object class='GtkLabel' id='a'/><object class='CustomWidget' id='b'><property name='target'>a</property><property name='model'>a</property></object></interface>");
        var ui = new UiDocument(source);
        var plan = ui.PlanRename("n0", "new_id", (_, property) => property == "target");
        Require(plan.After.Contains("name='target'>new_id") && plan.After.Contains("name='model'>a"), "Typed references and literal values not distinguished.");
    }

    public static void AnchorGeometry()
    {
        WidgetBounds Bounds(string key, double x, double y) => new(key, "GtkButton", x, y, 40, 20, [], "", "", "normal");
        var a = ConstraintAnchors.FromBounds("a", Bounds("n1", 20, 30)).Single(p => p.Attribute == "left");
        var b = ConstraintAnchors.FromBounds("super", Bounds("n0", 4, 8)).Single(p => p.Attribute == "left");
        var rule = ConstraintAnchors.Connect(a, b, true);
        Require(rule.Constant == "16" && rule.Target == "a" && rule.Source == "super", "Logical gap incorrect.");
        Require(ConstraintAnchors.Connect(a, b, false).Constant == "0", "Zero-gap alignment incorrect.");
        Reject(() => ConstraintAnchors.Connect(b, a, true));
        Reject(() => ConstraintAnchors.Connect(a, b with { Attribute = "top" }, true));
    }

    public static void NamedProfileRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "theme.css"), "");
            var project = new DesignerProject { Rtl = true, Width = "400", Scale = 2, Styles = ["theme.css"], Native = new() { Controls = [new("Example", "1.0", ["Widget"])] } };
            var preview = NamedPreviewProfile.Capture(project);
            var json = JsonSerializer.Serialize(preview);
            Require(!json.Contains("Example") && !json.Contains("Native"), "Trust data leaked into portable settings.");
            var restored = JsonSerializer.Deserialize<NamedPreviewProfile>(json)!;
            var other = new DesignerProject(); restored.Apply(other, root);
            Require(other.Rtl && other.Width == "400" && other.Scale == 2 && other.Styles.Single() == "theme.css" && other.Native.Controls.Length == 0, "Portable settings failed.");
            Reject(() => (restored with { Styles = ["../outside.css"] }).Validate(root));
            Reject(() => (restored with { Scale = 3 }).Validate(root));
        }
        finally { Directory.Delete(root, true); }
    }

    public static void NativeProfileIsolation()
    {
        var project = new DesignerProject { Native = new() { Controls = [new("Example", "1.0", ["Widget"])], Adapters = new() { ["ExampleWidget"] = "GtkBox" }, Samples = true } };
        project.Native.Validate();
        var other = JsonSerializer.Deserialize<DesignerProject>(JsonSerializer.Serialize(project))!;
        other.Native.Validate();
        Require(other.Native.Samples && other.Native.Adapters["ExampleWidget"] == "GtkBox" && other.Native.Controls.Single().Namespace == "Example", "Native settings not retained.");
        Require(new DesignerProject().Native.Controls.Length == 0 && new DesignerProject().Native.ShellExtensions.Length == 0, "Default project inherited trust.");
        Reject(() => new ProjectNativeConfiguration { ShellExtensions = ["relative"] }.Validate());
    }
}
