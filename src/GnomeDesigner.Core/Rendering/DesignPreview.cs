using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Preview-only scalar data. These values never change a GTK source document.</summary>
public sealed class DesignPreview
{
    public bool SimulateBindings { get; set; }
    public Dictionary<string, Dictionary<string, string>> Values { get; set; } = new(StringComparer.Ordinal);

    public static readonly string[] VisualProperties = "label text title subtitle placeholder-text tooltip-text visible sensitive active inconsistent fraction value selected expanded reveal-child visible-child-name orientation spacing halign valign hexpand vexpand width-request height-request margin-start margin-end margin-top margin-bottom xalign yalign wrap max-width-chars width-chars selectable editable opacity icon-name".Split(' ');

    public static DesignPreview Create(UiDocument document, bool simulate, IEnumerable<(string Id, string Property, string Value)> rows)
    {
        var result = new DesignPreview { SimulateBindings = simulate };
        var ids = document.Objects.Select(node => (string?)node.Attribute("id")).Where(id => !string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, property, value) in rows)
        {
            if (!ids.Contains(id) || !VisualProperties.Contains(property, StringComparer.Ordinal) || value.Length > 4096)
                throw new FormatException("Choose an existing explicit widget ID and a supported visual property (maximum 4096 characters).");
            if (!result.Values.TryGetValue(id, out var fields)) result.Values.Add(id, fields = new(StringComparer.Ordinal));
            if (!fields.TryAdd(property, value)) throw new FormatException($"Duplicate sample value: {id}.{property}.");
            if (fields.Count > 64 || result.Values.Count > 512) throw new FormatException("Too many design-time values.");
        }
        return result;
    }
}

public sealed record PreviewTemplate(string Path, string Xml);

/// <summary>Discovers static builder templates without executing application or build code.</summary>
public static class PreviewTemplates
{
    public static PreviewTemplate[] Discover(IEnumerable<string> files, IEnumerable<SourceDocument> open, string? activePath, bool gtk3, Action<string>? diagnostic = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var drafts = open.Where(d => System.IO.Path.IsPathRooted(d.Path)).GroupBy(d => d.Path, SourcePaths.Comparer).ToDictionary(g => g.Key, g => g.Last().Text, SourcePaths.Comparer);
        var result = new List<PreviewTemplate>();
        var total = 0;
        foreach (var path in files.Concat(drafts.Keys).Distinct(SourcePaths.Comparer))
        {
            cancellation.ThrowIfCancellationRequested();
            if (SourcePaths.Comparer.Equals(path, activePath) || System.IO.Path.GetExtension(path).ToLowerInvariant() is not (".ui" or ".glade")) continue;
            try
            {
                if (!drafts.TryGetValue(path, out var text))
                {
                    if (new FileInfo(path).Length > 2_000_000) { diagnostic?.Invoke("Template discovery skipped large file: " + path); continue; }
                    text = File.ReadAllText(path);
                }
                if (!text.Contains("<template", StringComparison.Ordinal)) continue;
                var xml = UiDocument.Parse(text);
                if (!xml.Root!.Elements("template").Any()) continue;
                if (UiDocument.UsesGtk3(xml, gtk3) != gtk3) continue;
                total += text.Length;
                if (result.Count >= 256 || total > 8_000_000) throw new InvalidOperationException("Template catalog size limit exceeded; narrow the project or disable expansion.");
                result.Add(new(path, text));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Xml.XmlException or FormatException)
            {
                diagnostic?.Invoke("Template discovery: " + path + ": " + error.Message);
            }
        }
        return result.ToArray();
    }
}
