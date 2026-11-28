using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Maps native UTF-8 section columns only when the reported source line matches the snapshot.</summary>
public static class NativeCssLocation
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static (int Offset, int Length, bool Exact) Map(string text, NativeCssSource section)
    {
        var lines = text.Split('\n');
        if (section.Line <= 0 || section.Line > lines.Length) return (0, 0, false);
        int Start(int line) => lines.Take(line - 1).Sum(s => s.Length + 1);
        int? Column(int line, int column, string? evidence)
        {
            if (line <= 0 || line > lines.Length || evidence == null || column <= 0) return null;
            var source = lines[line - 1].TrimEnd('\r');
            if (source != evidence.TrimEnd('\r')) return null;
            try
            {
                var bytes = Utf8.GetBytes(source);
                if (column - 1 > bytes.Length) return null;
                return Start(line) + Utf8.GetCharCount(bytes, 0, column - 1);
            }
            catch (ArgumentException) { return null; }
        }
        var start = Column(section.Line, section.Column, section.LineText);
        if (start == null) return (Start(section.Line), 0, false);
        var end = Column(section.EndLine, section.EndColumn, section.EndLineText);
        // Multi-line native spans can include staged URL rewrites on intermediate lines; navigate to start only.
        return (start.Value, section.EndLine == section.Line && end.HasValue && end.Value >= start.Value ? end.Value - start.Value : 0, true);
    }
}
