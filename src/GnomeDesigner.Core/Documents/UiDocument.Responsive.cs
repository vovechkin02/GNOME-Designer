using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

public sealed record BreakpointSetter(string Object, string Property, string Value);
public sealed record ConstraintRule(string Target, string TargetAttribute, string Relation, string Source, string SourceAttribute, string Multiplier, string Constant, string Strength);

/// <summary>Source-backed editing of explicit libadwaita breakpoints and GTK4 constraints.</summary>
public sealed partial class UiDocument
{
    public static readonly string[] ConstraintAttributes = ["left", "right", "top", "bottom", "start", "end", "width", "height", "center-x", "center-y", "baseline"];
    private static readonly string[] BreakpointHosts = ["AdwWindow", "AdwApplicationWindow", "AdwBreakpointBin", "AdwDialog", "AdwPreferencesDialog"];
    public static readonly string[] BreakpointProperties = DesignPreview.VisualProperties.Concat(["collapsed", "show-sidebar", "show-content", "reveal", "mode", "layout-name", "sidebar-width-fraction", "min-sidebar-width", "max-sidebar-width", "ellipsize"]).Distinct().ToArray();

    public XElement? BreakpointHost(XElement selected) => selected.AncestorsAndSelf().FirstOrDefault(node => IsObject(node) && BreakpointHosts.Contains(EffectiveType(node)));
    public XElement? ConstraintManager(XElement selected) => selected.AncestorsAndSelf().Where(IsObject).Select(node => EffectiveType(node) == "GtkConstraintLayout" ? node : node.Elements("property").FirstOrDefault(p => (string?)p.Attribute("name") == "layout-manager")?.Elements("object").FirstOrDefault(o => EffectiveType(o) == "GtkConstraintLayout")).FirstOrDefault(node => node != null);
    public XElement[] Breakpoints(XElement host) => host.Elements("child").SelectMany(c => c.Elements("object")).Where(o => EffectiveType(o) == "AdwBreakpoint").ToArray();
    public XElement[] Constraints(XElement manager) => manager.Element("constraints")?.Elements("constraint").ToArray() ?? [];
    public string[] BreakpointTargets(XElement host) => host.DescendantsAndSelf().Where(IsObject).Select(o => (string?)o.Attribute("id") ?? "").Where(id => id.Length > 0).Distinct().ToArray();
    public string[] ConstraintTargets(XElement manager)
    {
        var host = ParentOf(manager) ?? throw new InvalidOperationException("The manager must belong to a widget.");
        return new[] { "super" }.Concat(host.Elements("child").SelectMany(c => c.Elements("object")).Select(o => (string?)o.Attribute("id") ?? "")).Concat(manager.Element("constraints")?.Elements("guide").Select(g => (string?)g.Attribute("name") ?? "") ?? []).Where(id => id.Length > 0).Distinct().ToArray();
    }

    public void SetBreakpoint(XElement host, XElement? existing, string condition, IReadOnlyList<BreakpointSetter> setters)
    {
        EnsureResponsiveRevision();
        if (IsGtk3 || host.Document != xml || !BreakpointHosts.Contains(EffectiveType(host)) || existing != null && !Breakpoints(host).Contains(existing))
            throw new InvalidOperationException("Select a supported GTK4 breakpoint host.");
        // Preserve unsupported native expressions in place, but do not author new complex conditions.
        if (existing?.Element("condition") is { HasElements: true }) throw new InvalidOperationException("Edit this complex condition in XML.");
        var previousCondition = existing?.Element("condition")?.Value;
        if (condition != previousCondition && !Regex.IsMatch(condition, @"^(min|max)-(width|height):\s*[1-9][0-9]{0,4}(px|sp|pt)$", RegexOptions.CultureInvariant))
            throw new FormatException("Use a simple min/max width or height condition, e.g. max-width: 500sp. Edit complex expressions in XML.");
        if (string.IsNullOrWhiteSpace(condition)) throw new FormatException("A breakpoint condition is required.");
        var targets = BreakpointTargets(host);
        var seen = new HashSet<(string, string)>();
        foreach (var setter in setters)
            if (!targets.Contains(setter.Object) || !BreakpointProperties.Contains(setter.Property) || setter.Value.Length > 4096 || !seen.Add((setter.Object, setter.Property)))
                throw new FormatException("Use a unique in-scope target ID and a supported visual property for each setter.");
        if (existing != null && existing.Elements("setter").Any(s => s.HasElements || s.Attributes().Any(a => a.Name.LocalName is not ("object" or "property")) || !BreakpointProperties.Contains((string?)s.Attribute("property") ?? "")))
            throw new InvalidOperationException("This breakpoint has complex setters. Use XML to preserve them.");
        var breakpoint = existing ?? new XElement("object", new XAttribute("class", "AdwBreakpoint"));
        if (breakpoint.Element("condition") is { } element) element.Value = condition;
        else breakpoint.AddFirst(new XElement("condition", condition));
        breakpoint.Elements("setter").Remove();
        foreach (var setter in setters) breakpoint.Add(new XElement("setter", new XAttribute("object", setter.Object), new XAttribute("property", setter.Property), setter.Value));
        if (existing == null) host.Add(new XElement("child", breakpoint));
        Commit();
    }

