namespace GnomeDesigner.Core;

/// <summary>Token namespaces are independent even when their names look alike.</summary>
public enum ThemeTokenKind { GtkColor, CustomProperty, SassVariable }

public enum ThemeVariant { Shared, Light, Dark }

/// <summary>Identifies a token by its exact, case-sensitive spelling.</summary>
public sealed record ThemeTokenKey(ThemeTokenKind Kind, string Name)
{
    public override string ToString() => Kind == ThemeTokenKind.GtkColor ? "@" + Name : Name;
}

/// <summary>Source-backed definition or reference; offsets refer to the scanned snapshot.</summary>
public sealed record ThemeTokenOccurrence(ThemeTokenKey Key, string Path, int Start, int Length,
    int Line, bool IsDefinition, string Context, int ValueStart = -1, int ValueLength = 0,
    string Value = "", ThemeTokenKey? Owner = null, bool HasFallback = false);

public sealed record ThemeImport(string Path, int Line, string Target, string? ResolvedPath);

public sealed record ThemeTokenDiagnostic(string Path, int Line, string Message);

public sealed record ThemeTokenFile(string Path, string Text, ThemeVariant Variant = ThemeVariant.Shared);

/// <summary>Source changes are prepared against an immutable snapshot before applying them.</summary>
public sealed record ThemeTokenChange(string Path, string Before, string After);
