using System.Xml;
using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Loads SVG without resolving external XML entities.</summary>
public static class SvgDocument
{
    public static XDocument Parse(string source)
    {
        using var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        if (document.Root?.Name.LocalName != "svg") throw new FormatException("Expected SVG root.");
        return document;
    }
}
