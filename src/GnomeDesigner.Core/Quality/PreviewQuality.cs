using System.Globalization;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record PreviewQuality(int Scale, int PixelWidth, int PixelHeight, int TextScale, bool HighContrast,
    int RequestedWidth, int RequestedHeight, string? FocusKey, int GtkVersion, double Dpi, double BaseDpi = 0);

public sealed record WidgetAccessibility(string Role = "", string Name = "", string Description = "", string NameOrigin = "unknown",
    string[]? Relations = null, bool Focusable = false, bool Focused = false, bool Enabled = false, string Text = "",
    bool Ellipsized = false, bool Clipped = false, string TextForeground = "", double FontPixels = 0, int FontWeight = 0);

public sealed record QualityFinding(string Key, string Level, string Check, string Detail);

/// <summary>Provides conservative, evidence-labeled design checks; not an assistive technology certification.</summary>
public static class PreviewQualityAudit
{
    private static readonly HashSet<string> NamedControls = new(StringComparer.Ordinal) { "GtkButton", "GtkToggleButton", "GtkMenuButton", "GtkEntry", "GtkSearchEntry", "GtkPasswordEntry", "GtkSpinButton", "GtkSwitch", "GtkCheckButton", "GtkScale", "GtkDropDown", "GtkComboBox", "GtkComboBoxText", "GtkTextView", "AdwEntryRow", "AdwPasswordEntryRow", "AdwSwitchRow", "AdwActionRow" };
    private static readonly HashSet<string> NamedRoles = new(StringComparer.Ordinal) { "button", "push-button", "toggle-button", "switch", "check-box", "checkbox", "radio-button", "textbox", "text-box", "entry", "slider", "spin-button", "spinbutton", "combo-box", "combobox", "menu-button", "search-box", "searchbox" };

    /// <summary>Parses literal sRGB or GDK's integer rgb()/rgba() strings without guessing token values.</summary>
    public static bool TryColor(string? value, out ThemeColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (ThemeColor.TryParse(value, out color)) return true;
        var match = Regex.Match(value.Trim(), @"\A(rgb|rgba)\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})(?:\s*,\s*(\d+(?:\.\d+)?|\.\d+))?\s*\)\z", RegexOptions.CultureInvariant);
        if (!match.Success || (match.Groups[1].Value == "rgba") != match.Groups[5].Success) return false;
        if (!byte.TryParse(match.Groups[2].Value, out var r) || !byte.TryParse(match.Groups[3].Value, out var g) || !byte.TryParse(match.Groups[4].Value, out var b)) return false;
        var alpha = 1d;
        if (match.Groups[5].Success && (!double.TryParse(match.Groups[5].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out alpha) || alpha is < 0 or > 1)) return false;
        // Never round a translucent value up to fully opaque for a contrast claim.
        color = new(r, g, b, alpha == 1 ? (byte)255 : (byte)Math.Min(254, Math.Round(alpha * 255)));
        return true;
    }

    public static double MinimumTextContrast(double fontPixels, int weight, bool aaa = false)
    {
        var large = fontPixels >= 24 || (fontPixels >= 56d / 3 && weight >= 700);
        return aaa ? large ? 4.5 : 7 : large ? 3 : 4.5;
    }

    /// <summary>Retains source-only name review for unrendered widgets and documents.</summary>
    public static IEnumerable<QualityFinding> InspectSource(UiDocument doc, IEnumerable<string> mappedKeys)
    {
        var mapped = mappedKeys.ToHashSet(StringComparer.Ordinal);
        foreach (var node in doc.Objects.Where(n => NamedControls.Contains(UiDocument.EffectiveType(n))))
        {
            var key = doc.KeyOf(node);
            if (mapped.Contains(key)) continue;
            if (!string.IsNullOrWhiteSpace(doc.GetAccessibleText(node, "label")) || !string.IsNullOrWhiteSpace(doc.GetLabelRelation(node)) ||
                !string.IsNullOrWhiteSpace(UiDocument.Get(node, "label")) || !string.IsNullOrWhiteSpace(UiDocument.Get(node, "tooltip-text")) ||
                node.Descendants("object").Any(n => UiDocument.EffectiveType(n) == "GtkLabel" && !string.IsNullOrWhiteSpace(UiDocument.Get(n, "label"))) ||
                doc.Objects.Any(n => UiDocument.IdOf(node).Length > 0 && UiDocument.Get(n, "mnemonic-widget") == UiDocument.IdOf(node))) continue;
            yield return new(key, "Review", "Source accessible name", $"{UiDocument.IdOf(node)} ({UiDocument.TypeOf(node)}): no explicit name or common label hint; native state not inspected.");
        }
    }

