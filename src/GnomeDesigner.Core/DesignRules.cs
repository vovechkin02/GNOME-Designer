using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Checks configurable visual design standards without changing source.</summary>
public sealed class DesignRules
{
    public int[] Spacing { get; set; } = [0, 2, 4, 8, 16, 32, 64, 128];
    public int Radius { get; set; } = 8;
    public string Primary { get; set; } = "#6366F1";
    public string Font { get; set; } = "Plus Jakarta Sans";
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
            foreach (var rule in new Stylesheet(source).Rules)
                foreach (var property in rule.Declarations)
                {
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
}
