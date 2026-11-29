using System.Text.Json;
using System.Text.RegularExpressions;

namespace GnomeDesigner.Core;

/// <summary>A native St/Clutter actor in stage coordinates. Keys are snapshot-local paths.</summary>
public sealed record ShellActor(string Key, string Name, string Type, string Classes, string Pseudo,
    double X, double Y, double Width, double Height, bool Visible, bool Mapped, ShellActor[] Children,
    string Foreground = "", string Background = "", int Opacity = 255)
{
    public IEnumerable<ShellActor> Traverse()
    {
        yield return this;
        foreach (var child in Children)
            foreach (var actor in child.Traverse())
                yield return actor;
    }

    public string Identity => $"{Key}|{Type}|{Name}|{Classes}";

    public string[] Selectors()
    {
        static bool Valid(string value) => Regex.IsMatch(value, @"^-?[_a-zA-Z][_a-zA-Z0-9-]*$");
        var classes = Classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(Valid).Select(value => "." + value).ToArray();
        var selectors = new List<string>(classes);
        if (Valid(Name)) selectors.Add("#" + Name);
        var pseudo = Pseudo.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(Valid).ToArray();
        selectors.AddRange(selectors.ToArray().SelectMany(selector => pseudo.Select(state => selector + ":" + state)));
        return selectors.Distinct(StringComparer.Ordinal).ToArray();
    }
}

/// <summary>Atomic native screenshot and actor-tree transport, version 1.</summary>
public sealed record ShellFrame(int Protocol, long Sequence, int Width, int Height, double OriginX, double OriginY,
    string Png, ShellActor Root, int Applied, int Attempted, string Error, string Scene, int SceneRevision, string SceneError, string InputError = "", string StyleMode = "overlay", string LayoutStatus = "")
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { MaxDepth = 64 };

    public static ShellFrame Parse(string json)
    {
        var frame = JsonSerializer.Deserialize<ShellFrame>(json, Options) ?? throw new FormatException("Missing Shell frame.");
        if (frame.Protocol != 1 || frame.Sequence <= 0 || frame.Width is <= 0 or > 16384 || frame.Height is <= 0 or > 16384 ||
            !double.IsFinite(frame.OriginX) || !double.IsFinite(frame.OriginY) || string.IsNullOrEmpty(frame.Png) || frame.Root == null)
            throw new FormatException("Invalid Shell frame header.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var actor in frame.Root.Traverse())
        {
            if (keys.Count >= 2000 || string.IsNullOrEmpty(actor.Key) || !keys.Add(actor.Key) ||
                actor.Children == null || actor.Name == null || actor.Type == null || actor.Classes == null || actor.Pseudo == null || actor.Opacity is < 0 or > 255 ||
                !double.IsFinite(actor.X) || !double.IsFinite(actor.Y) || !double.IsFinite(actor.Width) || !double.IsFinite(actor.Height))
                throw new FormatException("Invalid Shell actor tree.");
        }
        return frame;
    }

    public RenderFrame ToRenderFrame()
    {
        var widgets = Root.Traverse().Where(actor => actor.Visible && actor.Mapped && actor.Opacity > 0 && actor.Width > 0 && actor.Height > 0)
            .Select(actor => new WidgetBounds(actor.Key, actor.Type, actor.X - OriginX, actor.Y - OriginY,
                actor.Width, actor.Height, actor.Classes.Split(' ', StringSplitOptions.RemoveEmptyEntries), actor.Foreground, "", actor.Pseudo))
            .ToArray();
        return new RenderFrame(Png, Width, Height, widgets, []);
    }
}
