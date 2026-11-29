using System.Xml.Linq;

namespace GnomeDesigner.Core;

/// <summary>Builds disposable native widget samples without application services.</summary>
public static class GalleryDocuments
{
    public static string Matrix(string type, bool gtk3)
    {
        if (type.Contains("Window") || type.Contains("Dialog")) throw new ArgumentException("Use individual previews for windows and dialogs.");
        var box = new XElement("object", new XAttribute("class", "GtkBox"), new XAttribute("id", "gallery"), Property("orientation", "vertical"), Property("spacing", "8"));
        foreach (var state in new[] { "normal", "hover", "active", "focused", "disabled", "checked" })
        {
            var sample = new XElement("object", new XAttribute("class", type), new XAttribute("id", "sample_" + state));
            if (type is "GtkButton" or "GtkLabel" or "GtkCheckButton" or "GtkToggleButton") sample.Add(Property("label", "Sample"));
            if (type == "GtkEntry") sample.Add(Property("placeholder-text", "Sample input"));
            if (type == "GtkProgressBar") sample.Add(Property("fraction", "0.6"));
            if (state == "disabled") sample.Add(Property("sensitive", "false"));
            var row = new XElement("object", new XAttribute("class", "GtkBox"), Property("spacing", "16"), new XElement("child", new XElement("object", new XAttribute("class", "GtkLabel"), Property("label", state), Property("width-request", "100"))), new XElement("child", sample));
            box.Add(new XElement("child", row));
        }
        return new XElement("interface", new XElement("requires", new XAttribute("lib", gtk3 ? "gtk+" : "gtk"), new XAttribute("version", gtk3 ? "3.24" : "4.0")), box).ToString();
    }

    private static XElement Property(string name, string value) => new("property", new XAttribute("name", name), value);
}
