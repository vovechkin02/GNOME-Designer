using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Edits resource manifest entries without modifying unrelated groups or attributes.</summary>
public sealed class ResourceManifest(SourceDocument source)
{
    private XDocument Parse()
    {
        if (source.Text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)) throw new FormatException("DTD declarations are not supported in resource manifests.");
        var xml = XDocument.Parse(source.Text, LoadOptions.PreserveWhitespace);
        if (xml.Root?.Name != "gresources") throw new FormatException("Expected <gresources>.");
        return xml;
    }

    public void Add(string prefix, string file, string alias, bool compressed, string preprocess)
        => Edit(null, prefix, file, alias, compressed, preprocess);

    public void Update(int index, string prefix, string file, string alias, bool compressed, string preprocess)
        => Edit(index, prefix, file, alias, compressed, preprocess);

    private void Edit(int? index, string prefix, string file, string alias, bool compressed, string preprocess)
    {
        if (!prefix.StartsWith('/') || prefix.Contains('\\') || prefix.Split('/').Any(p => p is "." or "..") || string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file) || file.Contains(':') || file.Contains('\\') || file.Split('/').Any(p => p is "" or "." or "..")) throw new FormatException("Use an absolute resource prefix and relative slash-separated file.");
        if (alias.Length > 0 && (alias.Contains('\\') || alias.Contains(':') || alias.Split('/').Any(p => p is "" or "." or ".."))) throw new FormatException("Invalid resource alias.");
        if (preprocess.Split(',', StringSplitOptions.RemoveEmptyEntries).Any(p => p is not ("xml-stripblanks" or "json-stripblanks" or "to-pixdata"))) throw new FormatException("Unsupported preprocessing option.");
        var xml = Parse();
        var entries = xml.Root!.Elements("gresource").Elements("file").ToArray();
        if (index is int i && (i < 0 || i >= entries.Length)) throw new ArgumentOutOfRangeException(nameof(index));
        var entry = index is int n ? entries[n] : new XElement("file");
        var uri = prefix.TrimEnd('/') + "/" + (alias.Length == 0 ? file : alias);
        if (entries.Where(e => e != entry).Any(e => ((string?)e.Parent!.Attribute("prefix") ?? "/").TrimEnd('/') + "/" + ((string?)e.Attribute("alias") ?? e.Value.Trim()) == uri)) throw new InvalidOperationException("Resource URI already exists.");
        var group = xml.Root.Elements("gresource").FirstOrDefault(g => ((string?)g.Attribute("prefix") ?? "/") == prefix);
        if (group == null) { group = new XElement("gresource", new XAttribute("prefix", prefix)); xml.Root.Add(group); }
        if (entry.HasElements) throw new FormatException("Complex resource entry must be edited in source.");
        entry.Value = file;
        entry.SetAttributeValue("alias", alias.Length > 0 ? alias : null);
        entry.SetAttributeValue("compressed", compressed ? "true" : null);
        entry.SetAttributeValue("preprocess", preprocess.Length > 0 ? preprocess : null);
        if (entry.Parent != group) { if (entry.Parent != null) entry.Remove(); group.Add(entry); }
        Save(xml);
    }

    private void Save(XDocument xml)
    {
        var declaration = xml.Declaration == null ? "" : xml.Declaration + (source.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
        source.Change(declaration + xml.ToString(SaveOptions.DisableFormatting));
    }

    public void Remove(int index)
    {
        var xml = Parse();
        var entries = xml.Root!.Elements("gresource").Elements("file").ToArray();
        if (index < 0 || index >= entries.Length) throw new ArgumentOutOfRangeException(nameof(index));
        entries[index].Remove();
        Save(xml);
    }
}
