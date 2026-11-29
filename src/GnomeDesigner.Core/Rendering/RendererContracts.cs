namespace GnomeDesigner.Core;

public sealed record WidgetProperty(string Name, string Type, string Default, string Description, bool Writable, string[] Choices, string Minimum = "", string Maximum = "", bool ConstructOnly = false, bool IsFlags = false, bool Deprecated = false);
public sealed record WidgetType(string Name, string Parent, WidgetProperty[] Properties, string NativeOrigin = "");
public sealed record WidgetBounds(string Key, string Type, double X, double Y, double Width, double Height, string[] Classes, string Foreground, string Font, string State, string CssName = "", string? ParentKey = null, string Orientation = "", CssNode[]? Ancestry = null, Dictionary<string, string>? ComputedStyle = null, WidgetAccessibility? Accessibility = null, string NativeOrigin = "", Dictionary<string, string>? NativeValues = null, GridEvidence? GridEvidence = null, NativeLayoutEvidence? LayoutEvidence = null);
public sealed record NativeCssSource(string Property, string Path, int Line, int Column, bool Staged, int EndLine = 0, int EndColumn = 0, string? LineText = null, string? EndLineText = null);
public sealed record NativeCssDump(string Text, NativeCssSource[]? Provenance = null, CssNode[]? Ancestry = null, Dictionary<string, string>? Computed = null, int GtkVersion = 0, NativeCssNode[]? Nodes = null, string NodeWarning = "", Dictionary<string, string>? NamedColors = null, int GtkMinor = 0);
public sealed record RenderFrame(string Png, int Width, int Height, WidgetBounds[] Widgets, string[] Warnings, PreviewQuality? Quality = null);

