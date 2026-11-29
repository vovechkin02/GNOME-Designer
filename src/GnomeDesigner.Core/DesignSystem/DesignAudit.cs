using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>A source-backed finding. Native measurements and review-only findings have no replacement.</summary>
public sealed record DesignFinding(string Rule, DesignSeverity Severity, string Path, string Target, string Message,
    int Offset = -1, int Length = 0, string? Original = null, string? Replacement = null, string? Exception = null, string Evidence = "Source")
{
    public bool Suppressed => Exception != null || Severity == DesignSeverity.Off;
    public bool CanFix => !Suppressed && Offset >= 0 && Original != null && Replacement != null && Original != Replacement;
}

/// <summary>Conservative source and native design checks; never treats CSS minimums as measured allocations.</summary>
public static partial class DesignAudit
{
    public static IReadOnlyDictionary<string, string> RuleNames { get; } = new Dictionary<string, string>
    {
        ["spacing"] = "Spacing scale", ["radius"] = "Border radius", ["duration"] = "Animation duration",
        ["primary"] = "Primary color token", ["font"] = "Default typography", ["titlebar"] = "Titlebar target",
        ["headerbar"] = "Headerbar maximum", ["controls"] = "Right-aligned window controls", ["dock-size"] = "Dock icon dimensions",
        ["menu-spacing"] = "Context menu item spacing", ["menu-icons"] = "Context menu icon restriction",
        ["consistency"] = "Cross-source component consistency", ["scan"] = "Source scan diagnostic"
    };
    private static readonly Regex LiteralEdges = new(@"^\s*(?:\d+px|0)(?:\s+(?:\d+px|0)){0,3}\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex Length = new(@"(?<![\w.\-])\d+(?=px\b)", RegexOptions.CultureInvariant);
    private static readonly Regex ContextMenu = new(@"(?:^|[^a-zA-Z0-9])(?:context[-_]?menu|context[-_]?popover)(?:$|[^a-zA-Z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex DockIcon = new(@"(?:^|[^\w-])(?:majoris[-_])?(?:dock|dash)[-_]icon(?:$|[^\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MenuItem = new(@"(?:^|[^\w-])(?:menuitem|menu-item|modelbutton|button|item)(?:$|[^\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static bool IsLiteralEdges(string value) => LiteralEdges.IsMatch(value);
    private static bool IsMenuItem(string target) => ContextMenu.IsMatch(target) && MenuItem.IsMatch(target);
    private static bool IsDockIcon(string target) => DockIcon.IsMatch(target) || Regex.IsMatch(target, @"(?:#dock|\.dock|#dash|\.dash)\s+[^,]*\.app-icon\b", RegexOptions.IgnoreCase);
    private static bool IsHeader(string target) => Regex.IsMatch(target, @"(?:^|[^\w-])(?:majoris[-_])?(?:headerbar|header[-_]bar)(?:$|[^\w-])", RegexOptions.IgnoreCase);
    private static bool IsTitle(string target) => Regex.IsMatch(target, @"(?:^|[^\w-])(?:majoris[-_])?(?:titlebar|title[-_]bar)(?:$|[^\w-])", RegexOptions.IgnoreCase);
    private static bool IsSpacing(string name) => name != "letter-spacing" && (name == "margin" || name.StartsWith("margin-", StringComparison.Ordinal) || name == "padding" || name.StartsWith("padding-", StringComparison.Ordinal) || name == "spacing" || name.EndsWith("-spacing", StringComparison.Ordinal));
    private static bool IsRadius(string name) => name == "border-radius" || (name.StartsWith("border-", StringComparison.Ordinal) && name.EndsWith("-radius", StringComparison.Ordinal));
    private static bool TryInt(string value, out int number) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    private static int Nearest(int[] scale, int value) => scale.OrderBy(v => Math.Abs((long)v - value)).ThenBy(v => v).First();
    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
    private static bool Match(string pattern, string value) => Regex.IsMatch(value.Replace('\\', '/'), "\\A" + Regex.Escape(pattern.Replace('\\', '/')).Replace(@"\*", ".*").Replace(@"\?", ".") + "\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static string Relative(string path, string? root) => root != null && Path.IsPathRooted(path) ? Path.GetRelativePath(root, path) : path;

    public static DesignFinding Finding(DesignRules policy, string? root, string rule, string path, string target, string message,
        int offset = -1, string? original = null, string? replacement = null, string evidence = "Source")
    {
        var exception = policy.Exceptions.FirstOrDefault(e => e.Rule == rule && Match(e.Path, Relative(path, root)) && Match(e.Target, target));
        return new(rule, policy.Severity(rule), path, target, message, offset, original?.Length ?? 0, original, replacement, exception?.Reason, evidence);
    }

    public static IReadOnlyList<DesignFinding> Scan(SourceDocument source, DesignRules policy, string? root = null)
    {
        policy.Validate();
        var result = new List<DesignFinding>();
        var extension = Path.GetExtension(source.Path).ToLowerInvariant();
        void Add(string rule, string target, string message, int offset = -1, string? original = null, string? replacement = null) =>
            result.Add(Finding(policy, root, rule, source.Path, target, message, offset, original, replacement));
        if (extension is ".ui" or ".glade")
        {
            var doc = new UiDocument(source);
            foreach (var node in doc.Objects)
            {
                var type = UiDocument.EffectiveType(node);
                var target = UiDocument.IdOf(node) + " " + type + " " + string.Join(" ", UiDocument.Classes(node));
                target = target.Trim();
                var inContext = node.AncestorsAndSelf().Where(UiDocument.IsObject).Any(n => ContextMenu.IsMatch(UiDocument.IdOf(n) + " " + string.Join(" ", UiDocument.Classes(n))));
                foreach (var p in node.Elements("property"))
                {
                    if (p.HasElements || p.Attributes().Any(a => a.Name.LocalName.StartsWith("bind-", StringComparison.Ordinal))) continue;
                    var name = ((string?)p.Attribute("name") ?? "").Replace('_', '-');
                    var value = p.Value.Trim();
                    var offset = XmlOffset(source.Text, p);
                    var literal = XmlLiteral(source.Text, p, value);
                    void Report(string rule, string message, string? fix = null) => Add(rule, target + "/" + name, message, literal >= 0 ? literal : offset, literal >= 0 ? value : null, literal >= 0 ? fix : null);
                    if (IsSpacing(name) && TryInt(value, out var n) && !policy.Spacing.Contains(n)) Report("spacing", $"{value} is outside the spacing scale.", Number(Nearest(policy.Spacing, n)));
                    if (name == "decoration-layout" && policy.RightAlignedControls && LeftControls(value)) Report("controls", "Decoration layout places window controls on the left.");
                    if (type == "GtkWindowControls" && name == "side" && policy.RightAlignedControls && value.Equals("start", StringComparison.OrdinalIgnoreCase)) Report("controls", "WindowControls uses the start side; review physical right alignment in LTR and RTL.");
                    if (name == "height-request" && TryInt(value, out var h))
                    {
                        if (IsTitle(target) && h != policy.TitlebarHeight) Report("titlebar", $"Height request {h}px differs from the {policy.TitlebarHeight}px target (not a measured height).");
                        if ((type is "GtkHeaderBar" or "AdwHeaderBar" || IsHeader(target)) && h > policy.HeaderbarMaximum) Report("headerbar", $"Height request {h}px exceeds {policy.HeaderbarMaximum}px.");
                    }
                    if (policy.UniformDockIcons && policy.DockIconSize > 0 && IsDockIcon(target) && (name is "pixel-size" or "width-request" or "height-request") && TryInt(value, out var size) && size != policy.DockIconSize) Report("dock-size", $"Requested {size}px differs from the {policy.DockIconSize}px icon target.");
                    if (policy.ContextMenuNoIcons && inContext && (name is "icon-name" or "icon" or "gicon") && value.Length > 0) Report("menu-icons", "Context menu contains an explicit icon property; review before removing it.");
                }
                if (policy.ContextMenuNoIcons && inContext && type == "GtkImage") Add("menu-icons", target, "Context menu contains an image widget; review whether it is an item icon.", XmlOffset(source.Text, node));
            }
            if (policy.ContextMenuNoIcons)
            {
                var xml = UiDocument.Parse(source.Text);
                foreach (var attribute in xml.Descendants("attribute").Where(a => (string?)a.Attribute("name") is "icon" or "verb-icon"))
                {
                    var menu = attribute.Ancestors("menu").FirstOrDefault(m => ContextMenu.IsMatch((string?)m.Attribute("id") ?? ""));
                    if (menu != null && attribute.Value.Trim().Length > 0) Add("menu-icons", (string?)menu.Attribute("id") ?? "context-menu", "GMenu context item declares an icon attribute.", XmlOffset(source.Text, attribute));
                }
            }
        }
        else if (extension is ".css" or ".scss")
        {
            var css = new Stylesheet(source);
            var scanner = new ThemeTokenScanner(new ThemeTokenFile(source.Path, source.Text));
            var canFix = extension == ".css" && !scanner.UnsafeRename;
            if (scanner.UnsafeRename) Add("scan", "Stylesheet", "Unsupported or malformed stylesheet syntax; literal corrections are disabled for this document.");
            if (policy.EnforcePrimaryTokens)
                foreach (var token in css.Tokens.Where(t => policy.PrimaryTokenNames.Contains(t.Name.TrimStart('-', '$', '@'), StringComparer.OrdinalIgnoreCase)))
                    if (Regex.IsMatch(token.Value, "^#[0-9a-fA-F]{6}$") && !token.Value.Equals(policy.Primary, StringComparison.OrdinalIgnoreCase))
                        Add("primary", token.Name, $"Expected primary color {policy.Primary}.", token.Start, token.Value, canFix ? policy.Primary : null);
            foreach (var rule in css.Rules)
            foreach (var d in rule.Declarations)
            {
                var name = d.Name; var value = d.Value; var target = rule.Selector + "/" + name;
                // The stylesheet scanner does not fully parse Sass or nested CSS. Do not rewrite those values.
                var editable = canFix && !HasNestedBlock(source.Text, rule) && !value.Contains('{') && !value.Contains('}') && !value.Contains("/*", StringComparison.Ordinal);
                void Report(string id, string message, string? fix = null) => Add(id, target, message, d.ValueStart, value, editable ? fix : null);
                var pixels = Length.Matches(value).Select(m => TryInt(m.Value, out var n) ? n : -1).Where(n => n >= 0).ToArray();
                if (policy.EnforceFont && name == "font-family" && !value.Contains("var(") && !value.Contains('@') && !value.Contains('$') && !FirstFont(value).Equals(policy.Font, StringComparison.OrdinalIgnoreCase)) Report("font", $"Expected primary font {policy.Font}; found {value}.");
                if (IsSpacing(name) && pixels.Any(n => !policy.Spacing.Contains(n))) Report("spacing", $"{value} is outside the spacing scale.", IsLiteralEdges(value) ? Length.Replace(value, m => TryInt(m.Value, out var n) ? Number(Nearest(policy.Spacing, n)) : m.Value) : null);
                if (IsRadius(name) && pixels.Any(n => n != 0 && n != policy.Radius)) Report("radius", $"Expected {policy.Radius}px or a square corner; found {value}.", Regex.IsMatch(value, @"^\d+px$") ? Number(policy.Radius) + "px" : null);
                if (name is "transition-duration" or "animation-duration")
                {
                    var parts = value.Split(',').Select(p => p.Trim()).ToArray();
                    var durations = parts.Select(Milliseconds).ToArray();
                    if (durations.Any(n => n.HasValue && !policy.Durations.Any(d => d == n.Value)))
                        Report("duration", $"{value} is outside the duration scale.", parts.Length == 1 && durations[0] is decimal ms ? Number(policy.Durations.OrderBy(v => Math.Abs(v - ms)).ThenBy(v => v).First()) + "ms" : null);
                }
                if ((name is "height" or "min-height" or "max-height") && Pixel(value, out var height))
                {
                    if (TerminalRole(rule.Selector, IsTitle) && (name == "height" && height != policy.TitlebarHeight || name == "min-height" && height > policy.TitlebarHeight || name == "max-height" && height < policy.TitlebarHeight)) Report("titlebar", $"Declared {name} conflicts with the {policy.TitlebarHeight}px target; verify native allocation.");
                    if (TerminalRole(rule.Selector, IsHeader) && name != "max-height" && height > policy.HeaderbarMaximum) Report("headerbar", $"Declared {name} exceeds {policy.HeaderbarMaximum}px; verify native allocation.");
                }
                if (policy.UniformDockIcons && policy.DockIconSize > 0 && IsDockIcon(rule.Selector) && (name is "icon-size" or "-gtk-icon-size" or "width" or "height" or "min-width" or "min-height") && Pixel(value, out var sz) && sz != policy.DockIconSize) Report("dock-size", $"Declared {sz}px differs from {policy.DockIconSize}px icon target.");
                if (policy.MenuItemPadding.Length > 0 && IsMenuItem(rule.Selector) && name == "padding" && IsLiteralEdges(value) && NormalizeEdges(value) != NormalizeEdges(policy.MenuItemPadding)) Report("menu-spacing", $"Expected context item padding {policy.MenuItemPadding}; found {value}.");
            }
        }
        return result;
    }

    private static decimal? Milliseconds(string value)
    {
        var match = Regex.Match(value, @"^(?<n>(?:\d+(?:\.\d+)?|\.\d+))(?<unit>ms|s)$");
        if (!match.Success || !decimal.TryParse(match.Groups["n"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)) return null;
        if (match.Groups["unit"].Value == "s") { if (amount > int.MaxValue / 1000m) return null; amount *= 1000; }
        return amount <= int.MaxValue ? amount : null;
    }

    private static bool HasNestedBlock(string text, StyleRule rule)
    {
        // A conservative guard: braces in quoted strings/comments may also disable fixes, never corrupt them.
        var first = text.IndexOf('{', rule.Start);
        return first < 0 || first >= rule.Close || text.AsSpan(first + 1, rule.Close - first - 1).Contains('{');
    }

    private static bool TerminalRole(string selector, Func<string, bool> predicate) => selector.Split(',').All(part => predicate(Regex.Split(part.Trim(), @"\s+|[>+~]").LastOrDefault() ?? ""));
    private static string FirstFont(string value) => value.Split(',')[0].Trim().Trim('\'', '"');
    private static bool Pixel(string value, out int n) { n = 0; return value.EndsWith("px", StringComparison.Ordinal) && TryInt(value[..^2], out n); }
    private static string NormalizeEdges(string value)
    {
        var p = Regex.Split(value.Trim(), @"\s+").Select(x => x == "0px" ? "0" : x).ToArray();
        return string.Join(" ", p.Length switch { 1 => new[] { p[0], p[0], p[0], p[0] }, 2 => new[] { p[0], p[1], p[0], p[1] }, 3 => new[] { p[0], p[1], p[2], p[1] }, _ => p });
    }
    private static bool LeftControls(string layout) => layout.Split(':')[0].Split(',').Any(v => v.Trim() is "minimize" or "maximize" or "close");

    private static int XmlOffset(string text, XElement element)
    {
        if (element is not IXmlLineInfo info || !info.HasLineInfo()) return -1;
        var index = 0;
        for (var line = 1; line < info.LineNumber; line++) { index = text.IndexOf('\n', index); if (index < 0) return -1; index++; }
        var position = index + info.LinePosition - 1;
        if (position > 0 && position <= text.Length && text[position - 1] == '<') position--;
        return position >= 0 && position < text.Length && text[position] == '<' ? position : -1;
    }
    private static int XmlLiteral(string text, XElement element, string value)
    {
        // Only edit an exact literal text run; preserve attributes, comments, entity references and formatting.
        if (element.Nodes().Count() != 1 || element.FirstNode is not XText || element.FirstNode is XCData || !TryInt(value, out _)) return -1;
        var offset = XmlOffset(text, element);
        if (offset < 0) return -1;
        var match = new Regex(@"\G<property\s+[^<>]*>\s*(?<value>\d+)\s*</property\s*>").Match(text, offset);
        return match.Success && match.Groups["value"].Value == value ? match.Groups["value"].Index : -1;
    }

    /// <summary>Apply nonoverlapping literal edits to the reviewed snapshot. Reject stale or conflicting ranges.</summary>
    public static string CorrectText(string before, IEnumerable<DesignFinding> findings)
    {
        var edits = findings.Where(f => f.CanFix).DistinctBy(f => (f.Offset, f.Length, f.Original, f.Replacement)).OrderByDescending(f => f.Offset).ToArray();
        var end = before.Length;
        foreach (var edit in edits)
        {
            if (edit.Offset > end || edit.Length > end - edit.Offset || before.Substring(edit.Offset, edit.Length) != edit.Original) throw new InvalidOperationException("Design correction ranges overlap or the source changed.");
            end = edit.Offset;
        }
        var result = before;
        foreach (var edit in edits) result = result.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Replacement!);
        return result;
    }
}
