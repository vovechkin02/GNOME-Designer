using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Semantic Shell component roles mapped to actual native actor names or CSS classes.</summary>
public sealed record ShellDesignRole(string Id, string Title, string[] Properties, string DefaultSelector = "");

/// <summary>Source-backed visual edits for Shell roles. Actor placement remains a separate preview operation.</summary>
public static class ShellDesignAdapters
{
    private static readonly string[] Box = ["width", "height", "min-width", "min-height", "padding", "margin", "spacing", "border-radius", "background-color", "color", "box-shadow"];
    public static IReadOnlyList<ShellDesignRole> Roles { get; } = Array.AsReadOnly(new ShellDesignRole[]
    {
        new("home-button", "Home menu launcher", ["min-width", "min-height", "padding", "border-radius", "background-color", "color", "icon-size"]),
        new("home-menu", "Home menu surface", Box),
        new("home-search", "Home menu search", [.. Box, "font-size", "font-family"]),
        new("home-grid", "Home menu application grid", [.. Box, "icon-size"]),
        new("home-recent", "Home menu recent files", [.. Box, "font-size"]),
        new("home-footer", "Home menu user / power footer", Box),
        new("dock", "Dock surface", Box),
        new("dock-icon", "Dock application icon", ["icon-size", "min-width", "min-height", "padding", "margin", "border-radius", "background-color", "color"]),
        new("dock-indicator", "Dock running indicator", ["min-width", "min-height", "border-radius", "background-color", "margin"]),
        new("notification", "Notification banner", [.. Box, "font-size"], ".notification-banner"),
        new("notification-icon", "Notification icon", ["icon-size", "color", "margin", "padding"]),
        new("top-bar", "Top bar", ["height", "min-height", "padding", "background-color", "color", "font-size", "font-family"], "#panel"),
        new("context-menu", "Context menu", [.. Box, "font-size"], ".popup-menu-content"),
        new("quick-settings", "Quick settings", Box, ".quick-settings")
    });

    public static bool IsSelector(string? value) => value != null && Regex.IsMatch(value, @"\A[.#]-?[_a-zA-Z][_a-zA-Z0-9-]*\z");

    public static ShellActor[] Matches(ShellActor root, string selector) => !IsSelector(selector) ? [] : root.Traverse()
        .Where(actor => actor.Mapped && actor.Visible && actor.Opacity > 0 && actor.Width > 0 && actor.Height > 0 &&
            (selector[0] == '#' ? actor.Name == selector[1..] : actor.Classes.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(selector[1..], StringComparer.Ordinal)))
        .ToArray();

    public static string? Value(SourceDocument document, string selector, string property) => new Stylesheet(document).Rules
        .Where(rule => rule.Selector == selector && (rule.Context?.Length ?? 0) == 0)
        .SelectMany(rule => rule.Declarations).LastOrDefault(value => value.Name == property)?.Value;

    /// <summary>Apply a validated batch in one history entry; untouched syntax is preserved.</summary>
    public static void Apply(SourceDocument document, string snapshot, ShellDesignRole role, string selector, IReadOnlyDictionary<string, string> changes)
    {
        if (document.Text != snapshot) throw new InvalidOperationException("Stylesheet changed. Reopen the adapter.");
        if (!IsSelector(selector)) throw new ArgumentException("Select a native class or actor name.");
        var draft = new SourceDocument(document.Path, snapshot);
        var sheet = new Stylesheet(draft);
        foreach (var (property, value) in changes)
        {
            if (!role.Properties.Contains(property, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Unsupported or empty adapter property: " + property);
            sheet.SetSelectorDeclaration(selector, property, value.Trim());
        }
        document.EnsureUnchangedOnDisk();
        document.Change(draft.Text);
    }
}
