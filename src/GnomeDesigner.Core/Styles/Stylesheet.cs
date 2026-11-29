using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

public sealed record Declaration(string Name, string Value, int ValueStart, int ValueLength);
public sealed record StyleRule(string Selector, int Start, int Close, IReadOnlyList<Declaration> Declarations, string[]? Context = null);
public sealed record CssKeyframes(string Name, int Start, int Open, int Close, IReadOnlyList<StyleRule> Frames);
public sealed record ColorToken(string Name, string Value, int Start, int Length);

/// <summary>Locates editable GTK CSS declarations without rewriting surrounding source.</summary>
public sealed class Stylesheet
{
    private readonly SourceDocument source;
    private string? ruleSnapshot;
    private IReadOnlyList<StyleRule>? cachedRules;
    public Stylesheet(SourceDocument source) => this.source = source;

    public IReadOnlyList<StyleRule> Rules
    {
        get
        {
            var text = source.Text;
            if (cachedRules != null && ruleSnapshot == text) return cachedRules;
            var result = new List<StyleRule>();
            Scan(0, text.Length, result, []);
            ruleSnapshot = text;
            return cachedRules = result.AsReadOnly();
        }
    }

    /// <summary>Returns top-level import statements at their original source offsets.</summary>
    public IReadOnlyList<(int Offset, string Statement)> TopLevelImports
    {
        get
        {
            var result = new List<(int, string)>();
            var text = source.Text;
            var start = 0;
            var parentheses = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (Skip(text, ref i)) continue;
                if (text[i] == '(') parentheses++;
                if (text[i] == ')') parentheses--;
                if (parentheses != 0) continue;
                if (text[i] == '{')
                {
                    i = FindClose(text, i, text.Length);
                    if (i < 0) throw new FormatException("Unclosed CSS rule.");
                    start = i + 1;
                }
                else if (text[i] == ';')
                {
                    var statement = Regex.Replace(text[start..i], @"^\s*(?:/\*[\s\S]*?\*/\s*)*", "").Trim();
                    if (Regex.IsMatch(statement, @"^@import\s")) result.Add((start, statement));
                    start = i + 1;
                }
            }
            return result;
        }
    }

    /// <summary>Finds top-level, named keyframe blocks without treating nested or unsupported syntax as editable.</summary>
    public IReadOnlyList<CssKeyframes> Keyframes
    {
        get
        {
            var result = new List<CssKeyframes>();
            var text = source.Text;
            var segment = 0;
            var parentheses = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (Skip(text, ref i)) continue;
                if (text[i] == '(') parentheses++;
                if (text[i] == ')') parentheses--;
                if (parentheses != 0) continue;
                if (text[i] == ';') { segment = i + 1; continue; }
                if (text[i] != '{') continue;
                var close = FindClose(text, i, text.Length);
                if (close < 0) throw new FormatException("Unclosed CSS rule.");
                var header = Regex.Replace(text[segment..i], @"^\s*(?:/\*[\s\S]*?\*/\s*)*", "").Trim();
                var match = Regex.Match(header, @"\A@keyframes\s+([-_a-zA-Z][-_a-zA-Z0-9]*)\z");
                if (match.Success)
                {
                    var start = segment;
                    while (start < i)
                    {
                        if (char.IsWhiteSpace(text[start])) { start++; continue; }
                        if (text[start] == '/' && start + 1 < i && text[start + 1] == '*') { Skip(text, ref start); start++; continue; }
                        break;
                    }
                    var frames = new List<StyleRule>();
                    Scan(i + 1, close, frames, [header]);
                    result.Add(new(match.Groups[1].Value, start, i, close, frames));
                }
                i = close;
                segment = i + 1;
            }
            return result;
        }
    }

    private void Scan(int start, int end, List<StyleRule> result, string[] context)
    {
        var text = source.Text;
        var segment = start;
        var parentheses = 0;
        for (var i = start; i < end; i++)
        {
            if (Skip(text, ref i))
                continue;
            if (text[i] == '(') parentheses++;
            if (text[i] == ')') parentheses--;
            if (parentheses != 0) continue;
            if (text[i] == ';')
                segment = i + 1;
            if (text[i] != '{')
                continue;
            var close = FindClose(text, i, end);
            if (close < 0)
                throw new FormatException("Unclosed CSS rule.");
            var selector = Regex.Replace(text[segment..i], @"/\*[\s\S]*?\*/", "").Trim();
            if (selector.StartsWith('@'))
                Scan(i + 1, close, result, [..context, selector]);
            else if (selector.Length > 0)
                result.Add(new StyleRule(selector, segment, close, ReadDeclarations(i + 1, close), context));
            i = close;
            segment = i + 1;
        }
    }

    private IReadOnlyList<Declaration> ReadDeclarations(int start, int end)
    {
        var text = source.Text;
        var result = new List<Declaration>();
        var segment = start;
        var colon = -1;
        var parentheses = 0;
        for (var i = start; i <= end; i++)
        {
            if (i < end && Skip(text, ref i))
                continue;
            var c = i == end ? ';' : text[i];
            if (c == '(') parentheses++;
            if (c == ')') parentheses--;
            if (parentheses == 0 && c == ':' && colon < 0) colon = i;
            if (parentheses != 0 || c != ';') continue;
            if (colon >= 0)
            {
                var name = Regex.Replace(text[segment..colon], @"/\*[\s\S]*?\*/", "").Trim();
                var a = colon + 1;
                var b = i;
                while (a < b && char.IsWhiteSpace(text[a])) a++;
                while (b > a && char.IsWhiteSpace(text[b - 1])) b--;
                if (Regex.IsMatch(name, @"^[\w-]+$")) result.Add(new(name, text[a..b], a, b - a));
            }
            segment = i + 1;
            colon = -1;
        }
        return result;
    }

    private static bool Skip(string text, ref int i)
    {
        if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
        {
            var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
            if (end < 0) throw new FormatException("Unclosed CSS comment.");
            i = end + 1;
            return true;
        }
        if (text[i] is not ('\'' or '"')) return false;
        var quote = text[i];
        while (++i < text.Length)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == quote) return true;
        }
        throw new FormatException("Unclosed CSS string.");
    }

    private static int FindClose(string text, int open, int end)
    {
        var depth = 1;
        for (var i = open + 1; i < end; i++)
        {
            if (Skip(text, ref i)) continue;
            if (text[i] == '{') depth++;
            if (text[i] == '}' && --depth == 0) return i;
        }
        return -1;
    }

    public IReadOnlyList<ColorToken> Tokens => new ThemeTokenScanner(new ThemeTokenFile(source.Path, source.Text)).Occurrences
        .Where(o => o.IsDefinition).Select(o => new ColorToken(o.Key.Name, o.Value, o.ValueStart, o.ValueLength)).ToArray();

    public void Set(Declaration declaration, string value)
    {
        if (!Rules.SelectMany(rule => rule.Declarations).Contains(declaration)) throw new InvalidOperationException("Declaration changed; select it again.");
        Replace(declaration.ValueStart, declaration.ValueLength, ValidateValue(value));
    }
    public void Set(ColorToken token, string value)
    {
        var graph = new ThemeTokenGraph([new(source.Path, source.Text)]);
        var definition = graph.Occurrences.SingleOrDefault(o => o.IsDefinition && o.Key.Name == token.Name && o.ValueStart == token.Start && o.ValueLength == token.Length && o.Value == token.Value)
            ?? throw new InvalidOperationException("Token definition changed; select it again.");
        var change = graph.SetValues([definition], value).SingleOrDefault();
        if (change != null) source.Change(change.After);
    }
    public void AddDeclaration(StyleRule rule, string name, string value)
    {
        if (!Regex.IsMatch(name, @"^[\w-]+$")) throw new ArgumentException("Invalid CSS property name.");
        if (!Rules.Any(candidate => candidate.Start == rule.Start && candidate.Close == rule.Close && candidate.Selector == rule.Selector && candidate.Declarations.SequenceEqual(rule.Declarations))) throw new InvalidOperationException("Rule changed; select it again.");
        var prefix = source.Text[..rule.Close].TrimEnd().EndsWith(';') || rule.Declarations.Count == 0 ? "" : ";";
        Replace(rule.Close, 0, $"{prefix}\n    {name}: {ValidateValue(value)};\n");
    }
    public void AddRule(string selector)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.IndexOfAny(['{', '}', ';']) >= 0) throw new ArgumentException("Invalid selector.");
        source.Change(source.Text + $"\n{selector} {{\n}}\n");
    }
    /// <summary>Edits the last unconditional exact selector, or adds one undoable rule.</summary>
    public void SetSelectorDeclaration(string selector, string name, string value)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.IndexOfAny(['{', '}', ';']) >= 0)
            throw new ArgumentException("Invalid selector.");
        if (!Regex.IsMatch(name, @"^[\w-]+$")) throw new ArgumentException("Invalid CSS property name.");
        value = ValidateValue(value);
        var rule = Rules.LastOrDefault(candidate => candidate.Selector == selector && (candidate.Context?.Length ?? 0) == 0);
        if (rule == null)
        {
            source.Change(source.Text + $"\n{selector} {{\n    {name}: {value};\n}}\n");
            return;
        }
        var declaration = rule.Declarations.LastOrDefault(candidate => candidate.Name == name);
        if (declaration == null) AddDeclaration(rule, name, value);
        else Set(declaration, value);
    }

    private static string ValidateValue(string value)
    {
        if (value.IndexOfAny(['{', '}', ';']) >= 0) throw new ArgumentException("Use the source editor for complex CSS syntax.");
        return value;
    }
    private void Replace(int start, int length, string value) => source.Change(source.Text.Remove(start, length).Insert(start, value));
}
