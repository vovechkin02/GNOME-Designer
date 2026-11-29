using System.Globalization;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>Source-backed authoring of named, top-level GTK keyframe blocks.</summary>
public sealed class CssAnimationEditor(SourceDocument source)
{
    public IReadOnlyList<CssKeyframes> Blocks => new Stylesheet(source).Keyframes;

    public static decimal[]? Positions(string selector)
    {
        var values = new List<decimal>();
        foreach (var part in selector.Split(',', StringSplitOptions.TrimEntries))
        {
            if (part == "from") values.Add(0);
            else if (part == "to") values.Add(100);
            else if (Regex.IsMatch(part, @"\A(?:\d+(?:\.\d*)?|\.\d+)%\z") && decimal.TryParse(part[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent) && percent is >= 0 and <= 100) values.Add(percent);
            else return null;
        }
        return values.Count == 0 ? null : values.ToArray();
    }

    private CssKeyframes Find(string name)
    {
        var matches = Blocks.Where(b => b.Name == name).ToArray();
        if (matches.Length != 1) throw new InvalidOperationException("Select a unique top-level keyframe name.");
        if (matches[0].Frames.Any(f => Positions(f.Selector) == null || f.Context?.Length != 1)) throw new InvalidOperationException("Unsupported nested or complex keyframe syntax. Use source editing.");
        return matches[0];
    }

    public void Add(string name)
    {
        if (!Regex.IsMatch(name, @"\A[-_a-zA-Z][-_a-zA-Z0-9]*\z") || name is "none" or "initial" or "inherit" or "unset" || Blocks.Any(b => b.Name == name)) throw new ArgumentException("Choose a unique CSS animation identifier.");
        source.Change(source.Text + $"\n@keyframes {name} {{\n    from {{ opacity: 0; }}\n    to {{ opacity: 1; }}\n}}\n");
    }

    public void AddFrame(string name, decimal percent)
    {
        var block = Find(name);
        if (percent is < 0 or > 100 || block.Frames.Any(f => Positions(f.Selector)!.Contains(percent))) throw new ArgumentException("Choose an unused position from 0 to 100 percent.");
        source.Change(source.Text.Insert(block.Close, "\n    " + percent.ToString("0.####", CultureInfo.InvariantCulture) + "% { opacity: 1; }\n"));
    }

    public void SetDeclaration(string name, int index, string property, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A declaration value is required.");
        var rule = Find(name).Frames[index];
        var stylesheet = new Stylesheet(source);
        var declaration = rule.Declarations.LastOrDefault(d => d.Name == property);
        if (declaration == null) stylesheet.AddDeclaration(rule, property, value);
        else stylesheet.Set(declaration, value);
    }

    public void RemoveFrame(string name, int index)
    {
        var block = Find(name);
        var frame = block.Frames[index];
        // Preserve leading whitespace and comments outside the explicitly removed frame.
        var start = frame.Start;
        while (start < frame.Close)
        {
            if (char.IsWhiteSpace(source.Text[start])) { start++; continue; }
            if (source.Text.AsSpan(start).StartsWith("/*"))
            {
                var end = source.Text.IndexOf("*/", start + 2, StringComparison.Ordinal);
                if (end < 0) throw new FormatException("Unclosed CSS comment.");
                start = end + 2; continue;
            }
            break;
        }
        source.Change(source.Text.Remove(start, frame.Close + 1 - start));
    }

    /// <summary>Builds a paused native animation sample at a requested time, without modifying the source.</summary>
    public string Sample(string name, decimal percent, int duration)
    {
        var block = Find(name);
        if (percent is < 0 or > 100 || duration is < 1 or > 60000) throw new ArgumentOutOfRangeException(nameof(percent));
        var elapsed = (duration * percent / 100).ToString("0.####", CultureInfo.InvariantCulture);
        return source.Text[block.Start..(block.Close + 1)] + $"\n#designer-value-sample {{ animation-name: {name}; animation-duration: {duration.ToString(CultureInfo.InvariantCulture)}ms; animation-delay: -{elapsed}ms; animation-timing-function: linear; animation-iteration-count: 1; animation-fill-mode: both; animation-play-state: paused; }}";
    }
}
