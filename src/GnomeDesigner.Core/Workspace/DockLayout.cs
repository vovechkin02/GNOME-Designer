using System.Text.Json.Serialization;

namespace GnomeDesigner.Core;

/// <summary>Identifies a split orientation independently of any windowing toolkit.</summary>
public enum DockAxis { Columns, Rows }

/// <summary>Describes a target relative to a dock group.</summary>
public enum DockPlacement { Tabs, Left, Right, Top, Bottom }

/// <summary>Identifies the edge of the main workspace used by a parked panel.</summary>
public enum DockEdge { Left, Right, Top, Bottom }

/// <summary>A persistent split or tab group. The document group is never movable.</summary>
public sealed record DockNode(string Id, string[] Tabs, string? Selected = null, DockAxis? Axis = null,
    double Ratio = .5, DockNode? First = null, DockNode? Second = null)
{
    public const string DocumentId = "documents";
    [JsonIgnore]
    public bool IsDocument => Id == DocumentId;
    [JsonIgnore]
    public bool IsSplit => Axis.HasValue;

    public static DockNode Group(params string[] tabs) => new(Guid.NewGuid().ToString("N"), tabs, tabs.FirstOrDefault());
    public static DockNode Split(DockAxis axis, double ratio, DockNode first, DockNode second) =>
        new(Guid.NewGuid().ToString("N"), [], null, axis, ratio, first, second);

    public IEnumerable<DockNode> Descendants()
    {
        yield return this;
        if (First != null) foreach (var node in First.Descendants()) yield return node;
        if (Second != null) foreach (var node in Second.Descendants()) yield return node;
    }
}

/// <summary>Floating window bounds in Windows screen coordinates.</summary>
public sealed record DockBounds(int X, int Y, int Width, int Height);

/// <summary>A separately owned floating split tree.</summary>
public sealed record DockFloat(string Id, DockNode Root, DockBounds Bounds);

/// <summary>A hidden or auto-hidden tool, with its preferred strip edge.</summary>
public sealed record DockParked(string Panel, DockEdge Edge, bool Hidden);

/// <summary>Last known main-workspace group for a tool that leaves the main tree.</summary>
public sealed record DockHome(string Group, DockEdge Edge);

