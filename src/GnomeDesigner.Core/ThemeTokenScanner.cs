using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Lexically scans supported stylesheet statements, ignoring comments, strings and URL payloads.</summary>
internal sealed class ThemeTokenScanner
{
    private const string Identifier = @"[A-Za-z_][A-Za-z0-9_-]*";
    private const string CustomIdentifier = @"--[A-Za-z0-9_-]+";
    private static readonly Regex Definition = new(@"^\s*(?:(?<gtk>@define-color)\s+(?<g>" + Identifier + @")\s+|(?<c>" + CustomIdentifier + @")\s*:\s*|(?<s>\$" + Identifier + @")\s*:\s*)", RegexOptions.CultureInvariant);
    private static readonly Regex Reference = new(@"(?<var>(?<![\w-])var\s*\(\s*(?<c>" + CustomIdentifier + @")(?=\s*[,)]))|(?<![\w@-])@(?<g>" + Identifier + @")(?![\w-])|(?<![\w$-])(?<s>\$" + Identifier + @")(?![\w-])", RegexOptions.CultureInvariant);
    private static readonly Regex Import = new("^\\s*@(?:import|use|forward)\\s+(?:url\\(\\s*)?(['\"])(?<target>[^'\"]+)\\1", RegexOptions.CultureInvariant);
    private readonly ThemeTokenFile file;
    private readonly List<string> contexts = [];
    private readonly int[] lineStarts;
    private readonly string masked;
    private readonly string commentMasked;
    private readonly bool sass;

    public List<ThemeTokenOccurrence> Occurrences { get; } = [];
    public List<ThemeImport> Imports { get; } = [];
    public List<ThemeTokenDiagnostic> Diagnostics { get; } = [];
    public bool UnsafeRename { get; private set; }

    public ThemeTokenScanner(ThemeTokenFile file)
    {
        this.file = file;
        sass = Path.GetExtension(file.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase);
        lineStarts = [0, .. file.Text.Select((c, i) => (c, i)).Where(p => p.c == '\n').Select(p => p.i + 1)];
        (masked, commentMasked) = Mask(file.Text);
        Scan();
    }

    private int Line(int offset)
    {
        var index = Array.BinarySearch(lineStarts, offset);
        return index >= 0 ? index + 1 : ~index;
    }

    private void Warn(int offset, string message, bool unsafeRename = false)
    {
        Diagnostics.Add(new(file.Path, Line(offset), message));
        UnsafeRename |= unsafeRename;
    }

    private (string, string) Mask(string text)
    {
        var result = text.ToCharArray();
        var comments = text.ToCharArray();
        void Blank(char[] chars, int start, int end)
        {
            for (var j = start; j < end; j++) if (chars[j] is not ('\r' or '\n')) chars[j] = ' ';
        }
        for (var i = 0; i < text.Length;)
        {
            var start = i;
            if (text.AsSpan(i).StartsWith("/*", StringComparison.Ordinal))
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
                if (end < 0) Warn(start, "Unclosed comment.", true);
                Blank(result, start, i); Blank(comments, start, i);
            }
            else if (sass && text.AsSpan(i).StartsWith("//", StringComparison.Ordinal))
            {
                var end = text.IndexOf('\n', i + 2);
                i = end < 0 ? text.Length : end;
                Blank(result, start, i); Blank(comments, start, i);
            }
            else if (text[i] is '\'' or '"')
            {
                var quote = text[i++];
                var closed = false;
                while (i < text.Length)
                {
                    if (text[i] == '\\') { i = Math.Min(i + 2, text.Length); continue; }
                    if (text[i++] == quote) { closed = true; break; }
                }
                if (!closed) Warn(start, "Unclosed quoted string.", true);
                if (sass && text[start..i].Contains("#{", StringComparison.Ordinal)) Warn(start, "Sass string interpolation is not refactorable.", true);
                // A non-whitespace marker prevents the string from disappearing from value boundaries.
                Blank(result, start, i);
                result[start] = '\u0001';
            }
            else if ((i == 0 || !IsNameCharacter(text[i - 1])) && text.AsSpan(i).StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            {
                i += 4;
                var quote = '\0';
                var closed = false;
                while (i < text.Length)
                {
                    var c = text[i++];
                    if (c == '\\') { i = Math.Min(i + 1, text.Length); continue; }
                    if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                    if (c is '\'' or '"') quote = c;
                    else if (c == ')') { closed = true; break; }
                }
                if (!closed) Warn(start, "Unclosed URL.", true);
                if (sass && text[start..i].Contains('$')) Warn(start, "Dynamic Sass URL is not refactorable.", true);
                Blank(result, start, i);
                result[start] = '\u0001';
            }
            else
            {
                if (text[i] == '\\') Warn(i, "CSS identifier escapes are not refactorable.", true);
                if (sass && text.AsSpan(i).StartsWith("#{", StringComparison.Ordinal)) Warn(i, "Sass interpolation is not refactorable.", true);
                i++;
            }
        }
        return (new string(result), new string(comments));
    }

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';

