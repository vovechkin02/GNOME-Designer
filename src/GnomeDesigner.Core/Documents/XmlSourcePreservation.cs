using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Preserves original lexical XML outside the smallest safely replaceable changed elements.</summary>
internal static class XmlSourcePreservation
{
    private static readonly Regex Tokens = new("<!--.*?-->|<!\\[CDATA\\[.*?\\]\\]>|<\\?.*?\\?>|</?[^<>\\s]+(?:[^<>\"']|\"[^\"]*\"|'[^']*')*?>", RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static readonly Regex Attributes = new("(?<name>[^\\s=<>/]+)\\s*=\\s*(?<quote>['\"])(?<value>.*?)\\k<quote>", RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private sealed record Span(int Start, int OpenEnd, int CloseStart, int End);
    private sealed record Edit(int Start, int Length, string Value);

    /// <summary>Returns a verified source patch, or null when serialization must be used.</summary>
    public static string? TryPatch(string original, XDocument updated, bool crlf)
    {
        try
        {
            var before = UiDocument.Parse(original);
            var elements = before.Descendants().ToArray();
            var spans = new Dictionary<XElement, Span>();
            var stack = new Stack<(XElement Element, int Start, int OpenEnd)>();
            var index = 0;
            foreach (Match match in Tokens.Matches(original))
            {
                var token = match.Value;
                if (token.StartsWith("<!") || token.StartsWith("<?")) continue;
                if (token.StartsWith("</"))
                {
                    var item = stack.Pop();
                    spans.Add(item.Element, new(item.Start, item.OpenEnd, match.Index, match.Index + match.Length));
                }
                else
                {
                    var element = elements[index++];
                    if (token.EndsWith("/>")) spans.Add(element, new(match.Index, match.Index + match.Length, -1, match.Index + match.Length));
                    else stack.Push((element, match.Index, match.Index + match.Length));
                }
            }
            if (stack.Count != 0 || index != elements.Length) return null;
            var edits = new List<Edit>();
            string Lines(string value) => crlf ? value.Replace("\r\n", "\n").Replace("\n", "\r\n") : value;
            void Replace(XElement old, XElement next)
            {
                if (XNode.DeepEquals(old, next)) return;
                var span = spans[old];
                var mark = edits.Count;
                var oldAttributes = old.Attributes().ToArray();
                var newAttributes = next.Attributes().ToArray();
                var compatible = old.Name == next.Name && oldAttributes.Select(a => a.Name).SequenceEqual(newAttributes.Select(a => a.Name));
                if (compatible)
                {
                    var lexical = Attributes.Matches(original[span.Start..span.OpenEnd]).Cast<Match>().ToArray();
                    if (lexical.Length != oldAttributes.Length) compatible = false;
                    else for (var i = 0; i < oldAttributes.Length; i++)
                    {
                        if (oldAttributes[i].Value == newAttributes[i].Value) continue;
                        if (oldAttributes[i].IsNamespaceDeclaration) { compatible = false; break; }
                        var value = lexical[i].Groups["value"];
                        edits.Add(new(span.Start + value.Index, value.Length, Escape(newAttributes[i].Value, true)));
                    }
                }
                if (compatible)
                {
                    var a = old.Nodes().ToArray(); var b = next.Nodes().ToArray();
                    if (a.Length == b.Length && a.Zip(b).All(pair => pair.First is XElement x && pair.Second is XElement y && x.Name == y.Name || pair.First is not XElement && XNode.DeepEquals(pair.First, pair.Second)))
                    {
                        for (var i = 0; i < a.Length; i++) if (a[i] is XElement x && b[i] is XElement y) Replace(x, y);
                        return;
                    }
                    if (span.CloseStart >= 0 && a.All(n => n is XText and not XCData) && b.All(n => n is XText and not XCData))
                    {
                        edits.Add(new(span.OpenEnd, span.CloseStart - span.OpenEnd, Lines(Escape(next.Value, false))));
                        return;
                    }
                }
                edits.RemoveRange(mark, edits.Count - mark);
                edits.Add(new(span.Start, span.End - span.Start, Lines(next.ToString(SaveOptions.DisableFormatting))));
            }
            Replace(before.Root!, updated.Root!);
            var result = original;
            foreach (var edit in edits.OrderByDescending(e => e.Start)) result = result.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Value);
            return XNode.DeepEquals(UiDocument.Parse(result), updated) ? result : null;
        }
        catch (Exception error) when (error is System.Xml.XmlException or ArgumentException or InvalidOperationException or RegexMatchTimeoutException or KeyNotFoundException or IndexOutOfRangeException) { return null; }
    }

    private static string Escape(string value, bool attribute)
    {
        var escaped = value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\r", "&#13;");
        return attribute ? escaped.Replace("\"", "&quot;").Replace("'", "&apos;").Replace("\n", "&#10;").Replace("\t", "&#9;") : escaped;
    }
}
