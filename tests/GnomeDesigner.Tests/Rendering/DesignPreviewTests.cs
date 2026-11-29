using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class DesignPreviewTests
{
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is FormatException or InvalidOperationException) { return; }
        throw new Exception("Invalid operation was accepted.");
    }

    public static void SampleValues()
    {
        var source = new SourceDocument("test.ui", "<interface><object class=\"GtkLabel\" id=\"label\"><property name=\"label\" bind-source=\"entry\"/></object></interface>");
        var original = source.Text;
        var doc = new UiDocument(source);
        var values = DesignPreview.Create(doc, true, [("label", "label", "Sample")]);
        Require(values.SimulateBindings && values.Values["label"]["label"] == "Sample" && source.Text == original, "Design data modified the source.");
        Reject(() => DesignPreview.Create(doc, false, [("label", "action-name", "app.delete")]));
        Reject(() => DesignPreview.Create(doc, false, [("label", "label", "a"), ("label", "label", "b")]));
        Reject(() => DesignPreview.Create(doc, false, [("missing", "label", "a")]));
        Require(source.Text == original, "Invalid design data changed the source.");
    }

    public static void Discovery()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            var first = Path.Combine(directory, "card.ui"); var legacy = Path.Combine(directory, "legacy.ui"); var host = Path.Combine(directory, "host.ui");
            File.WriteAllText(first, "<interface><requires lib=\"gtk\" version=\"4.0\"/><template class=\"Card\" parent=\"GtkBox\"/></interface>");
            File.WriteAllText(legacy, "<interface><requires lib=\"gtk+\" version=\"3.24\"/><template class=\"Legacy\" parent=\"GtkBox\"/></interface>");
            File.WriteAllText(host, "<interface><object class=\"GtkWindow\"/></interface>");
            var draft = SourceDocument.Open(first); draft.Change(draft.Text.Replace("Card", "UnsavedCard"));
            var templates = PreviewTemplates.Discover([first, legacy, host], [draft], host, false);
            Require(templates.Length == 1 && templates[0].Xml.Contains("UnsavedCard") && !File.ReadAllText(first).Contains("UnsavedCard"), "Discovery did not preserve toolkit/unsaved draft boundaries.");
            Require(PreviewTemplates.Discover([first, legacy], [], null, true).Single().Path == legacy, "GTK3 filtering failed.");
        }
        finally { Directory.Delete(directory, true); }
    }

    public static void Breakpoints()
    {
        var source = new SourceDocument("responsive.ui", "<interface><object class=\"AdwWindow\" id=\"host\"><property name=\"content\"><object class=\"GtkLabel\" id=\"label\"/></property></object></interface>");
        var original = source.Text;
        var doc = new UiDocument(source, false); var host = doc.Objects[0];
        Reject(() => doc.SetBreakpoint(host, null, "bad condition", [new("label", "label", "Narrow")]));
        Require(source.Text == original, "Rejected condition changed the document.");
        doc.SetBreakpoint(host, null, "max-width: 500sp", [new("label", "label", "Narrow")]);
        var breakpoint = doc.Breakpoints(host).Single();
        Require(breakpoint.Element("condition")?.Value == "max-width: 500sp" && breakpoint.Element("setter")?.Value == "Narrow", "Breakpoint markup incorrect.");
        doc.SetBreakpoint(host, breakpoint, "max-width: 400px", [new("label", "visible", "false")]);
        Require(doc.Breakpoints(host).Length == 1 && source.Text.Contains("400px"), "Breakpoint replacement duplicated the node.");
        doc.RemoveBreakpoint(host, breakpoint); Require(doc.Breakpoints(host).Length == 0, "Removal failed.");
        source.Undo(); source.Undo(); source.Undo(); Require(source.Text == original, "Breakpoint undo not atomic.");
    }

    public static void ConstraintRules()
    {
        var source = new SourceDocument("constraints.ui", "<interface><object class=\"GtkBox\" id=\"host\"><property name=\"layout-manager\"><object class=\"GtkConstraintLayout\"><constraints><guide name=\"gap\" min-width=\"8\"/></constraints></object></property><child><object class=\"GtkButton\" id=\"button\"/></child></object></interface>");
        var original = source.Text;
        var doc = new UiDocument(source, false); var manager = doc.ConstraintManager(doc.Objects[0])!;
        Require(doc.ConstraintTargets(manager).Contains("button"), "Direct child target missing.");
        var rule = new ConstraintRule("button", "start", "eq", "super", "start", "1", "16", "required");
        Reject(() => doc.SetConstraint(manager, null, rule with { Constant = "NaN" }));
        Reject(() => doc.SetConstraint(manager, null, rule with { Target = "missing" }));
        Require(source.Text == original, "Rejected constraint changed source.");
        doc.SetConstraint(manager, null, rule); var entry = doc.Constraints(manager).Single();
        Require((string?)entry.Attribute("constant") == "16" && source.Text.Contains("guide"), "Constraint or guide lost.");
        doc.SetConstraint(manager, entry, rule with { Source = "", TargetAttribute = "width", Constant = "120", Strength = "strong" });
        Require(entry.Attribute("source") == null && entry.Attribute("source-attribute") == null, "Constant constraint kept source.");
        doc.RemoveConstraint(manager, entry); Require(doc.Constraints(manager).Length == 0 && source.Text.Contains("guide"), "Constraint removal lost guide.");
        source.Undo(); source.Undo(); source.Undo(); Require(source.Text == original, "Constraint undo not atomic.");
    }

    public static void StaleSource()
    {
        var source = new SourceDocument("responsive.ui", "<interface><object class=\"AdwWindow\" id=\"host\"/></interface>");
        var doc = new UiDocument(source, false); source.Change(source.Text + "\n"); var latest = source.Text;
        Reject(() => doc.SetBreakpoint(doc.Objects[0], null, "max-width: 500px", []));
        Require(source.Text == latest, "Stale operation overwrote newer source.");
    }
}