    public static IReadOnlyList<QualityFinding> Inspect(RenderFrame frame, CssSourceIndex? sources = null)
    {
        var findings = new List<QualityFinding>();
        var quality = frame.Quality;
        if (quality == null) findings.Add(new("", "Review", "Capture", "Preview has no native quality metadata."));
        else
        {
            if (quality.PixelWidth != frame.Width * quality.Scale || quality.PixelHeight != frame.Height * quality.Scale)
                findings.Add(new("", "Warning", "Display scale", "Physical capture dimensions differ from logical dimensions × native scale."));
            if (quality.BaseDpi > 0 && Math.Abs(quality.Dpi - quality.BaseDpi * quality.TextScale / 100) > 1)
                findings.Add(new("", "Review", "Text DPI", "Native GTK DPI differs from the requested scale."));
            if (frame.Width > quality.RequestedWidth || frame.Height > quality.RequestedHeight)
                findings.Add(new("", "Review", "Viewport", $"Native minimum size expanded the requested {quality.RequestedWidth} × {quality.RequestedHeight} viewport to {frame.Width} × {frame.Height}."));
        }
        foreach (var warning in frame.Warnings) findings.Add(new("", "Review", "Renderer", warning));
        foreach (var widget in frame.Widgets)
        {
            var a = widget.Accessibility;
            if (a == null || a.NameOrigin.StartsWith("unavailable", StringComparison.Ordinal))
            {
                findings.Add(new(widget.Key, "Review", "Metadata", a?.NameOrigin ?? "No accessibility metadata."));
                continue;
            }
            if ((NamedControls.Contains(widget.Type) || NamedRoles.Contains(a.Role)) && string.IsNullOrWhiteSpace(a.Name) && !(a.Relations ?? []).Any(r => r.Contains("label", StringComparison.OrdinalIgnoreCase) || r == "mnemonic-widget"))
                findings.Add(new(widget.Key, "Review", "Accessible name", $"{widget.Type}: no { (a.NameOrigin == "native ATK" ? "native ATK name" : "name hint") } or labeling relation found."));
            if (a.Enabled && (NamedControls.Contains(widget.Type) || NamedRoles.Contains(a.Role)) && !a.Focusable && quality?.FocusKey != widget.Key)
                findings.Add(new(widget.Key, "Review", "Keyboard focus", "Widget is not directly focusable; a composite or delegated focus target may be valid."));
            if (a.Ellipsized || a.Clipped)
                findings.Add(new(widget.Key, "Review", "Text fit", a.Ellipsized ? "Pango reports ellipsized text; confirm essential content remains available." : "Text layout exceeds the label allocation."));
            if (widget.X < -1 || widget.Y < -1 || widget.X + widget.Width > frame.Width + 1 || widget.Y + widget.Height > frame.Height + 1)
                findings.Add(new(widget.Key, "Review", "Viewport bounds", "Widget extends beyond the capture; scrolling or intentional overflow may explain this."));
            if (!a.Enabled || string.IsNullOrWhiteSpace(a.Text)) continue;
            var background = widget.ComputedStyle?.GetValueOrDefault("background-color");
            var evidence = "GTK3 direct background color";
            // GTK4 has no public background-color getter; only use an unambiguous
            // literal direct candidate and label it as modeled, not native.
            if ((!TryColor(background, out var bg) || bg.Alpha != 255) && sources != null && widget.Ancestry is { Length: > 0 })
            {
                var modeled = CssCascade.Resolve(sources, widget.Ancestry, quality?.GtkVersion ?? 4);
                var row = modeled.Rows.FirstOrDefault(r => r.Status == CascadeStatus.Leading && r.Candidate.Property == "background-color" && r.Candidate.Depth == 0);
                if (row != null && !modeled.Rows.Any(r => r.Status == CascadeStatus.Uncertain && r.Candidate.Property == "background-color" && r.Candidate.Depth == 0))
                {
                    background = row.Candidate.Value;
                    evidence = $"modeled {row.Candidate.Location.Path}:{row.Candidate.Location.Line}";
                }
            }
            if (TryColor(a.TextForeground, out var fg) && TryColor(background, out bg) && fg.ContrastWith(bg) is { } ratio)
            {
                // Use a conservative normal-text threshold when layout size is unknown.
                var limit = MinimumTextContrast(a.FontPixels, a.FontWeight);
                findings.Add(new(widget.Key, ratio < limit ? "Review" : "Estimate", "Text contrast", $"{ratio:F2}:1 vs AA {limit:0.##}:1 ({fg.Hex} on {bg.Hex}; {evidence}). Flat-color estimate only; gradients, opacity, overlays and actual pixels require review."));
            }
            else findings.Add(new(widget.Key, "Unknown", "Text contrast", "No opaque foreground/background pair available; use the manual contrast calculator on representative colors."));
        }
        return findings;
    }
}
