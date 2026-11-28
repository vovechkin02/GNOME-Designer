namespace GnomeDesigner.Core;

public sealed record NativeCssNode(int Parent, bool Visible, string Label, CssNode Node);

/// <summary>Builds matching evidence from a native diagnostic snapshot, excluding invisible siblings.</summary>
public sealed class NativeCssTree
{
    private readonly NativeCssNode[] nodes;
    private readonly ILookup<int, int> children;

    public NativeCssTree(NativeCssNode[] nodes)
    {
        if (nodes.Length > 4096) throw new ArgumentException("CSS tree exceeds the inspection limit.");
        for (var i = 0; i < nodes.Length; i++)
            if (i == 0 ? nodes[i].Parent != -1 : nodes[i].Parent < 0 || nodes[i].Parent >= i)
                throw new ArgumentException("Invalid CSS node parent.");
        this.nodes = nodes;
        children = Enumerable.Range(0, nodes.Length).ToLookup(i => nodes[i].Parent);
    }

    public CssNode[] Ancestry(int selected)
    {
        if (selected < 0 || selected >= nodes.Length || !nodes[selected].Visible)
            throw new ArgumentException("Select a visible CSS node.");
        var result = new List<CssNode>();
        for (var i = selected; i >= 0; i = nodes[i].Parent)
        {
            if (!nodes[i].Visible) throw new ArgumentException("The node has a hidden ancestor.");
            var siblings = children[nodes[i].Parent].Where(s => nodes[s].Visible).ToArray();
            var position = Array.IndexOf(siblings, i);
            var previous = position < 0 ? null : siblings.Take(position).Select((s, at) => nodes[s].Node with { Position = at + 1, SiblingCount = siblings.Length }).ToArray();
            result.Add(nodes[i].Node with { Position = position + 1, SiblingCount = position < 0 ? 0 : siblings.Length, PreviousSiblings = previous });
        }
        return result.ToArray();
    }
}
