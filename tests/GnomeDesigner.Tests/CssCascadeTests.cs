using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class CssCascadeTests
{
    private static readonly CssNode[] Button = [new("button", "target", ["primary"], ["hover"])];
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static CascadeResult Resolve(string css, CssNode[]? ancestry = null, int version = 4) =>
        CssCascade.Resolve(new CssSourceIndex([new("theme.css", css)]), ancestry ?? Button, version);

    private static CascadeRow Leading(CascadeResult result, string property) => result.Rows.Single(r => r.Candidate.Property == property && r.Status == CascadeStatus.Leading);

    public static void ProviderPrecedence()
    {
        var index = new CssSourceIndex([new("one.css", "button#target {color: red;}", 900), new("two.css", "button {color: blue;}", 900), new("three.css", "button#target.primary {color: green;}", 800)]);
        var result = CssCascade.Resolve(index, Button, 4);
        Require(Leading(result, "color").Candidate.Value == "blue", "Equal-priority later provider must beat earlier specificity; lower priority must lose.");
        Require(result.Rows.Count(r => r.Status == CascadeStatus.Overridden) == 2, "Overridden declarations not retained.");
    }

    public static void SpecificityAndOrder()
    {
        var css = "button#target, button {color: red;} .primary:hover {color: green;} #target {color: blue;} button#target {color: white; color: black;}";
        var result = Resolve(css);
        Require(Leading(result, "color").Candidate.Value == "black", "Specificity, source order or duplicate declaration order failed.");
        Require(result.Rows.Count == 5, "Grouped selectors should not duplicate one declaration at the same node.");
        Require(new CssSpecificity(1, 0, 0).CompareTo(new CssSpecificity(0, 10000, 0)) > 0, "Specificity must compare lexicographically.");
    }

    public static void Ancestors()
    {
        CssNode[] tree = [Button[0], new("box", "parent", [], []), new("window", "root", [], [])];
        var result = Resolve("#root {font-size: 22px; margin: 20px;} box {font-size: 14px; color: red;} window box > button {color: blue;}", tree);
        Require(Leading(result, "color").Candidate.Value == "blue", "Direct declaration must beat inherited color.");
        Require(result.Rows.Single(r => r.Candidate.Property == "font-size" && r.Status == CascadeStatus.Inherited).Candidate.Value == "14px", "Nearest ancestor must win.");
        Require(!result.Rows.Any(r => r.Candidate.Property.StartsWith("margin") && r.Status == CascadeStatus.Inherited), "Margin is not inherited by default.");
    }

    public static void ExplicitInheritance()
    {
        CssNode[] tree = [Button[0], new("box", "parent", [], []), new("window", "root", [], [])];
        var result = Resolve("button {padding-top: inherit; color: unset;} box {padding-top: 4px; color: red;} window {padding-top: 99px;}", tree);
        Require(result.Rows.Count(r => r.Status == CascadeStatus.ExplicitInheritance) == 2, "Explicit inheritance not reported.");
        Require(result.Rows.Any(r => r.Candidate.Property == "padding-top" && r.Status == CascadeStatus.Inherited && r.Candidate.Value == "4px"), "Non-inherited property should delegate to immediate parent.");
        var gap = Resolve("button {padding-top: inherit;} window {padding-top: 99px;}", tree);
        Require(!gap.Rows.Any(r => r.Status == CascadeStatus.Inherited), "Non-inherited property must not cross a missing intermediate declaration.");
    }

    public static void SiblingsAndStructural()
    {
        var sibling = new CssNode("label", "", ["previous"], [], 1, 3);
        var node = Button[0] with { Position = 2, SiblingCount = 3, PreviousSiblings = [sibling] };
        CssNode[] tree = [node, new("box", "", [], [])];
        var result = Resolve("label + button:nth-child(2n) {color: red;} .previous ~ button:nth-last-child(2) {padding: 4px;} button:first-child {color: green;} button:last-child {color: blue;}", tree);
        Require(Leading(result, "color").Candidate.Value == "red", "Adjacent/nth selector failed.");
        Require(Leading(result, "padding-top").Candidate.Value == "4px", "General sibling / nth-last selector failed.");
        Require(Resolve("label + button {color: red;}").Rows.Single().Status == CascadeStatus.Uncertain, "Missing sibling metadata should not invent a match.");
    }

    public static void ShorthandOrder()
    {
        var result = Resolve("button {padding: 2px 4px 8px; padding-left: 16px; background: linear-gradient(red, blue); background-color: blue; border-width: 1px 2px;}");
        Require(Leading(result, "padding-top").Candidate.Value == "2px" && Leading(result, "padding-right").Candidate.Value == "4px" && Leading(result, "padding-bottom").Candidate.Value == "8px" && Leading(result, "padding-left").Candidate.Value == "16px", "Box shorthand expansion or override failed.");
        Require(Leading(result, "border-left-width").Candidate.Value == "2px", "Border shorthand expansion failed.");
        Require(result.Rows.Any(r => r.Candidate.Property == "background-color" && r.Candidate.Shorthand && r.Status == CascadeStatus.Uncertain), "Complex shorthand falsely resolved.");
    }

    public static void UnsupportedAndConditional()
    {
        var result = Resolve("button {color: red;} @media (test) {button {color: blue;}} button:not(.primary:hover) {color: green;} button[data-x] {color: white;} button {color: black !important;} @keyframes pulse {from {color: orange;}}");
        Require(Leading(result, "color").Candidate.Value == "red", "Unsupported syntax incorrectly won.");
        Require(result.Rows.Count(r => r.Status == CascadeStatus.Uncertain) == 3, "Conditional/unsupported candidates must be uncertain.");
        Require(result.Warnings.Any(w => w.Contains("Unsupported selector")) && result.Warnings.Any(w => w.Contains("!important")), "Unsupported diagnostics missing.");
        Require(Resolve("button {--accent: red;}", version: 3).Rows.Single().Status == CascadeStatus.Uncertain, "GTK3 custom properties not supported.");
    }

    public static void ImportsAndLocations()
    {
        var root = Path.Combine(Path.GetTempPath(), "cascade", "root.css");
        var imported = Path.Combine(Path.GetDirectoryName(root)!, "shared.css");
        var css = "/* @import 'ignored.css'; */\n@import\n  url('shared.css');\nbutton {color: blue;}";
        var child = "/* comment */\nbutton {color: red;}";
        var index = new CssSourceIndex([new(root, css)], path => path == imported ? child : throw new IOException("Unknown import"));
        var result = CssCascade.Resolve(index, Button, 4);
        Require(Leading(result, "color").Candidate.Value == "blue", "Imported rule must retain insertion order.");
        var red = result.Rows.Single(r => r.Candidate.Value == "red").Candidate;
        Require(red.Location.Path == imported && red.Location.Line == 2 && child.Substring(red.Location.Offset, red.Location.Length) == "red" && red.Source.ImportChain == root, "Import provenance or offsets incorrect.");
        Require(index.Warnings.Count == 0, "Unexpected import warning.");
    }

    public static void CyclesAndMissingImports()
    {
        var root = Path.Combine(Path.GetTempPath(), "cascade", "root.css");
        var index = new CssSourceIndex([new(root, "@import 'root.css'; @import 'missing.css'; @import 'https://example.com/theme.css'; button {color: red;}")], path => path == root ? "" : throw new IOException("Missing"));
        // Root recursion is detected after loading the referenced source; retain the cycle diagnostic.
        Require(index.Warnings.Any(w => w.Contains("Cyclic")) && index.Warnings.Any(w => w.Contains("Missing")) && index.Warnings.Any(w => w.Contains("Nonlocal")), "Import failures not reported.");
        Require(Leading(CssCascade.Resolve(index, Button, 4), "color").Candidate.Value == "red", "Import failures should not erase valid local rules.");
    }

    public static void SafeSourceEdits()
    {
        var doc = new SourceDocument("theme.css", "/* keep */\nbutton {padding: 2px 4px; color: red;}");
        var original = doc.Text;
        var result = Resolve(doc.Text);
        var candidate = Leading(result, "padding-left").Candidate;
        CssCascade.Edit(doc, candidate, "8px 16px");
        Require(doc.Text == original.Replace("2px 4px", "8px 16px"), "Shorthand edit modified wrong range.");
        try { CssCascade.Edit(doc, candidate, "4px"); throw new Exception("Stale inspection was accepted."); }
        catch (InvalidOperationException) { }
        doc.Undo(); Require(doc.Text == original, "Cascade edit must be undoable.");
    }
}
