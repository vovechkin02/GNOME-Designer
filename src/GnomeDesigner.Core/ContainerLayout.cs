using System.Globalization;

namespace GnomeDesigner.Core;

public sealed record LayoutField(string Name, string Default, string[] Choices, bool Integer = false, int Minimum = 0);

/// <summary>Describes supported child layout metadata separately from widget properties.</summary>
public static class ContainerLayout
{
    public static IReadOnlyList<LayoutField> Fields(bool gtk3, string parent) => (gtk3, parent) switch
    {
        (true, "GtkGrid") => [Coordinate("left-attach"), Coordinate("top-attach"), Number("width", 1), Number("height", 1)],
        (false, "GtkGrid") => [Coordinate("column"), Coordinate("row"), Number("column-span", 1), Number("row-span", 1)],
        (true, "GtkBox" or "GtkHBox" or "GtkVBox") => [Boolean("expand"), Boolean("fill", true), Number("padding"), PackType()],
        (true, "GtkButtonBox") => [Boolean("expand"), Boolean("fill", true), Number("padding"), PackType(), Boolean("secondary"), Boolean("non-homogeneous")],
        (true, "GtkHeaderBar" or "GtkActionBar") => [PackType()],
        (true, "GtkFixed" or "GtkLayout") => [Coordinate("x"), Coordinate("y")],
        (false, "GtkFixed") => [Coordinate("x"), Coordinate("y")],
        (true, "GtkPaned") => [Boolean("resize"), Boolean("shrink", true)],
        (true, "GtkStack") => [new("name", "", []), new("title", "", []), new("icon-name", "", []), Boolean("needs-attention")],
        (true, "GtkAssistant") => [new("title", "", []), new("page-type", "content", ["content", "intro", "confirm", "summary", "progress", "custom"]), Boolean("complete")],
        (true, "GtkNotebook") => [Boolean("tab-expand"), Boolean("tab-fill", true), Boolean("reorderable"), Boolean("detachable")],
        (true, "GtkOverlay") => [Boolean("pass-through")],
        (false, "GtkOverlay") => [Boolean("measure"), Boolean("clip-overlay")],
        _ => []
    };

    public static bool IsFixed(bool gtk3, string type) => type == "GtkFixed" || gtk3 && type == "GtkLayout";
    public static bool IsSequence(bool gtk3, string type) => type is "GtkBox" or "GtkListBox" or "GtkFlowBox" || gtk3 && type is ("GtkButtonBox" or "GtkHBox" or "GtkVBox" or "GtkAssistant") || !gtk3 && type is ("MajorisUiToolbar" or "MajorisUiToolbarGroup" or "AdwCarousel" or "AdwWrapBox" or "GtkAssistant");

    public static bool CanContain(bool gtk3, string type) => IsSequence(gtk3, type) || IsFixed(gtk3, type) || type is "GtkGrid" or "GtkPaned" or "GtkStack" or "GtkNotebook" or "GtkOverlay" or "GtkWindow" or "GtkApplicationWindow" or "GtkHeaderBar" or "GtkActionBar" or "GtkScrolledWindow" or "GtkFrame" or "GtkButton" or "GtkRevealer" or "GtkViewport" or "GtkAspectFrame" or "GtkListBoxRow" or "GtkFlowBoxChild" or "GtkExpander" or "GtkPopover" or "GtkSearchBar" || !gtk3 && type is ("GtkCenterBox" or "GtkStackPage" or "AdwApplicationWindow" or "AdwWindow" or "AdwBin" or "AdwToolbarView" or "AdwNavigationPage" or "AdwNavigationView" or "AdwNavigationSplitView" or "AdwOverlaySplitView" or "AdwHeaderBar" or "AdwPreferencesPage" or "AdwPreferencesGroup" or "AdwToastOverlay" or "AdwClamp" or "AdwClampScrollable" or "AdwStatusPage" or "AdwActionRow" or "AdwEntryRow" or "AdwExpanderRow" or "AdwViewStack" or "AdwViewStackPage" or "GtkMenuButton" or "GtkTreeExpander" or "GtkAssistantPage" or "AdwFlap" or "AdwBreakpointBin" or "AdwCarousel");

    /// <summary>Explicit slot identifiers used by the visual insertion dialog.</summary>
    public static string[] Slots(bool gtk3, string parent) => (gtk3, parent) switch
    {
        (_, "GtkWindow" or "GtkApplicationWindow") => ["content", "titlebar"],
        (_, "GtkHeaderBar") or (false, "AdwHeaderBar") => ["start", "end", "title"],
        (_, "GtkActionBar") => ["start", "end", "center"],
        (_, "GtkFrame" or "GtkExpander") => ["content", "label"],
        (false, "GtkMenuButton") => ["content", "popover"],
        (false, "AdwFlap") => ["content", "flap", "separator"],
        (_, "GtkNotebook") => ["page", "action-start", "action-end"],
        (_, "GtkOverlay") => ["content", "overlay"],
        (false, "GtkPaned") => ["start", "end"],
        (false, "GtkCenterBox") => ["start", "center", "end"],
        (false, "AdwToolbarView") => ["content", "top", "bottom"],
        (false, "AdwOverlaySplitView" or "AdwNavigationSplitView") => ["content", "sidebar"],
        (false, "AdwActionRow") => ["prefix", "suffix"],
        (false, "AdwEntryRow") => ["suffix"],
        (false, "AdwExpanderRow") => ["row", "suffix"],
        _ => []
    };

    public static IReadOnlyList<LayoutField> PageFields(string type) => type switch
    {
        "GtkNotebookPage" => [new("tab-label", "", []), new("menu-label", "", []), Boolean("tab-expand"), Boolean("tab-fill", true), Boolean("reorderable"), Boolean("detachable")],
        "GtkAssistantPage" => [new("title", "", []), new("page-type", "content", ["content", "intro", "confirm", "summary", "progress", "custom"]), Boolean("complete")],
        "GtkStackPage" => [new("name", "", []), new("title", "", []), new("icon-name", "", []), Boolean("needs-attention"), Boolean("visible", true), Boolean("use-underline")],
        "AdwViewStackPage" => [new("name", "", []), new("title", "", []), new("icon-name", "", []), Boolean("needs-attention"), Boolean("visible", true), Boolean("use-underline"), Number("badge-number")],
        _ => []
    };

    private static LayoutField Coordinate(string name) => Number(name, 0, int.MinValue);
    private static LayoutField Number(string name, int value = 0, int? minimum = null)
        => new(name, value.ToString(CultureInfo.InvariantCulture), [], true, minimum ?? value);
    private static LayoutField Boolean(string name, bool value = false)
        => new(name, value ? "true" : "false", ["true", "false"]);
    private static LayoutField PackType() => new("pack-type", "start", ["start", "end"]);

    public static void Validate(LayoutField field, string value)
    {
        if (field.Integer && (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < field.Minimum))
            throw new ArgumentException($"{field.Name} requires an integer of at least {field.Minimum}.");
        if (field.Choices.Length > 0 && !field.Choices.Contains(value, StringComparer.Ordinal))
            throw new ArgumentException($"{field.Name} requires one of: {string.Join(", ", field.Choices)}.");
    }
}