    public void RemoveBreakpoint(XElement host, XElement existing)
    {
        EnsureResponsiveRevision();
        if (host.Document != xml || !Breakpoints(host).Contains(existing) || existing.Parent?.Elements().Count() != 1) throw new InvalidOperationException("Invalid breakpoint selection.");
        existing.Parent.Remove(); Commit();
    }

    public void SetConstraint(XElement manager, XElement? existing, ConstraintRule rule)
    {
        EnsureResponsiveRevision();
        if (IsGtk3 || manager.Document != xml || EffectiveType(manager) != "GtkConstraintLayout" || existing != null && !Constraints(manager).Contains(existing)) throw new InvalidOperationException("Select a GTK4 constraint layout.");
        var targets = ConstraintTargets(manager);
        if (!targets.Contains(rule.Target) || !ConstraintAttributes.Contains(rule.TargetAttribute) || rule.Relation is not ("eq" or "le" or "ge") || rule.Source.Length > 0 && (!targets.Contains(rule.Source) || !ConstraintAttributes.Contains(rule.SourceAttribute)) || rule.Strength is not ("required" or "strong" or "medium" or "weak"))
            throw new FormatException("Select valid constraint targets, attributes, relation and strength.");
        foreach (var value in new[] { rule.Constant, rule.Multiplier })
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || Math.Abs(number) > 1_000_000) throw new FormatException("Use finite numeric constants and multipliers in invariant format.");
        if (rule.Source.Length == 0 && rule.Multiplier != "1") throw new FormatException("A constant constraint has no source multiplier; use 1.");
        if (existing?.HasElements == true) throw new InvalidOperationException("Complex constraints must be edited in XML.");
        var constraint = existing ?? new XElement("constraint");
        constraint.SetAttributeValue("target", rule.Target); constraint.SetAttributeValue("target-attribute", rule.TargetAttribute);
        constraint.SetAttributeValue("relation", rule.Relation); constraint.SetAttributeValue("source", rule.Source.Length == 0 ? null : rule.Source);
        constraint.SetAttributeValue("source-attribute", rule.Source.Length == 0 ? null : rule.SourceAttribute);
        constraint.SetAttributeValue("multiplier", rule.Source.Length == 0 ? null : rule.Multiplier);
        constraint.SetAttributeValue("constant", rule.Constant); constraint.SetAttributeValue("strength", rule.Strength);
        if (existing == null)
        {
            if (manager.Element("constraints") == null) manager.Add(new XElement("constraints"));
            manager.Element("constraints")!.Add(constraint);
        }
        Commit();
    }

    private void EnsureResponsiveRevision()
    {
        if (!string.Equals(source.Text, snapshot, StringComparison.Ordinal))
            throw new InvalidOperationException("The source changed; reopen the responsive editor before applying changes.");
    }

    public void RemoveConstraint(XElement manager, XElement existing)
    {
        EnsureResponsiveRevision();
        if (manager.Document != xml || !Constraints(manager).Contains(existing)) throw new InvalidOperationException("Invalid constraint selection.");
        existing.Remove(); Commit();
    }
}