    private void Scan()
    {
        var start = 0;
        var parens = 0;
        var brackets = 0;
        for (var i = 0; i < masked.Length; i++)
        {
            switch (masked[i])
            {
                case '(': parens++; break;
                case ')': parens--; break;
                case '[': brackets++; break;
                case ']': brackets--; break;
            }
            if (parens < 0 || brackets < 0) { Warn(i, "Unbalanced expression.", true); return; }
            if (parens != 0 || brackets != 0) continue;
            switch (masked[i])
            {
                case '{':
                    var context = masked[start..i].Trim();
                    if (Regex.IsMatch(context, @"^@(import|use|forward|define-color)\b")) Warn(start, "Unexpected block in token or import directive.", true);
                    if (context.StartsWith("--", StringComparison.Ordinal) && context.Contains(':')) Warn(start, "Block-valued custom properties are not refactorable.", true);
                    if (sass && (context.Contains('$') || context.StartsWith("@mixin") || context.StartsWith("@function"))) Warn(start, "Dynamic Sass scope is not refactorable.", true);
                    contexts.Add(context);
                    start = i + 1;
                    break;
                case '}':
                    Statement(start, i);
                    if (contexts.Count == 0) { Warn(i, "Unmatched closing brace.", true); return; }
                    contexts.RemoveAt(contexts.Count - 1);
                    start = i + 1;
                    break;
                case ';':
                    Statement(start, i);
                    start = i + 1;
                    break;
            }
        }
        if (start < masked.Length) Statement(start, masked.Length);
        if (contexts.Count != 0 || parens != 0 || brackets != 0) Warn(masked.Length, "Unclosed stylesheet block or expression.", true);
    }

