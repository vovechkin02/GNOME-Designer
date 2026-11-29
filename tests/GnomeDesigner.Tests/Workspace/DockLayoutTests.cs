using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

/// <summary>Tests the persistent docking model independently of WinForms.</summary>
internal static class DockLayoutTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Defaults()
    {
        var layout = DockLayout.Default();
        Require(layout.IsValid(), "The default layout is invalid.");
        Require(layout.Root.Descendants().Count(node => node.IsDocument) == 1, "The document surface is not unique.");
        Require(layout.GroupFor("Project")!.Id == layout.GroupFor("Toolbox")!.Id, "Default tool grouping changed.");
        Require(layout.GroupFor("Problems")!.Id == layout.GroupFor("Output")!.Id, "Default diagnostics grouping changed.");
    }

    public static void TabMoves()
    {
        var original = DockLayout.Default();
        var left = original.GroupFor("Project")!;
        var layout = original.Move(["Toolbox"], left.Id, DockPlacement.Tabs, 0);
        Require(layout.GroupFor("Project")!.Tabs.SequenceEqual(new[] { "Toolbox", "Project" }), "Same-group insertion order was wrong.");
        var styles = layout.GroupFor("Outline")!;
        layout = layout.Move(["Toolbox", "Project"], styles.Id, DockPlacement.Tabs, 1);
        Require(layout.IsValid() && layout.Find(left.Id) == null, "Empty group was not pruned.");
        Require(layout.Find(styles.Id)!.Tabs.SequenceEqual(new[] { "Outline", "Toolbox", "Project", "CSS rules", "Tokens" }), "Group merge lost order.");
        Require(layout.Find(styles.Id)!.Selected == "Toolbox", "Moved tab not selected.");
        Require(original.Find(left.Id)!.Tabs.SequenceEqual(new[] { "Project", "Toolbox" }), "Input layout was mutated.");
    }

    public static void NestedSplits()
    {
        var layout = DockLayout.Default();
        var document = DockNode.DocumentId;
        layout = layout.Move(["Toolbox"], document, DockPlacement.Top);
        var toolbox = layout.GroupFor("Toolbox")!;
        var split = layout.Nodes().Single(node => node.First?.Id == toolbox.Id && node.Second?.Id == document);
        Require(split.Axis == DockAxis.Rows && split.Ratio == .30, "Top split was incorrect.");
        layout = layout.Move(["Tokens"], toolbox.Id, DockPlacement.Right);
        var nested = layout.Nodes().Single(node => node.First?.Id == toolbox.Id && node.Second?.Tabs.Contains("Tokens") == true);
        Require(nested.Axis == DockAxis.Columns && nested.Ratio == .70, "Nested right split was incorrect.");
        layout = layout.Move(["Tokens"], layout.GroupFor("Properties")!.Id, DockPlacement.Tabs);
        Require(layout.Find(nested.Id) == null && layout.IsValid(), "Redundant split was not collapsed.");
        layout = layout.MoveToEdge(["Toolbox"], DockEdge.Bottom);
        Require(layout.Root.Axis == DockAxis.Rows && layout.Root.Second!.Tabs.SequenceEqual(new[] { "Toolbox" }) && layout.IsValid(), "Root edge docking failed.");
    }

    public static void ProtectedDocument()
    {
        var layout = DockLayout.Default();
        Require(ReferenceEquals(layout.Move(["Toolbox"], DockNode.DocumentId, DockPlacement.Tabs), layout), "Document accepted a tool tab.");
        var single = layout.GroupFor("Properties")!;
        Require(ReferenceEquals(layout.Move(["Properties"], single.Id, DockPlacement.Left), layout), "Self split lost its target.");
        try { layout.Float([DockNode.DocumentId], new(0, 0, 400, 400)); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Document was allowed to float.");
    }

    public static void FloatingTrees()
    {
        var layout = DockLayout.Default();
        var oldHome = layout.GroupFor("Outline")!.Id;
        layout = layout.Float(["Outline", "CSS rules"], new(100, 200, 450, 500));
        var window = layout.Floating.Single();
        Require(layout.IsValid() && !layout.IsInMain("Outline") && layout.IsInMain("Tokens"), "Floating changed unrelated tools.");
        layout = layout.Move(["Properties"], window.Root.Id, DockPlacement.Bottom);
        Require(layout.Floating.Single().Root.Axis == DockAxis.Rows && !layout.IsInMain("Properties"), "Floating tree could not split.");
        layout = layout.SetBounds(window.Id, new(-1000, 120, 610, 390));
        Require(layout.Floating.Single().Bounds.X == -1000 && layout.Floating.Single().Bounds.Width == 610, "Floating bounds not retained.");
        layout = layout.Move(["Properties"], layout.GroupFor("Outline")!.Id, DockPlacement.Tabs);
        Require(!layout.Floating.Single().Root.IsSplit && layout.IsValid(), "Floating empty split did not collapse.");
        layout = layout.RestoreAll();
        Require(layout.Floating.Length == 0 && layout.Parked.Length == 0 && layout.IsValid(), "Restore-all did not redock all tools.");
        Require(layout.GroupFor("Outline")!.Id == oldHome && layout.GroupFor("CSS rules")!.Id == oldHome, "Surviving home group was not restored.");
    }

    public static void ParkAndRestore()
    {
        var layout = DockLayout.Default();
        var home = layout.GroupFor("Project")!.Id;
        layout = layout.Park("Project", DockEdge.Top, false);
        Require(layout.Parked.Single() == new DockParked("Project", DockEdge.Top, false) && layout.GroupFor("Project") == null, "Auto-hide did not detach the tool.");
        layout = layout.Restore("Project");
        Require(layout.GroupFor("Project")!.Id == home, "Pin failed to recover the surviving group.");
        layout = layout.Float(["Project", "Toolbox"], new(0, 0, 400, 500));
        layout = layout.Park("Project", DockEdge.Right, true);
        Require(layout.Parked.Single().Hidden && layout.Floating.Single().Root.Tabs.SequenceEqual(new[] { "Toolbox" }), "Hiding from a floating group failed.");
        layout = layout.RestoreAll();
        Require(layout.GroupFor("Project")!.Id == layout.GroupFor("Toolbox")!.Id && layout.IsValid(), "Entire removed home group did not reunite.");
    }

    public static void Persistence()
    {
        var layout = DockLayout.Default().Park("Toolbox", DockEdge.Left, false).Park("Tokens", DockEdge.Bottom, true).Float(["Outline"], new(-900, 100, 400, 450));
        var split = layout.Root.Id;
        layout = layout.Resize(split, .62);
        var diagnostics = layout.GroupFor("Problems")!;
        layout = layout.Select(diagnostics.Id, "Output");
        var json = JsonSerializer.Serialize(layout);
        var restored = JsonSerializer.Deserialize<DockLayout>(json)!;
        Require(restored.IsValid() && restored.Root.Ratio == .62 && restored.Find(diagnostics.Id)!.Selected == "Output", "Split or active tab failed to round-trip.");
        Require(restored.Parked.SequenceEqual(layout.Parked) && restored.Floating.Single().Bounds == layout.Floating.Single().Bounds, "Parked/floating state failed to round-trip.");
        Require(JsonSerializer.Serialize(restored) == json, "Round-trip changed serialized state.");
    }

    public static void RejectCorruption()
    {
        var layout = DockLayout.Default();
        Require(!(layout with { Version = 99 }).IsValid(), "Unknown schema version accepted.");
        Require(!(layout with { Parked = [new("Project", DockEdge.Left, false)] }).IsValid(), "Duplicate panel accepted.");
        Require(!(layout with { Root = DockNode.Group("Project") }).IsValid(), "Missing document/tools accepted.");
        Require(!(layout with { Root = layout.Root with { Ratio = double.NaN } }).IsValid(), "Invalid split ratio accepted.");
        var invalid = layout.Float(["Properties"], new(0, 0, 20, 20));
        Require(!invalid.IsValid(), "Invalid floating bounds accepted.");
        Require(!(layout with { Root = layout.Root with { Axis = (DockAxis)99 } }).IsValid(), "Unknown axis accepted.");
    }

    public static void LegacyMigration()
    {
        var locations = new Dictionary<string, string> { ["Project / Toolbox"] = "Properties", ["Properties"] = "Project / Toolbox", ["Outline / Styles"] = "Outline / Styles", ["Diagnostics"] = "Diagnostics" };
        var layout = DockLayout.FromLegacy(locations, new Dictionary<string, int[]> { ["Diagnostics"] = [30, 50, 450, 400] });
        Require(layout.IsValid() && layout.Root.First!.Tabs.SequenceEqual(new[] { "Properties" }), "Legacy swap did not migrate.");
        Require(layout.Floating.Single().Root.Tabs.SequenceEqual(new[] { "Problems", "Output" }), "Legacy floating group did not migrate.");
        Require(DockLayout.FromLegacy(new Dictionary<string, string> { ["unknown"] = "invalid" }, null).IsValid(), "Invalid legacy data prevented recovery.");
    }

    public static void RepeatedTransitions()
    {
        var random = new Random(42);
        var layout = DockLayout.Default();
        for (var index = 0; index < 500; index++)
        {
            var panel = DockLayout.ToolNames[random.Next(DockLayout.ToolNames.Count)];
            var targets = layout.Nodes().Where(node => !node.IsSplit).ToArray();
            var target = targets[random.Next(targets.Length)];
            var edge = (DockEdge)random.Next(4);
            layout = random.Next(7) switch
            {
                0 => layout.Park(panel, edge, false),
                1 => layout.Park(panel, edge, true),
                2 => layout.Float([panel], new(100, 100, 400, 450)),
                3 => layout.Move([panel], target.Id, (DockPlacement)random.Next(5)),
                4 => layout.MoveToEdge([panel], edge),
                5 => layout.Restore(panel),
                _ => layout.RestoreAll()
            };
            Require(layout.IsValid(), $"Transition {index} violated layout invariants.");
        }
    }
}
