using System.ComponentModel;
using System.Text.Json;

namespace GnomeDesigner.Core;

public enum DesignSeverity { Off, Info, Warning, Error }

/// <summary>Exact rule ID and optional repository-relative path/target wildcard; a reason is required.</summary>
public sealed class DesignException
{
    public string Rule { get; set; } = "";
    public string Path { get; set; } = "*";
    public string Target { get; set; } = "*";
    public string Reason { get; set; } = "";
}

/// <summary>Serializable Majoris visual policy. Legacy workspace settings remain compatible.</summary>
public sealed class DesignRules
{
    [Category("Tokens")] public int[] Spacing { get; set; } = [0, 2, 4, 8, 16, 32, 64, 128];
    [Category("Tokens")] public int Radius { get; set; } = 8;
    [Category("Tokens")] public string Primary { get; set; } = "#6366F1";
    [Category("Tokens")] public string Font { get; set; } = "Plus Jakarta Sans";
    [Category("Tokens")] public bool EnforcePrimaryTokens { get; set; } = true;
    [Category("Tokens")] public bool EnforceFont { get; set; } = true;
    [Category("Tokens")] public int[] Durations { get; set; } = [0, 128, 256];
    [Category("Tokens")] public string[] PrimaryTokenNames { get; set; } = ["primary", "primary-color", "accent_color", "accent-color", "majoris_primary", "majoris-primary"];
    [Category("Window chrome")] public int TitlebarHeight { get; set; } = 30;
    [Category("Window chrome")] public int HeaderbarMaximum { get; set; } = 47;
    [Category("Window chrome")] public bool RightAlignedControls { get; set; } = true;
    [Category("Desktop and menus"), Description("0 checks uniformity without enforcing a particular logical size.")] public int DockIconSize { get; set; }
    [Category("Desktop and menus")] public bool UniformDockIcons { get; set; } = true;
    [Category("Desktop and menus")] public bool ContextMenuNoIcons { get; set; } = true;
    [Category("Desktop and menus"), Description("Optional literal CSS padding for context menu items, e.g. 4px 8px. Empty checks consistency only.")] public string MenuItemPadding { get; set; } = "";
    [Category("Window chrome"), Description("Logical-pixel tolerance for native allocation checks.")] public int GeometryTolerance { get; set; } = 1;
    [Browsable(false)] public Dictionary<string, DesignSeverity> Severities { get; set; } = new();
    [Browsable(false)] public List<DesignException> Exceptions { get; set; } = [];

    public DesignSeverity Severity(string rule) => Severities.GetValueOrDefault(rule, DesignSeverity.Warning);
    public DesignRules Copy() => JsonSerializer.Deserialize<DesignRules>(JsonSerializer.Serialize(this))!;

    /// <summary>Reject invalid policy settings before replacing the active policy.</summary>
    public void Validate()
    {
        if (Spacing == null || Spacing.Length == 0 || Spacing.Any(v => v < 0) || Durations == null || Durations.Length == 0 || Durations.Any(v => v < 0) || Radius < 0 || TitlebarHeight <= 0 || HeaderbarMaximum <= 0 || GeometryTolerance < 0 || DockIconSize < 0)
            throw new FormatException("Design dimensions and scales must be nonnegative, and the scales and window heights must be nonempty/positive.");
        if (string.IsNullOrWhiteSpace(Font) || Primary == null || !System.Text.RegularExpressions.Regex.IsMatch(Primary, "^#[0-9a-fA-F]{6}$") || PrimaryTokenNames == null || PrimaryTokenNames.Any(string.IsNullOrWhiteSpace))
            throw new FormatException("Provide a font, six-digit primary color, and valid primary token names.");
        if (MenuItemPadding == null || (MenuItemPadding.Length > 0 && !DesignAudit.IsLiteralEdges(MenuItemPadding))) throw new FormatException("Menu padding must be a literal one-to-four-value pixel shorthand or empty.");
        if (Severities == null || Severities.Any(p => !DesignAudit.RuleNames.ContainsKey(p.Key) || !Enum.IsDefined(p.Value))) throw new FormatException("Unknown design rule or severity.");
        if (Exceptions == null || Exceptions.Any(e => e == null || !DesignAudit.RuleNames.ContainsKey(e.Rule) || string.IsNullOrWhiteSpace(e.Path) || string.IsNullOrWhiteSpace(e.Target) || string.IsNullOrWhiteSpace(e.Reason)))
            throw new FormatException("Every exception must name a valid rule, path pattern, target pattern and reason.");
    }

    public IEnumerable<string> Check(SourceDocument source) => DesignAudit.Scan(source, this).Where(f => !f.Suppressed).Select(f => $"[{f.Severity}] {f.Target}: {f.Message}");

    /// <summary>Applies only explicit safe literal fixes, preserving source surrounding each value.</summary>
    public void Correct(SourceDocument source)
    {
        var before = source.Text;
        var after = DesignAudit.CorrectText(before, DesignAudit.Scan(source, this));
        source.EnsureUnchangedOnDisk();
        source.Change(after);
    }
}
