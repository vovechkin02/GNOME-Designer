using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>A reviewed, XML-local identity change. Application code is never rewritten.</summary>
public sealed record WidgetRenamePlan(string Before, string After, string OldId, string NewId, string[] References, string[] Review);

public sealed partial class UiDocument
{
    private static readonly HashSet<string> ReferenceProperties = new(StringComparer.Ordinal) { "adjustment", "hadjustment", "vadjustment", "buffer", "model", "factory", "selection-model", "filter", "sorter", "child", "popover", "menu-model", "transient-for", "relative-to", "mnemonic-widget", "default-widget", "focus-widget", "group", "completion", "tag-table", "label-widget", "paintable" };

    /// <summary>Prepare an atomic rename, reporting ambiguous text rather than silently replacing it.</summary>
    public WidgetRenamePlan PlanRename(string key, string replacement, Func<XElement, string, bool?>? isObjectProperty = null)
    {
        EnsureResponsiveRevision();
        var node = FindKey(key) ?? throw new InvalidOperationException("Select a source object.");
        var old = (string?)node.Attribute("id");
        if (node.Name != "object" || string.IsNullOrEmpty(old)) throw new InvalidOperationException("Only explicit object IDs may be renamed; template class names are not IDs.");
        if (!Regex.IsMatch(replacement, @"\A[A-Za-z_][A-Za-z0-9_-]{0,127}\z") || replacement == "super" || old == replacement) throw new FormatException("Choose a different valid Builder identifier.");
        if (Objects.Count(o => (string?)o.Attribute("id") == old) != 1 || Objects.Any(o => IdOf(o) == replacement) || xml.Descendants("guide").Any(g => (string?)g.Attribute("name") == replacement)) throw new InvalidOperationException("Duplicate or conflicting identifier.");
        var copy = Parse(snapshot);
        var selected = copy.Descendants().Where(IsObject).ElementAt(Objects.ToList().IndexOf(node));
        var references = new List<string>(); var review = new List<string>();
        selected.SetAttributeValue("id", replacement);
        foreach (var element in copy.Descendants())
        {
            foreach (var attribute in element.Attributes().ToArray())
            {
                if (attribute.Value != old || attribute.Name == "id") continue;
                var name = attribute.Name.LocalName;
                var known = name == "bind-source" && element.Name == "property" || name == "object" && (element.Name.LocalName is "signal" or "setter" or "lookup") || (name is "source" or "target") && element.Name == "constraint" || (name is "object" or "target") && element.Name == "relation" || name == "name" && (element.Name.LocalName is "widget" or "group") && (element.Parent?.Name.LocalName is "widgets" or "accel-groups" or "focus-chain");
                if (known) { attribute.Value = replacement; references.Add($"{element.Name}/@{name}"); }
                else review.Add($"{element.Name}/@{name} matches the old ID (unchanged)");
            }
            if (element.HasElements || element.Value.Trim() != old) continue;
            if (element.Nodes().Any(n => n is not XText) || element.Attribute("translatable")?.Value is "yes" or "true")
            {
                review.Add($"{element.Name} contains mixed or translatable content (unchanged)");
                continue;
            }
            var property = (string?)element.Attribute("name") ?? "";
            var owner = element.Parent;
            var typed = owner == null ? null : isObjectProperty?.Invoke(owner, property);
            var reference = element.Name == "property" && !element.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-")) && (typed ?? (owner != null && (EffectiveType(owner).StartsWith("Gtk", StringComparison.Ordinal) || EffectiveType(owner).StartsWith("Adw", StringComparison.Ordinal)) && ReferenceProperties.Contains(property))) || (element.Name.LocalName is "action-widget" or "lookup") || element.Name == "relation";
            if (reference) { var value = element.Value; var start = value.IndexOf(old, StringComparison.Ordinal); element.Value = value[..start] + replacement + value[(start + old.Length)..]; references.Add($"{element.Name} {property}"); }
            else review.Add($"{element.Name} {property} matches the old ID (unchanged)");
        }
        var after = XmlSourcePreservation.TryPatch(snapshot, copy, crlf) ?? throw new InvalidOperationException("Cannot preserve the XML source safely for this rename.");
        return new(snapshot, after, old, replacement, references.ToArray(), review.Distinct().ToArray());
    }

    /// <summary>Apply a reviewed plan only to its original source snapshot.</summary>
    public void ApplyRename(WidgetRenamePlan plan)
    {
        EnsureResponsiveRevision();
        if (plan.Before != snapshot) throw new InvalidOperationException("The rename plan is stale.");
        source.EnsureUnchangedOnDisk();
        _ = Parse(plan.After);
        source.Change(plan.After);
    }
}