/// <summary>Versioned workspace layout. Operations return replacement trees and never mutate their inputs.</summary>
public sealed record DockLayout(DockNode Root, DockFloat[] Floating, DockParked[] Parked,
    Dictionary<string, DockHome> Homes, int Version = 1)
{
    public static readonly IReadOnlyList<string> ToolNames = Array.AsReadOnly(new[]
    {
        "Project", "Toolbox", "Outline", "CSS rules", "Tokens", "Properties", "Problems", "Output"
    });

    public static DockLayout Default()
    {
        var center = DockNode.Split(DockAxis.Rows, .74, new(DockNode.DocumentId, []), DockNode.Group("Problems", "Output"));
        var right = DockNode.Split(DockAxis.Rows, .40, DockNode.Group("Outline", "CSS rules", "Tokens"), DockNode.Group("Properties"));
        var root = DockNode.Split(DockAxis.Columns, .18, DockNode.Group("Project", "Toolbox"),
            DockNode.Split(DockAxis.Columns, .72, center, right));
        return new(root, [], [], new(StringComparer.Ordinal));
    }

    /// <summary>Migrates the previous four-slot arrangement without dropping any tool.</summary>
    public static DockLayout FromLegacy(IReadOnlyDictionary<string, string>? locations, IReadOnlyDictionary<string, int[]>? floating)
    {
        var groups = new Dictionary<string, string[]>
        {
            ["Project / Toolbox"] = ["Project", "Toolbox"], ["Outline / Styles"] = ["Outline", "CSS rules", "Tokens"],
            ["Properties"] = ["Properties"], ["Diagnostics"] = ["Problems", "Output"]
        };
        var layout = Default();
        if (locations != null && locations.Count == groups.Count && locations.Keys.All(groups.ContainsKey) && locations.Values.All(groups.ContainsKey) && locations.Values.Distinct().Count() == groups.Count)
        {
            DockNode Visit(DockNode node)
            {
                if (node.IsDocument) return node;
                if (node.IsSplit) return node with { First = Visit(node.First!), Second = Visit(node.Second!) };
                var slot = groups.Single(pair => pair.Value.SequenceEqual(node.Tabs)).Key;
                var tabs = groups[locations.Single(pair => pair.Value == slot).Key];
                return node with { Tabs = tabs, Selected = tabs[0] };
            }
            layout = layout with { Root = Visit(layout.Root) };
        }
        if (floating != null)
            foreach (var (group, bounds) in floating)
                if (groups.TryGetValue(group, out var tabs) && bounds is { Length: 4 })
                    layout = layout.Float(tabs, new(bounds[0], bounds[1], Math.Clamp(bounds[2], 200, 20000), Math.Clamp(bounds[3], 150, 20000)));
        return layout;
    }

    public IEnumerable<DockNode> Nodes() => Root.Descendants().Concat(Floating.SelectMany(window => window.Root.Descendants()));
    public DockNode? Find(string id) => Nodes().FirstOrDefault(node => node.Id == id);
    public DockNode? GroupFor(string panel) => Nodes().FirstOrDefault(node => node.Tabs.Contains(panel));
    public bool IsInMain(string panel) => Root.Descendants().Any(node => node.Tabs.Contains(panel));

    /// <summary>Rejects malformed or obsolete persisted trees before any live controls are moved.</summary>
    public bool IsValid()
    {
        if (Version != 1 || Root == null || Floating == null || Parked == null || Homes == null || Floating.Length > ToolNames.Count || Parked.Length > ToolNames.Count) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var documents = 0;
        bool Visit(DockNode? node, bool main, int depth)
        {
            if (node == null || depth > 20 || string.IsNullOrWhiteSpace(node.Id) || !ids.Add(node.Id) || node.Tabs == null) return false;
            if (node.IsDocument) return main && ++documents == 1 && !node.IsSplit && node.Tabs.Length == 0 && node.Selected == null && node.First == null && node.Second == null;
            if (node.IsSplit)
                return Enum.IsDefined(node.Axis!.Value) && node.Tabs.Length == 0 && node.Selected == null && double.IsFinite(node.Ratio) && node.Ratio is >= .1 and <= .9 && Visit(node.First, main, depth + 1) && Visit(node.Second, main, depth + 1);
            return node.First == null && node.Second == null && node.Tabs.Length > 0 && node.Selected != null && node.Tabs.Contains(node.Selected) && node.Tabs.All(panel => ToolNames.Contains(panel) && seen.Add(panel));
        }
        if (!Visit(Root, true, 0) || documents != 1) return false;
        foreach (var window in Floating)
            if (window == null || string.IsNullOrWhiteSpace(window.Id) || !ids.Add(window.Id) || window.Bounds == null || window.Bounds.Width is < 200 or > 20000 || window.Bounds.Height is < 150 or > 20000 || !Visit(window.Root, false, 0)) return false;
        foreach (var panel in Parked)
            if (panel == null || !Enum.IsDefined(panel.Edge) || !ToolNames.Contains(panel.Panel) || !seen.Add(panel.Panel)) return false;
        return seen.SetEquals(ToolNames) && Homes.All(pair => ToolNames.Contains(pair.Key) && pair.Value != null && !string.IsNullOrWhiteSpace(pair.Value.Group) && Enum.IsDefined(pair.Value.Edge));
    }

    /// <summary>Moves one tab or an ordered set of tabs to a group or to a new adjacent split.</summary>
    public DockLayout Move(IEnumerable<string> panels, string targetId, DockPlacement placement, int? index = null)
    {
        var moving = CheckPanels(panels);
        var target = Find(targetId);
        if (target == null || !Enum.IsDefined(placement) || placement == DockPlacement.Tabs && (target.IsDocument || target.IsSplit)) return this;
        if (placement == DockPlacement.Tabs && index.HasValue)
        {
            var before = Math.Clamp(index.Value, 0, target.Tabs.Length);
            index = target.Tabs.Take(before).Count(panel => !moving.Contains(panel));
        }
        var stripped = Remove(moving);
        var remaining = stripped.Find(targetId);
        if (remaining == null)
        {
            // A group cannot split against itself; a complete self-tab drop only reorders its own tabs.
            if (placement != DockPlacement.Tabs || !target.Tabs.ToHashSet().SetEquals(moving)) return this;
            return Replace(targetId, node => node with { Tabs = moving, Selected = moving[0] });
        }
        if (placement == DockPlacement.Tabs)
        {
            var tabs = remaining.Tabs.ToList();
            tabs.InsertRange(Math.Clamp(index ?? tabs.Count, 0, tabs.Count), moving);
            return stripped.Replace(targetId, node => node with { Tabs = tabs.ToArray(), Selected = moving[0] });
        }
        var group = DockNode.Group(moving);
        var axis = placement is DockPlacement.Left or DockPlacement.Right ? DockAxis.Columns : DockAxis.Rows;
        var first = placement is DockPlacement.Left or DockPlacement.Top;
        return stripped.Replace(targetId, node => DockNode.Split(axis, first ? .30 : .70, first ? group : node, first ? node : group));
    }

    /// <summary>Docks a group at the outside edge of the entire main tree.</summary>
    public DockLayout MoveToEdge(IEnumerable<string> panels, DockEdge edge)
    {
        if (!Enum.IsDefined(edge)) throw new ArgumentOutOfRangeException(nameof(edge));
        var moving = CheckPanels(panels);
        var stripped = Remove(moving);
        var group = DockNode.Group(moving);
        var axis = edge is DockEdge.Left or DockEdge.Right ? DockAxis.Columns : DockAxis.Rows;
        var first = edge is DockEdge.Left or DockEdge.Top;
        return stripped with { Root = DockNode.Split(axis, first ? .22 : .78, first ? group : stripped.Root, first ? stripped.Root : group) };
    }

    /// <summary>Creates a floating group with the supplied tools, remembering their main-tree home.</summary>
    public DockLayout Float(IEnumerable<string> panels, DockBounds bounds)
    {
        var moving = CheckPanels(panels);
        var stripped = Remove(moving);
        return stripped with { Floating = [.. stripped.Floating, new(Guid.NewGuid().ToString("N"), DockNode.Group(moving), bounds)] };
    }

    /// <summary>Removes a tool from its group and places it on an edge strip or in the hidden inventory.</summary>
    public DockLayout Park(string panel, DockEdge edge, bool hidden)
    {
        if (!Enum.IsDefined(edge)) throw new ArgumentOutOfRangeException(nameof(edge));
        var stripped = Remove(CheckPanels([panel]));
        return stripped with { Parked = [.. stripped.Parked, new(panel, edge, hidden)] };
    }

    /// <summary>Returns a tool to its surviving home group or to an edge of the document area.</summary>
    public DockLayout Restore(string panel)
    {
        if (IsInMain(panel)) return this;
        Homes.TryGetValue(panel, out var home);
        var group = home == null ? null : Root.Descendants().FirstOrDefault(node => node.Id == home.Group && !node.IsSplit && !node.IsDocument);
        if (group != null) return Move([panel], group.Id, DockPlacement.Tabs);
        var edge = Parked.FirstOrDefault(item => item.Panel == panel)?.Edge ?? home?.Edge ?? DefaultEdge(panel);
        var restored = Move([panel], DockNode.DocumentId, Placement(edge));
        // If an entire group left the main tree, reunite subsequent returning members.
        if (home != null && restored.GroupFor(panel) is { } replacement)
        {
            var homes = new Dictionary<string, DockHome>(restored.Homes, StringComparer.Ordinal);
            foreach (var (key, value) in restored.Homes)
                if (value.Group == home.Group) homes[key] = new(replacement.Id, edge);
            restored = restored with { Homes = homes };
        }
        return restored;
    }

    public DockLayout RestoreAll()
    {
        var layout = this;
        foreach (var panel in ToolNames) layout = layout.Restore(panel);
        return layout;
    }

    public DockLayout Select(string group, string panel) => Replace(group, node => node.Tabs.Contains(panel) ? node with { Selected = panel } : node);
    public DockLayout Resize(string split, double ratio) => !double.IsFinite(ratio) ? this : Replace(split, node => node.IsSplit ? node with { Ratio = Math.Clamp(ratio, .1, .9) } : node);
    public DockLayout SetBounds(string id, DockBounds bounds) => this with { Floating = Floating.Select(window => window.Id == id ? window with { Bounds = bounds } : window).ToArray() };

    public DockEdge PreferredEdge(string panel)
    {
        var group = Root.Descendants().FirstOrDefault(node => node.Tabs.Contains(panel));
        return (group == null ? null : EdgeFor(group.Id)) ?? Parked.FirstOrDefault(item => item.Panel == panel)?.Edge ?? Homes.GetValueOrDefault(panel)?.Edge ?? DefaultEdge(panel);
    }

    public static DockEdge DefaultEdge(string panel) => panel switch
    {
        "Project" or "Toolbox" => DockEdge.Left,
        "Problems" or "Output" => DockEdge.Bottom,
        _ => DockEdge.Right
    };

    public static DockPlacement Placement(DockEdge edge) => edge switch
    {
        DockEdge.Left => DockPlacement.Left,
        DockEdge.Right => DockPlacement.Right,
        DockEdge.Top => DockPlacement.Top,
        _ => DockPlacement.Bottom
    };

    private static string[] CheckPanels(IEnumerable<string> panels)
    {
        var moving = panels.Distinct(StringComparer.Ordinal).ToArray();
        if (moving.Length == 0 || moving.Any(panel => !ToolNames.Contains(panel))) throw new ArgumentException("Unknown or empty tool selection.", nameof(panels));
        return moving;
    }

    private DockLayout Remove(string[] moving)
    {
        var homes = new Dictionary<string, DockHome>(Homes, StringComparer.Ordinal);
        foreach (var panel in moving)
        {
            var group = Root.Descendants().FirstOrDefault(node => node.Tabs.Contains(panel));
            if (group != null) homes[panel] = new(group.Id, EdgeFor(group.Id) ?? DefaultEdge(panel));
        }
        DockNode? Prune(DockNode node)
        {
            if (node.IsDocument) return node;
            if (node.IsSplit)
            {
                var first = Prune(node.First!);
                var second = Prune(node.Second!);
                return first == null ? second : second == null ? first : node with { First = first, Second = second };
            }
            var tabs = node.Tabs.Where(panel => !moving.Contains(panel)).ToArray();
            return tabs.Length == 0 ? null : node with { Tabs = tabs, Selected = tabs.Contains(node.Selected) ? node.Selected : tabs[0] };
        }
        var floating = new List<DockFloat>();
        foreach (var window in Floating)
        {
            var root = Prune(window.Root);
            if (root != null) floating.Add(window with { Root = root });
        }
        return this with { Root = Prune(Root)!, Floating = floating.ToArray(), Parked = Parked.Where(panel => !moving.Contains(panel.Panel)).ToArray(), Homes = homes };
    }

    private DockEdge? EdgeFor(string group)
    {
        var node = Root;
        while (node.IsSplit)
        {
            var first = node.First!.Descendants().Any(child => child.Id == group);
            var branch = first ? node.First! : node.Second!;
            if (!branch.Descendants().Any(child => child.IsDocument))
                return node.Axis == DockAxis.Columns ? (first ? DockEdge.Left : DockEdge.Right) : (first ? DockEdge.Top : DockEdge.Bottom);
            node = branch;
        }
        return null;
    }

    private DockLayout Replace(string id, Func<DockNode, DockNode> change)
    {
        DockNode Visit(DockNode node) => node.Id == id ? change(node) : node.IsSplit ? node with { First = Visit(node.First!), Second = Visit(node.Second!) } : node;
        return this with { Root = Visit(Root), Floating = Floating.Select(window => window with { Root = Visit(window.Root) }).ToArray() };
    }
}
