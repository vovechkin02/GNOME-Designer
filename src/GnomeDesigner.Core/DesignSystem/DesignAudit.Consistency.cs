using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public static partial class DesignAudit
{
    private sealed record ComponentValue(string Path, string Target, string Group, string Value, int Offset, string SourceValue, ThemeVariant Variant, string Rule);

    /// <summary>Compare explicit component declarations within the same configured appearance variant.
    /// This is a source consistency check, not a prediction of the cascade.</summary>
    public static IReadOnlyList<DesignFinding> Compare(IEnumerable<SourceDocument> sources, DesignRules policy, string? root,
        IReadOnlyDictionary<string, ThemeVariant>? variants = null)
    {
        policy.Validate();
        var values = new List<ComponentValue>();
        foreach (var source in sources)
        {
            if (!Path.GetExtension(source.Path).Equals(".css", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var variant = variants?.GetValueOrDefault(source.Path) ?? ThemeVariant.Shared;
                foreach (var rule in new Stylesheet(source).Rules)
                {
                    var selector = Regex.Replace(rule.Selector.Trim(), @"\s+", " ");
                    // Do not compare interaction states, grouped selectors or conditional rules.
                    if (rule.Context?.Length > 0 || selector.Contains(':') || selector.Contains(',') || selector.Contains('[')) continue;
                    foreach (var declaration in rule.Declarations)
                    {
                        var name = declaration.Name;
                        var value = declaration.Value;
                        var group = "";
                        var ruleId = "consistency";
                        if (IsMenuItem(selector) && (name is "padding" or "margin") && IsLiteralEdges(value))
                        {
                            group = "context menu / " + name;
                            value = NormalizeEdges(value);
                        }
                        else if (policy.UniformDockIcons && IsDockIcon(selector) && (name is "icon-size" or "-gtk-icon-size" or "width" or "height") && Pixel(value, out var iconSize))
                        {
                            group = "dock icon / dimensions";
                            ruleId = "dock-size";
                            value = Number(iconSize) + "px";
                        }
                        else if ((TerminalRole(selector, IsHeader) || TerminalRole(selector, IsTitle)) && (name is "height" or "min-height" or "padding") && (Pixel(value, out _) || name == "padding" && IsLiteralEdges(value)))
                        {
                            group = (TerminalRole(selector, IsHeader) ? "headerbar" : "titlebar") + " / " + name;
                            if (name == "padding") value = NormalizeEdges(value);
                        }
                        else if ((selector is "button" or "entry" or "switch" or "checkbutton" or "dropdown" or "popover") && (name is "border-radius" or "padding" or "min-height") && IsLiteralEdges(value))
                        {
                            group = selector + " / " + name;
                            if (name == "padding" || name == "border-radius") value = NormalizeEdges(value);
                        }
                        if (group.Length > 0) values.Add(new(source.Path, selector + "/" + name, group, value, declaration.ValueStart, declaration.Value, variant, ruleId));
                    }
                }
            }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException) { /* Individual scan reports parse errors. */ }
        }
        var result = new List<DesignFinding>();
        foreach (var group in values.GroupBy(v => (v.Variant, v.Group, v.Rule)))
        {
            var distinct = group.Select(v => v.Value).Distinct(StringComparer.Ordinal).OrderBy(v => v).ToArray();
            if (distinct.Length < 2 || (group.Key.Rule == "consistency" && group.Select(v => v.Path).Distinct(SourcePaths.Comparer).Count() < 2)) continue;
            // No majority assumption: state all alternatives and allow a human to choose the authoritative source.
            foreach (var member in group)
                result.Add(Finding(policy, root, member.Rule, member.Path, member.Target,
                    $"{group.Key.Group} differs across {group.Key.Variant} source declarations: {string.Join(", ", distinct)}. Review provider and toolkit context.", member.Offset, member.SourceValue, evidence: "Source comparison"));
        }
        return result;
    }

    /// <summary>Check logical native allocations in a current, standard-text-scale GTK frame.</summary>
    public static IReadOnlyList<DesignFinding> Native(SourceDocument source, RenderFrame frame, DesignRules policy, string? root = null, bool standardTextScale = true)
    {
        policy.Validate();
        var findings = new List<DesignFinding>();
        var ui = new UiDocument(source);
        var widgets = frame.Widgets.GroupBy(w => w.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var widget in frame.Widgets)
        {
            if (!double.IsFinite(widget.Width) || !double.IsFinite(widget.Height) || widget.Width <= 0 || widget.Height <= 0 || ui.FindKey(widget.Key) is not { } node) continue;
            var target = (UiDocument.IdOf(node) + " " + widget.Type + " " + widget.CssName + " " + string.Join(" ", widget.Classes)).Trim();
            void Report(string rule, string message) => findings.Add(Finding(policy, root, rule, source.Path, target, message, XmlOffset(source.Text, node), evidence: "Native GTK allocation"));
            if (standardTextScale && IsTitle(target) && Math.Abs(widget.Height - policy.TitlebarHeight) > policy.GeometryTolerance)
                Report("titlebar", $"Measured {widget.Height:0.##} logical px; target {policy.TitlebarHeight}px.");
            if (standardTextScale && (widget.Type is "GtkHeaderBar" or "AdwHeaderBar" || IsHeader(target)) && widget.Height > (double)policy.HeaderbarMaximum + policy.GeometryTolerance)
                Report("headerbar", $"Measured {widget.Height:0.##} logical px; maximum {policy.HeaderbarMaximum}px.");
            if (policy.RightAlignedControls && widget.Type == "GtkWindowControls" && widget.ParentKey != null && widgets.TryGetValue(widget.ParentKey, out var parent) && parent.Width > widget.Width * 2 && widget.X + widget.Width / 2 < parent.X + parent.Width / 2 - policy.GeometryTolerance)
                Report("controls", "WindowControls allocation is left of its parent center; review physical right alignment.");
            if (policy.EnforceFont && !string.IsNullOrWhiteSpace(widget.Font) && !widget.Font.Contains(policy.Font, StringComparison.OrdinalIgnoreCase))
                Report("font", $"Native font description {widget.Font} does not name {policy.Font}; review intentional exceptions.");
        }
        return findings;
    }

    /// <summary>Inspect only explicitly named dock icon actors; a wrapper allocation is not an icon texture size.</summary>
    public static IReadOnlyList<DesignFinding> NativeShell(string path, ShellFrame frame, DesignRules policy, string? root = null)
    {
        policy.Validate();
        if (!policy.UniformDockIcons) return [];
        var actors = frame.Root.Traverse().Where(a => a.Visible && a.Mapped && a.Opacity > 0 && a.Width > 0 && a.Height > 0 && double.IsFinite(a.Width) && double.IsFinite(a.Height) && IsDockIcon(a.Name + " " + a.Classes)).ToArray();
        var findings = new List<DesignFinding>();
        foreach (var actor in actors)
        {
            var inconsistent = actors.Any(other => Math.Abs(actor.Width - other.Width) > policy.GeometryTolerance || Math.Abs(actor.Height - other.Height) > policy.GeometryTolerance);
            var notSquare = Math.Abs(actor.Width - actor.Height) > policy.GeometryTolerance;
            var wrongSize = policy.DockIconSize > 0 && (Math.Abs(actor.Width - policy.DockIconSize) > policy.GeometryTolerance || Math.Abs(actor.Height - policy.DockIconSize) > policy.GeometryTolerance);
            if (inconsistent || notSquare || wrongSize) findings.Add(Finding(policy, root, "dock-size", path, actor.Identity,
                $"Dock actor allocation {actor.Width:0.##} × {actor.Height:0.##} logical px differs from the uniform square allocation policy. Actor allocation may include padding.", evidence: "Native Shell allocation"));
        }
        return findings;
    }
}
