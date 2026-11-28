using GnomeDesigner.Core;
using System.Xml.Linq;

namespace GnomeDesigner.Tests;

internal static class SpecializedLayoutTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Reject(Action operation)
    {
        try { operation(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return; }
        throw new Exception("An invalid layout operation was accepted.");
    }

    private static (SourceDocument Source, UiDocument Ui) Document(string body, bool gtk3 = false)
    {
        var source = new SourceDocument("special.ui", $"<interface><requires lib=\"{(gtk3 ? "gtk+" : "gtk")}\" version=\"{(gtk3 ? "3.24" : "4.0")}\"/>{body}</interface>");
        return (source, new UiDocument(source));
    }

    public static void LabelSlots()
    {
        foreach (var legacy in new[] { true, false })
        foreach (var type in new[] { "GtkFrame", "GtkExpander" })
        {
            var (source, ui) = Document($"<object class=\"{type}\"/>", legacy);
            var root = ui.Objects[0];
            var label = ui.FindKey(ui.Add("GtkLabel", root, placement: new(Slot: "label")))!;
            ui.Add("GtkEntry", root, placement: new(Slot: "content"));
            Require(ui.ChildSlot(label) == "label" && source.Text.Contains(legacy ? "type=\"label\"" : "name=\"label-widget\""), "Incorrect label slot dialect.");
            var before = source.Text;
            Reject(() => ui.Add("GtkLabel", root, placement: new(Slot: "label")));
            Reject(() => ui.ChangeChildSlot(label, "content"));
            Require(source.Text == before, "Occupied slot changed the source.");
            source.Undo(); Require(!source.Text.Contains("GtkEntry"), "Content insertion was not atomic.");
        }
    }

    public static void MenuAndFlapSlots()
    {
        var (source, ui) = Document("<object class=\"GtkMenuButton\"/>");
        var root = ui.Objects[0];
        Reject(() => ui.Add("GtkLabel", root));
        ui.Add("GtkPopover", root);
        ui.Add("GtkLabel", root, placement: new(Slot: "content"));
        var before = source.Text;
        Reject(() => ui.Add("GtkPopover", root));
        Require(source.Text == before && root.Elements("property").Count() == 2, "MenuButton slots failed.");
        var (_, flap) = Document("<object class=\"AdwFlap\"/>");
        foreach (var slot in new[] { "content", "flap", "separator" })
        {
            var node = flap.FindKey(flap.Add("GtkBox", flap.Objects[0], placement: new(Slot: slot)))!;
            Require(flap.ChildSlot(node) == slot, "Flap slot failed.");
        }
    }

    public static void AssistantPages()
    {
        foreach (var legacy in new[] { true, false })
        {
            var (source, ui) = Document("<object class=\"GtkAssistant\"/>", legacy);
            var assistant = ui.Objects[0];
            var page = ui.FindKey(ui.Add("GtkLabel", assistant))!;
            if (legacy)
                ui.SetLayout(page, "page-type", "intro");
            else
            {
                var wrapper = UiDocument.ParentOf(page)!;
                Require(UiDocument.TypeOf(wrapper) == "GtkAssistantPage", "Page metadata object missing.");
                Require(ContainerLayout.PageFields("GtkAssistantPage").Any(f => f.Name == "page-type"), "Page property missing.");
                Reject(() => ui.Delete(page));
                ui.Set(wrapper, "page-type", "intro");
            }
            Require(source.Text.Contains("name=\"page-type\">intro"), "Assistant metadata not written.");
            Require(!source.Text.Contains("name=\"complete\">true"), "Designer should not declare workflow complete automatically.");
        }
    }

    public static void NotebookActionSlots()
    {
        var (source, ui) = Document("<object class=\"GtkNotebook\"/>");
        var root = ui.Objects[0];
        var page = ui.FindKey(ui.Add("GtkLabel", root))!;
        var action = ui.FindKey(ui.Add("GtkButton", root, placement: new(Slot: "action-start")))!;
        var before = source.Text;
        Reject(() => ui.Add("GtkButton", root, placement: new(Slot: "action-start")));
        Reject(() => ui.ChangeChildSlot(page, "action-end"));
        Require(source.Text == before, "Rejected page/action change mutated XML.");
        action = ui.FindKey(ui.ChangeChildSlot(action, "action-end"))!;
        Require(ui.ChildSlot(action) == "action-end", "Action move failed.");
        ui.Delete(action);
        Require(root.Elements("child").Count() == 2 && source.Text.Contains("type=\"tab\""), "Removing action damaged page/tab pair.");
    }

    public static void ResponsiveAndCarousel()
    {
        var (source, ui) = Document("<object class=\"AdwBreakpointBin\"><child><object class=\"AdwBreakpoint\"><condition>max-width: 400px</condition></object></child></object>");
        var root = ui.Objects[0];
        var carousel = ui.FindKey(ui.Add("AdwCarousel", root))!;
        ui.Add("GtkLabel", carousel);
        ui.Add("GtkButton", carousel, 0);
        Require(carousel.Elements("child").Count() == 2 && UiDocument.TypeOf(carousel.Elements("child").First().Element("object")!) == "GtkButton", "Carousel sequence insertion failed.");
        var before = source.Text;
        Reject(() => ui.Add("GtkBox", root));
        Require(source.Text == before && source.Text.Contains("max-width: 400px"), "Breakpoint source not preserved.");
    }

    private static WidgetBounds Bounds(string key, GridPlacement cell, double x, double y, double width, double height,
        bool fillX = true, bool fillY = true, bool rtl = false, bool homogeneous = false, int spacing = 0)
        => new(key, "GtkLabel", x, y, width, height, [], "", "", "", ParentKey: "grid", GridEvidence: new(cell, fillX, fillY, rtl, homogeneous, homogeneous, spacing, spacing));

    public static void UnequalNativeTracks()
    {
        WidgetBounds[] widgets = [Bounds("wide", new(0, 0), 0, 0, 120, 30), Bounds("narrow", new(1, 0), 126, 0, 40, 30), Bounds("lower", new(0, 1), 0, 36, 120, 24)];
        var children = widgets.Select(w => (w.Key, w.GridEvidence!.Cell)).ToArray();
        Require(NativeGridPlacement.Suggest(children, widgets, "grid", 145, 45) == new GridPlacement(1, 1), "Empty cell at unequal row/column intersection was not suggested.");
        Require(NativeGridPlacement.Suggest(children, widgets, "grid", 123, 45) == null, "Spacing gap was guessed as a track.");
        Require(NativeGridPlacement.Suggest(children, widgets, "other", 145, 45) == null, "Unrelated parent evidence accepted.");
    }

    public static void NativeSpanRtlAndUnknown()
    {
        var spanning = Bounds("span", new(-2, 4, 3, 1), 0, 10, 100, 20, rtl: true, homogeneous: true, spacing: 5);
        var children = new[] { (spanning.Key, spanning.GridEvidence!.Cell) };
        Require(NativeGridPlacement.Suggest(children, [spanning], "grid", 10, 20) == new GridPlacement(0, 4), "RTL span mapping failed.");
        Require(NativeGridPlacement.Suggest(children, [spanning], "grid", 90, 20) == new GridPlacement(-2, 4), "RTL signed coordinate mapping failed.");
        var ambiguous = spanning with { GridEvidence = spanning.GridEvidence! with { ColumnHomogeneous = false } };
        Require(NativeGridPlacement.Suggest(children, [ambiguous], "grid", 10, 20) == null, "Unequal spanning tracks were guessed.");
        var notFill = spanning with { GridEvidence = spanning.GridEvidence! with { FillX = false } };
        Require(NativeGridPlacement.Suggest(children, [notFill], "grid", 10, 20) == null, "Non-fill allocation was treated as a track.");
        Require(NativeGridPlacement.Suggest([("span", new GridPlacement(1, 4))], [spanning], "grid", 10, 20) == null, "Stale source positions were accepted.");
    }

    public static void DynamicLayoutFields()
    {
        var (source, ui) = Document("<object class=\"ExampleContainer\"><child><object class=\"GtkLabel\"><layout><property name=\"offset\">4</property><property name=\"locked\" bind-source=\"model\" bind-property=\"locked\"/></layout></object></child></object>");
        var child = ui.Objects[1];
        NativeLayoutEvidence evidence = new("ExampleLayout", "ExampleChild", [new("offset", "gint", "0", "Offset", true, [], "-10", "10", Observed: "4"), new("locked", "gboolean", "false", "Bound", true, [], Observed: "false"), new("scale", "gdouble", "1", "Scale", true, [], "0", "10", Observed: "1"), new("internal", "gint", "0", "Read only", false, [])], "n0");
        var fields = ui.NativeLayoutFields(child, evidence);
        Require(fields.Count == 3 && fields.All(f => f.Name != "locked"), "Bound layout field was exposed.");
        var before = source.Text;
        Reject(() => ui.SetNativeLayout(child, evidence, "offset", "11"));
        Reject(() => ui.SetNativeLayout(child, evidence, "scale", "NaN"));
        Reject(() => ui.SetNativeLayout(child, evidence, "internal", "1"));
        Reject(() => ui.SetNativeLayout(child, evidence with { ParentKey = "n9" }, "offset", "2"));
        Require(source.Text == before, "Rejected edit changed the source.");
        ui.SetNativeLayout(child, evidence, "offset", "-3");
        Require(source.Text.Contains("name=\"offset\">-3") && source.Text.Contains("bind-source=\"model\""), "Native scalar edit damaged source.");
        source.Undo(); Require(source.Text == before, "Native field edit was not undoable.");
        Reject(() => ui.SetNativeLayout(child, evidence, "offset", "2"));
    }
}
