using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class ShellAdapterTests
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void RoleMapping()
    {
        Require(ShellDesignAdapters.Roles.Select(r => r.Id).Distinct().Count() == ShellDesignAdapters.Roles.Count, "Duplicate role.");
        Require(ShellDesignAdapters.Roles.First(r => r.Id == "home-button").DefaultSelector == "", "Invented Majoris selector.");
        var dock = new ShellActor("stage/0", "dock", "StBoxLayout", "majoris-dock dock", "", 1, 2, 200, 40, true, true, []);
        var hidden = dock with { Key = "stage/1", Mapped = false };
        var root = new ShellActor("stage", "", "Stage", "", "", 0, 0, 800, 600, true, true, [dock, hidden]);
        Require(ShellDesignAdapters.Matches(root, "#dock").Length == 1 && ShellDesignAdapters.Matches(root, ".dock").Length == 1, "Visible matches were not exact.");
        Require(ShellDesignAdapters.Matches(root, ".ock").Length == 0 && !ShellDesignAdapters.IsSelector(".dock:hover"), "Invalid selector accepted.");
    }

    public static void BatchSourceEdits()
    {
        const string original = "/* preserve */\n.dock { padding: 8px; }\n@media (test) { .dock { padding: 4px; } }";
        var source = new SourceDocument("gnome-shell.css", original);
        var role = ShellDesignAdapters.Roles.First(r => r.Id == "dock");
        ShellDesignAdapters.Apply(source, original, role, ".dock", new Dictionary<string, string> { ["padding"] = "16px", ["border-radius"] = "8px" });
        Require(ShellDesignAdapters.Value(source, ".dock", "padding") == "16px" && source.Text.Contains("padding: 4px;") && source.Text.Contains("/* preserve */"), "Batch source preservation failed.");
        source.Undo(); Require(source.Text == original && !source.CanUndo, "Batch was not atomic.");
        source.Redo(); Require(ShellDesignAdapters.Value(source, ".dock", "border-radius") == "8px", "Redo failed.");
    }

    public static void RejectedEdits()
    {
        var source = new SourceDocument("gnome-shell.css", ".dock { padding: 8px; }");
        var role = ShellDesignAdapters.Roles.First(r => r.Id == "dock");
        var original = source.Text;
        foreach (var changes in new[] { new Dictionary<string, string> { ["padding"] = "16px", ["unsupported"] = "1" }, new Dictionary<string, string> { ["padding"] = "8px; color: red" } })
        {
            try { ShellDesignAdapters.Apply(source, original, role, ".dock", changes); throw new Exception("Invalid edit accepted."); }
            catch (ArgumentException) { }
            Require(source.Text == original && !source.CanUndo, "Rejected edit changed source.");
        }
        source.Change(original + "\n/* external draft */");
        try { ShellDesignAdapters.Apply(source, original, role, ".dock", new Dictionary<string, string>()); throw new Exception("Stale edit accepted."); }
        catch (InvalidOperationException) { }
    }

    public static void ProfileAndFrame()
    {
        var profile = new DesignerProject { ShellRoleSelectors = new Dictionary<string, string> { ["dock"] = ".my-dock" } };
        var restored = JsonSerializer.Deserialize<DesignerProject>(JsonSerializer.Serialize(profile))!;
        Require(restored.ShellRoleSelectors["dock"] == ".my-dock", "Mapping not persisted.");
        var root = new ShellActor("stage", "", "Stage", "", "", 0, 0, 800, 600, true, true, []);
        var frame = new ShellFrame(1, 1, 800, 600, 0, 0, "png", root, 2, 2, "", "desktop", 1, "", StyleMode: "base", LayoutStatus: "preview");
        var parsed = ShellFrame.Parse(JsonSerializer.Serialize(frame, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Require(parsed.StyleMode == "base" && parsed.LayoutStatus == "preview", "Frame status lost.");
    }
}