    private void Statement(int start, int end)
    {
        var statement = masked[start..end];
        if (string.IsNullOrWhiteSpace(statement)) return;
        var trimmed = statement.TrimStart();
        if (Regex.IsMatch(trimmed, @"^@(import|use|forward)\b"))
        {
            var match = Import.Match(commentMasked[start..end]);
            if (match.Success) Imports.Add(new(file.Path, Line(start + match.Groups["target"].Index), match.Groups["target"].Value, null));
            else Warn(start, "Dynamic, unquoted or unsupported import; inspect manually.", true);
            if (sass && (!trimmed.StartsWith("@import", StringComparison.Ordinal) || trimmed.Contains(','))) Warn(start, "Sass modules or multiple imports require manual refactoring.", true);
            return;
        }
        var definition = Definition.Match(statement);
        if (!definition.Success && trimmed.StartsWith("@define-color", StringComparison.Ordinal)) Warn(start, "Malformed or unsupported named color definition.", true);
        ThemeTokenKey? owner = null;
        var valueOffset = -1;
        var context = contexts.Count == 0 ? "Top level" : string.Join(" / ", contexts);
        if (definition.Success)
        {
            var group = definition.Groups["g"].Success ? "g" : definition.Groups["c"].Success ? "c" : "s";
            var name = definition.Groups[group];
            owner = Key(group, name.Value);
            valueOffset = start + definition.Length;
            // Regex whitespace can consume comments; use the original text after the name/separator.
            var rawStart = start + name.Index + name.Length;
            if (group != "g") rawStart = start + statement.IndexOf(':', name.Index + name.Length) + 1;
            while (rawStart < end && char.IsWhiteSpace(file.Text[rawStart])) rawStart++;
            var rawEnd = end;
            while (rawEnd > rawStart && char.IsWhiteSpace(file.Text[rawEnd - 1])) rawEnd--;
            Occurrences.Add(new(owner, file.Path, start + name.Index, name.Length, Line(start + name.Index), true, context, rawStart, rawEnd - rawStart, file.Text[rawStart..rawEnd]));
            if (group == "s" && (contexts.Count != 0 || Regex.IsMatch(statement, @"!(default|global)\b"))) Warn(start, "Scoped or conditional Sass assignment requires manual refactoring.", true);
        }
        else
        {
            var colon = statement.IndexOf(':');
            if (colon >= 0 && !trimmed.StartsWith('@')) valueOffset = start + colon + 1;
            else if (sass && trimmed.StartsWith('@'))
            {
                valueOffset = start;
                if (trimmed.Contains('$')) Warn(start, "Sass directive expressions require manual refactoring.", true);
            }
        }
        if (valueOffset < 0) return;
        foreach (Match reference in Reference.Matches(masked[valueOffset..end]))
        {
            var group = reference.Groups["g"].Success ? "g" : reference.Groups["c"].Success ? "c" : "s";
            var name = reference.Groups[group];
            if (group == "s" && !sass) continue;
            var offset = valueOffset + name.Index;
            if (group == "s" && offset > 0 && masked[offset - 1] == '.') Warn(offset, "Namespaced Sass references require manual refactoring.", true);
            var tail = masked.AsSpan(offset + name.Length, end - offset - name.Length).TrimStart();
            Occurrences.Add(new(Key(group, name.Value), file.Path, offset, name.Length, Line(offset), false, context, Owner: owner, HasFallback: group == "c" && tail.StartsWith(",", StringComparison.Ordinal)));
        }
    }

    /// <summary>Rejects rename when a matching spelling occurs outside recognized token positions.</summary>
    public bool HasUnclassifiedReference(ThemeTokenKey key)
    {
        var expression = key.Kind switch
        {
            ThemeTokenKind.GtkColor => @"(?<![\w@-])@" + Regex.Escape(key.Name) + @"(?![\w-])",
            ThemeTokenKind.CustomProperty => @"(?<![\w-])" + Regex.Escape(key.Name) + @"(?![\w-])",
            _ => @"(?<![\w$-])" + Regex.Escape(key.Name) + @"(?![\w-])"
        };
        if (key.Kind == ThemeTokenKind.SassVariable)
            expression = @"(?<![\w$-])" + string.Concat(key.Name.Select(c => c is '-' or '_' ? "[-_]" : Regex.Escape(c.ToString()))) + @"(?![\w-])";
        var known = Occurrences.Where(o => o.Key == key).Select(o => o.Start).ToHashSet();
        return Regex.Matches(masked, expression).Any(m => !known.Contains(m.Index + (key.Kind == ThemeTokenKind.GtkColor ? 1 : 0)));
    }

    private static ThemeTokenKey Key(string group, string name) => new(group switch
    {
        "g" => ThemeTokenKind.GtkColor,
        "c" => ThemeTokenKind.CustomProperty,
        _ => ThemeTokenKind.SassVariable
    }, name);
}
