using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class NativeControlTests
{
    public static void Profiles()
    {
        var profiles = MajorisControlProfiles.Create();
        NativeControl.Validate(profiles.Select(profile => profile.Control));
        Require(profiles.Length == 3, "Missing Majoris profiles.");
        Require(profiles.SelectMany(profile => profile.ExpectedTypes).Distinct().Count() == 5, "Incorrect expected GTypes.");
        Require(profiles[0].Control.Version == "2.0" && profiles[2].Control.Backend == "toolbar-abi", "Incorrect upstream profile contract.");
    }

    public static void ManifestValidation()
    {
        Reject([new("Example", "../1", ["Widget"])]);
        Reject([new("Example", "1.0", ["Widget", "Widget"])]);
        Reject([new("Example", "1.0", ["Widget"]), new("Example", "2.0", ["Other"])]);
        Reject([new("MajorisUi", "0", ["Internal"], 4, "toolbar-abi")]);
        Reject([new("MajorisUi", "0", ["Toolbar"], 3, "toolbar-abi")]);
        Reject([new("Example", "1.0", ["Widget"], 4, "arbitrary")]);
        NativeControl.Validate([new("Example", "1.0", ["Widget"], 3), new("Example", "2.0", ["Widget"], 4)]);
    }

    public static void ToolbarLayout()
    {
        const string original = "<interface><requires lib=\"gtk\" version=\"4.0\"/><object class=\"MajorisUiToolbar\" id=\"toolbar\"><property name=\"compact\">true</property></object></interface>";
        var source = new SourceDocument("toolbar.ui", original);
        var ui = new UiDocument(source);
        ui.Add("MajorisUiToolbarGroup", ui.Objects[0]);
        var group = ui.Objects.Single(node => UiDocument.TypeOf(node) == "MajorisUiToolbarGroup");
        ui.Add("GtkButton", group);
        ui.Add("GtkButton", group, 0);
        Require(ui.Objects.Count == 4 && UiDocument.Get(ui.Objects[0], "compact") == "true", "Toolbar child insertion failed.");
        Require(!ContainerLayout.CanContain(true, "MajorisUiToolbar") && !ContainerLayout.CanContain(false, "ImageKitView"), "Unsupported container accepted.");
        source.Undo(); source.Undo(); source.Undo();
        Require(source.Text == original, "Toolbar editing did not undo to original.");
    }

    private static void Reject(NativeControl[] entries)
    {
        try { NativeControl.Validate(entries); }
        catch (FormatException) { return; }
        throw new InvalidOperationException("Invalid native control manifest accepted.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
