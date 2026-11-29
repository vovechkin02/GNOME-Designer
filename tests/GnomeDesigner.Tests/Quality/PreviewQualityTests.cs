using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class PreviewQualityTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Gtk4Metadata()
    {
        var text = """
            <interface><requires lib="gtk" version="4.0"/><object class="GtkButton" id="save"><accessibility><!-- Keep --><property name="label" translatable="yes">Save</property><relation name="labelled-by">label</relation></accessibility><signal name="clicked" handler="on_save"/></object></interface>
            """;
        var source = new SourceDocument("button.ui", text);
        var doc = new UiDocument(source);
        doc.SetAccessibleText(doc.Objects[0], "label", "Save & close");
        Require(source.Text.Contains("Save &amp; close") && source.Text.Contains("translatable=\"yes\"") && source.Text.Contains("labelled-by") && source.Text.Contains("<!-- Keep -->") && source.Text.Contains("on_save"), "Accessibility edit lost unrelated XML.");
        source.Undo();
        Require(source.Text == text, "Undo did not restore exact source.");
    }

    public static void Gtk3Metadata()
    {
        var source = new SourceDocument("button.glade", "<interface><object class=\"GtkButton\" id=\"button\"/></interface>");
        var doc = new UiDocument(source);
        doc.SetAccessibleText(doc.Objects[0], "label", "Open");
        doc.SetAccessibleText(doc.Objects[0], "description", "Open a file");
        Require(source.Text.Contains("internal-child=\"accessible\"") && source.Text.Contains("class=\"AtkObject\"") && source.Text.Contains("accessible-description"), "GTK3 ATK markup missing.");
        doc = new UiDocument(source);
        Require(doc.GetAccessibleText(doc.Objects[0], "label") == "Open" && doc.GetAccessibleText(doc.Objects[0], "description") == "Open a file", "GTK3 source read failed.");
        Require(doc.Objects[0].Elements("child").Count() == 1, "Duplicate accessible child.");
        doc.SetAccessibleText(doc.Objects[0], "description", "");
        Require(!source.Text.Contains("accessible-description") && source.Text.Contains("accessible-name"), "Removal affected unrelated metadata.");
    }

    public static void LabelRelations()
    {
        foreach (var path in new[] { "test.ui", "test.glade" })
        {
            var source = new SourceDocument(path, "<interface><object class=\"GtkEntry\" id=\"entry\"/><object class=\"GtkLabel\" id=\"label\"><property name=\"label\">Name</property></object></interface>");
            var doc = new UiDocument(source);
            Require(PreviewQualityAudit.InspectSource(doc, []).Any(), "Unlabeled source was not flagged.");
            doc.SetLabelRelation(doc.Objects[0], "label");
            Require(doc.GetLabelRelation(doc.Objects[0]) == "label" && !PreviewQualityAudit.InspectSource(doc, []).Any(), "Source relation not recognized.");
            Require(doc.IsGtk3 ? source.Text.Contains("target=\"label\"") : source.Text.Contains("name=\"labelled-by\">label"), "Wrong toolkit relation syntax.");
            doc.SetLabelRelation(doc.Objects[0], "");
            Require(doc.GetLabelRelation(doc.Objects[0]) == "", "Relation was not removed.");
        }
    }

    public static void StaleAndBound()
    {
        var source = new SourceDocument("button.ui", "<interface><object class=\"GtkButton\"><accessibility><property name=\"label\" bind-source=\"other\"/></accessibility></object></interface>");
        var doc = new UiDocument(source);
        var before = source.Text;
        try { doc.SetAccessibleText(doc.Objects[0], "label", "New"); throw new Exception("Binding overwritten."); }
        catch (InvalidOperationException) { }
        Require(source.Text == before, "Bound value changed.");
        source.Change(before + "\n");
        try { doc.SetAccessibleText(doc.Objects[0], "description", "New"); throw new Exception("Stale edit accepted."); }
        catch (InvalidOperationException) { }
        Require(source.Text == before + "\n", "Stale document changed.");
    }

    public static void Contrast()
    {
        Require(PreviewQualityAudit.TryColor("rgb(255, 255, 255)", out var white), "RGB not parsed.");
        Require(PreviewQualityAudit.TryColor("rgba(0,0,0,1)", out var black) && white.ContrastWith(black) == 21, "Contrast calculation failed.");
        Require(PreviewQualityAudit.TryColor("rgba(0,0,0,0.999)", out var translucent) && white.ContrastWith(translucent) == null, "Translucency treated as opaque.");
        Require(!PreviewQualityAudit.TryColor("rgb(256,0,0)", out _) && !PreviewQualityAudit.TryColor("rgba(1,2,3)", out _), "Invalid RGB accepted.");
        Require(PreviewQualityAudit.MinimumTextContrast(24, 400) == 3 && PreviewQualityAudit.MinimumTextContrast(23.99, 400) == 4.5 && PreviewQualityAudit.MinimumTextContrast(19, 700) == 3 && PreviewQualityAudit.MinimumTextContrast(18, 700, true) == 7, "Large-text threshold incorrect.");
    }

    private static WidgetBounds Widget(WidgetAccessibility accessibility, string type = "GtkButton", Dictionary<string, string>? computed = null, CssNode[]? ancestry = null) =>
        new("n0", type, 0, 0, 110, 25, [], "rgb(255,255,255)", "Sans 11", "normal", Ancestry: ancestry, ComputedStyle: computed, Accessibility: accessibility);

    private static RenderFrame Frame(WidgetBounds widget) => new("", 100, 100, [widget], [], new(2, 200, 200, 150, false, 100, 100, null, 4, 144));

    public static void AuditEvidence()
    {
        var a = new WidgetAccessibility(Role: "button", Enabled: true, Text: "Text", TextForeground: "#FFFFFF", FontPixels: 14, Ellipsized: true);
        var widget = Widget(a, computed: new() { ["background-color"] = "#EEEEEE" });
        var findings = PreviewQualityAudit.Inspect(Frame(widget));
        Require(findings.Any(f => f.Check == "Accessible name") && findings.Any(f => f.Check == "Keyboard focus") && findings.Any(f => f.Check == "Text fit") && findings.Any(f => f.Check == "Viewport bounds"), "Required review findings missing.");
        Require(findings.Any(f => f.Check == "Text contrast" && f.Level == "Review"), "Low contrast not flagged.");
        var named = widget with { Accessibility = a with { Relations = ["labelled-by"], Focusable = true } };
        Require(!PreviewQualityAudit.Inspect(Frame(named)).Any(f => f.Check == "Accessible name" || f.Check == "Keyboard focus"), "Labeling relation or focusability ignored.");
        var unknown = widget with { ComputedStyle = null, Accessibility = a with { TextForeground = "rgba(255,255,255,0.5)" } };
        Require(PreviewQualityAudit.Inspect(Frame(unknown)).Any(f => f.Check == "Text contrast" && f.Level == "Unknown"), "Unknown pair claimed as measured.");
    }

    public static void DisplayMetadata()
    {
        var frame = Frame(Widget(new(Name: "Save", Focusable: true, Enabled: true)));
        var bad = frame with { Quality = frame.Quality! with { PixelWidth = 199, RequestedWidth = 80 } };
        Require(PreviewQualityAudit.Inspect(bad).Any(f => f.Check == "Display scale") && PreviewQualityAudit.Inspect(bad).Any(f => f.Check == "Viewport"), "Scale mismatch or minimum size expansion not reported.");
    }
}
