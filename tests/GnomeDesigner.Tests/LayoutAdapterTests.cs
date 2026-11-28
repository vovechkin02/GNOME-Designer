using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class LayoutAdapterTests
{
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException or FormatException) { return; }
        throw new Exception("Expected edit rejection.");
    }

    private static (SourceDocument Source, UiDocument Ui) Document(string content, bool gtk3 = false)
    {
        var source = new SourceDocument("layout.ui", $"<interface><requires lib=\"{(gtk3 ? "gtk+" : "gtk")}\" version=\"{(gtk3 ? "3.24" : "4.0")}\"/>{content}</interface>");
        return (source, new UiDocument(source));
    }

    public static void GridExactPlacement()
    {
        foreach (var gtk3 in new[] { true, false })
        {
            var (source, ui) = Document("<object class=\"GtkGrid\"/>", gtk3);
            var original = source.Text;
            var node = ui.FindKey(ui.Add("GtkButton", ui.Objects[0], placement: new(Grid: new(-2, 3, 2, 4))))!;
            Require(ui.GetGridPlacement(node) == new GridPlacement(-2, 3, 2, 4), "Explicit placement not preserved.");
            Require(source.Text.Contains(gtk3 ? "<packing>" : "<layout>"), "Wrong layout dialect.");
            source.Undo();
            Require(source.Text == original, "Insertion did not undo atomically.");
        }
    }

    public static void GridCollisions()
    {
        var (source, ui) = Document("<object class=\"GtkGrid\"/>");
        var grid = ui.Objects[0];
        var first = ui.FindKey(ui.Add("GtkButton", grid, placement: new(Grid: new(0, 0, 2, 2))))!;
        var second = ui.FindKey(ui.Add("GtkLabel", grid, placement: new(Grid: new(2, 0))))!;
        var before = source.Text;
        Reject(() => ui.PlaceGrid(second, new(1, 1)));
        Reject(() => ui.Add("GtkEntry", grid, placement: new(Grid: new(0, 1))));
        Reject(() => ui.PlaceGrid(first, new(int.MaxValue, 0)));
        Require(source.Text == before && ui.Objects.Count == 3, "Rejected placement changed the source.");
        ui.PlaceGrid(second, new(-1, 0));
        Require(ui.GetGridPlacement(second).Column == -1, "Grid move failed.");
    }

    public static void GridTracks()
    {
        foreach (var gtk3 in new[] { true, false })
        {
            var (source, ui) = Document("<object class=\"GtkGrid\"/>", gtk3);
            var grid = ui.Objects[0];
            var spanning = ui.FindKey(ui.Add("GtkButton", grid, placement: new(Grid: new(0, 0, 3, 2))))!;
            var later = ui.FindKey(ui.Add("GtkLabel", grid, placement: new(Grid: new(3, 2))))!;
            var before = source.Text;
            ui.ChangeGridTrack(grid, true, 1, true);
            Require(ui.GetGridPlacement(spanning).ColumnSpan == 4 && ui.GetGridPlacement(later).Column == 4, "Track insertion did not adjust spans.");
            ui.ChangeGridTrack(grid, true, 1, false);
            Require(ui.GetGridPlacement(spanning).ColumnSpan == 3 && ui.GetGridPlacement(later).Column == 3, "Track removal did not adjust spans.");
            Reject(() => ui.ChangeGridTrack(grid, false, 2, false));
            Require(ui.GetGridPlacement(later).Row == 2, "Rejected deletion changed a child.");
            source.Undo(); source.Undo();
            Require(source.Text == before, "Track edits did not undo atomically.");
        }
    }

    public static void BoundGridPreservation()
    {
        var (source, ui) = Document("<object class=\"GtkGrid\"><child><object class=\"GtkLabel\"><layout><property name=\"row\" bind-source=\"model\" bind-property=\"row\"/></layout></object></child></object>");
        var original = source.Text;
        Reject(() => ui.ChangeGridTrack(ui.Objects[0], false, 0, true));
        Reject(() => ui.PlaceGrid(ui.Objects[1], new(0, 2)));
        Require(source.Text == original, "Bound metadata overwritten.");
    }

    public static void FixedCoordinates()
    {
        foreach (var gtk3 in new[] { true, false })
        {
            var (source, ui) = Document("<object class=\"GtkFixed\"/>", gtk3);
            var node = ui.FindKey(ui.Add("GtkButton", ui.Objects[0], placement: new(X: -20, Y: 45)))!;
            Require(ui.TryFixedPosition(node, out var x, out var y) && x == -20 && y == 45, "Fixed insertion lost position.");
            var before = source.Text;
            ui.PlaceFixed(node, 30, -4);
            Require(ui.TryFixedPosition(node, out x, out y) && x == 30 && y == -4, "Fixed move failed.");
            Require(source.Text.Contains(gtk3 ? "name=\"x\">30" : "translate(30, -4)"), "Wrong fixed serialization.");
            source.Undo(); Require(source.Text == before, "Fixed move must undo in one step.");
        }
    }

    public static void ComplexFixedPreservation()
    {
        var (source, ui) = Document("<object class=\"GtkFixed\"><child><object class=\"GtkButton\"><layout><property name=\"transform\">translate(1, 2) rotate(30)</property></layout></object></child></object>");
        var before = source.Text;
        Require(!ui.TryFixedPosition(ui.Objects[1], out _, out _) && ui.LayoutFields(ui.Objects[1]).Count == 0, "Complex transform advertised as editable.");
        Reject(() => ui.PlaceFixed(ui.Objects[1], 10, 10));
        Require(source.Text == before, "Complex transform overwritten.");
    }

    public static void NamedSlots()
    {
        var (source, ui) = Document("<object class=\"AdwToolbarView\"/>");
        var toolbar = ui.Objects[0];
        ui.Add("AdwHeaderBar", toolbar, placement: new(Slot: "top"));
        ui.Add("GtkBox", toolbar, placement: new(Slot: "content"));
        ui.Add("GtkActionBar", toolbar, placement: new(Slot: "bottom"));
        var before = source.Text;
        Reject(() => ui.Add("GtkBox", toolbar, placement: new(Slot: "content")));
        Require(source.Text == before && toolbar.Elements("child").Count() == 2 && toolbar.Element("property")?.Attribute("name")?.Value == "content", "Toolbar slot encoding or capacity failed.");
        var (_, split) = Document("<object class=\"AdwNavigationSplitView\"/>");
        Reject(() => split.Add("GtkButton", split.Objects[0], placement: new(Slot: "sidebar")));
        split.Add("AdwNavigationPage", split.Objects[0], placement: new(Slot: "sidebar"));
        Require(split.Objects[1].Parent?.Attribute("name")?.Value == "sidebar", "Split slot failed.");
    }

    public static void WindowAndCenterSlots()
    {
        var (_, ui) = Document("<object class=\"GtkWindow\"/>");
        var root = ui.Objects[0];
        ui.Add("GtkHeaderBar", root, placement: new(Slot: "titlebar"));
        var center = ui.FindKey(ui.Add("GtkCenterBox", root))!;
        ui.Add("GtkLabel", center, placement: new(Slot: "end"));
        ui.Add("GtkButton", center, placement: new(Slot: "center"));
        Require(center.Elements("property").Select(p => p.Attribute("name")!.Value).SequenceEqual(new[] { "end-widget", "center-widget" }), "CenterBox named slot failed.");
        Reject(() => ui.Add("GtkLabel", center, placement: new(Slot: "end")));
        Require(root.Elements("child").Count() == 2, "Window titlebar blocks content.");
    }

    public static void MoveNamedSlot()
    {
        var (source, ui) = Document("<object class=\"GtkCenterBox\"/>");
        var parent = ui.Objects[0];
        var child = ui.FindKey(ui.Add("GtkLabel", parent, placement: new(Slot: "start")))!;
        var id = UiDocument.IdOf(child);
        var before = source.Text;
        child = ui.FindKey(ui.ChangeChildSlot(child, "center"))!;
        Require(ui.ChildSlot(child) == "center" && UiDocument.IdOf(child) == id, "Named slot move failed.");
        ui.Add("GtkButton", parent, placement: new(Slot: "end"));
        var after = source.Text;
        Reject(() => ui.ChangeChildSlot(child, "end"));
        Require(source.Text == after && ui.ChildSlot(child) == "center", "Occupied slot replaced a child.");
        source.Undo(); source.Undo(); Require(source.Text == before, "Slot move undo failed.");
    }

    public static void StackPages()
    {
        foreach (var gtk3 in new[] { true, false })
        {
            var (_, ui) = Document("<object class=\"GtkStack\"/>", gtk3);
            var stack = ui.Objects[0];
            var first = ui.FindKey(ui.Add("GtkLabel", stack))!;
            var second = ui.FindKey(ui.Add("GtkButton", stack))!;
            var names = gtk3 ? stack.Descendants("packing").Select(p => p.Elements("property").First(v => v.Attribute("name")?.Value == "name").Value) : stack.Elements("child").Select(c => UiDocument.Get(c.Element("object")!, "name")!);
            Require(names.SequenceEqual(new[] { "page-1", "page-2" }), "Page names are not unique.");
            if (!gtk3) Require(UiDocument.TypeOf(UiDocument.ParentOf(first)!) == "GtkStackPage" && UiDocument.TypeOf(UiDocument.ParentOf(second)!) == "GtkStackPage", "GTK4 page metadata absent.");
        }
    }

    public static void NotebookPages()
    {
        var (source, ui) = Document("<object class=\"GtkNotebook\"/>");
        var notebook = ui.Objects[0];
        var first = ui.FindKey(ui.Add("GtkLabel", notebook))!;
        ui.Add("GtkButton", notebook);
        var before = source.Text;
        ui.Move(first, 1);
        Require(notebook.Elements("child").Select(c => c.Element("object")!.Attribute("class")!.Value).SequenceEqual(new[] { "GtkButton", "GtkLabel", "GtkLabel", "GtkLabel" }), "Tab wrapper lost association.");
        ui.Delete(first);
        Require(notebook.Elements("child").Count() == 2, "Companion label not removed.");
        source.Undo(); source.Undo(); Require(source.Text == before, "Notebook changes were not atomic.");
    }

    public static void ReparentPlacement()
    {
        var (source, ui) = Document("<object class=\"GtkBox\"><child><object class=\"GtkButton\" id=\"button\"><signal name=\"clicked\" handler=\"handle\"/></object></child><child><object class=\"GtkGrid\"/></child></object>");
        var node = ui.Objects[1];
        var grid = ui.Objects[2];
        var moved = ui.FindKey(ui.Reparent(node, grid, new(Grid: new(1, 2, 2, 1))))!;
        Require(UiDocument.IdOf(moved) == "button" && source.Text.Contains("handler=\"handle\"") && ui.GetGridPlacement(moved) == new GridPlacement(1, 2, 2, 1), "Reparent lost layout, identity or signal.");
    }

    public static void StaleRevisionAndToolkit()
    {
        var source = new SourceDocument("legacy.glade", "<interface><object class=\"GtkFixed\"/></interface>");
        var ui = new UiDocument(source);
        Require(ui.IsGtk3, "Legacy file without requires was not recognized.");
        source.Change("<interface><object class=\"GtkBox\"/></interface>");
        var before = source.Text;
        Reject(() => ui.Add("GtkLabel", ui.Objects[0]));
        Require(source.Text == before, "Stale dialog overwrote newer source.");
        var explicit4 = new SourceDocument("legacy.glade", "<interface><requires lib=\"gtk\" version=\"4.0\"/></interface>");
        Require(!new UiDocument(explicit4, true).IsGtk3, "Explicit toolkit requirement ignored.");
    }
}
