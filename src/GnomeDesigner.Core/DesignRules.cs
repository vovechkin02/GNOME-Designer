using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Checks configurable visual design standards without changing source.</summary>
public sealed class DesignRules
{
    public int[] Spacing { get; set; } = [0, 2, 4, 8, 16, 32, 64, 128];
    public int Radius { get; set; } = 8;
    public string Primary { get; set; } = "#6366F1";
    public string Font { get; set; } = "Plus Jakarta Sans";
    public bool EnforcePrimaryTokens { get; set; } = true;
    public bool EnforceFont { get; set; } = true;
    public int[] Durations { get; set; } = [0, 128, 256];

    public IEnumerable<string> Check(SourceDocument source)
    {
        var extension = Path.GetExtension(source.Path).ToLowerInvariant();
        if (extension is ".ui" or ".glade")
        {
            var doc = new UiDocument(source);
            foreach (var node in doc.Objects)
                foreach (var property in node.Elements("property"))
                {
                    var name = (string?)property.Attribute("name") ?? "";
                    if ((name.StartsWith("margin") || name.EndsWith("spacing")) && int.TryParse(property.Value, out var spacing) && !Spacing.Contains(spacing))
                        yield return $"{UiDocument.IdOf(node)}: {name}={spacing} is outside the spacing scale.";
                }
        }
        if (extension is ".css" or ".scss")
        {
            var css = new Stylesheet(source);
            if (EnforcePrimaryTokens)
                foreach (var token in css.Tokens.Where(t => t.Name.TrimStart('-') is "primary" or "primary-color" or "accent_color" or "accent-color"))
                    if (Regex.IsMatch(token.Value, "^#[0-9a-fA-F]{6}$") && !token.Value.Equals(Primary, StringComparison.OrdinalIgnoreCase)) yield return $"{token.Name}: expected primary color {Primary}.";
            foreach (var rule in css.Rules)
                foreach (var property in rule.Declarations)
                {
                    if (EnforceFont && property.Name == "font-family" && !property.Value.Contains(Font, StringComparison.OrdinalIgnoreCase) && !property.Value.Contains("var(") && !property.Value.Contains('@')) yield return $"{rule.Selector}: review font-family {property.Value}; expected {Font}.";
                    var values = Regex.Matches(property.Value, @"(?<![\w.\-])\d+(?=px\b)").Select(m => int.Parse(m.Value));
                    if ((property.Name.StartsWith("margin") || property.Name.StartsWith("padding") || property.Name.EndsWith("spacing")) && values.Any(v => !Spacing.Contains(v)))
                        yield return $"{rule.Selector}: {property.Name}={property.Value} is outside the spacing scale.";
                    if (property.Name == "border-radius" && values.Any(v => v != 0 && v != Radius))
                        yield return $"{rule.Selector}: review border-radius {property.Value}.";
                    if (property.Name is "transition-duration" or "animation-duration" && Regex.Matches(property.Value, @"\d+(?=ms\b)").Any(m => !Durations.Contains(int.Parse(m.Value))))
                        yield return $"{rule.Selector}: review duration {property.Value}.";
                }
        }
    }

    /// <summary>Corrects only standalone numeric values, never expressions or bindings.</summary>
    public void Correct(SourceDocument source)
    {
        var staging = new SourceDocument(source.Path, source.Text);
        var extension = Path.GetExtension(source.Path).ToLowerInvariant();
        if (extension is ".ui" or ".glade")
        {
            var doc = new UiDocument(staging);
            foreach (var node in doc.Objects)
                foreach (var property in node.Elements("property").ToArray())
                {
                    var name = (string?)property.Attribute("name") ?? "";
                    if ((name.StartsWith("margin") || name.EndsWith("spacing")) && !property.HasElements && !property.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")) && int.TryParse(property.Value, out var value) && value >= 0 && Spacing.Length > 0)
                        doc.Set(node, name, Nearest(Spacing, value).ToString());
                }
        }
        else if (extension == ".css")
        {
            var edits = new List<(Declaration Declaration, string Value)>();
            var css = new Stylesheet(staging);
            foreach (var rule in css.Rules)
                foreach (var d in rule.Declarations)
                {
                    var value = d.Value;
                    if ((d.Name.StartsWith("margin") || d.Name.StartsWith("padding") || d.Name.EndsWith("spacing")) && Spacing.Length > 0 && Regex.IsMatch(value, @"^\s*(?:\d+px|0)(?:\s+(?:\d+px|0)){0,3}\s*$")) value = Regex.Replace(value, @"\d+(?=px)", m => Nearest(Spacing, int.Parse(m.Value)).ToString());
                    if (d.Name == "border-radius" && Regex.IsMatch(value, @"^\d+px$") && value != "0px") value = $"{Radius}px";
                    if (d.Name is "transition-duration" or "animation-duration" && Durations.Length > 0 && Regex.IsMatch(value, @"^\d+ms$")) value = Nearest(Durations, int.Parse(value[..^2])) + "ms";
                    if (value != d.Value) edits.Add((d, value));
                }
            foreach (var edit in edits.OrderByDescending(e => e.Declaration.ValueStart)) css.Set(edit.Declaration, edit.Value);
        }
        source.Change(staging.Text);
    }

    private static int Nearest(int[] values, int target) => values.OrderBy(v => Math.Abs((long)v - target)).ThenBy(v => v).First();
}
