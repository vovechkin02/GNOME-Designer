namespace GnomeDesigner.Core;

/// <summary>Matches exact quoted or XML-delimited resource URIs in one source scan.</summary>
internal sealed class ResourceReferenceIndex
{
    private sealed class Node
    {
        public Dictionary<char, Node> Children { get; } = new();
        public string? Uri { get; set; }
    }

    private readonly Node root = new();
    private readonly Dictionary<string, int> order = new(StringComparer.Ordinal);

    public ResourceReferenceIndex(IEnumerable<string> uris)
    {
        foreach (var uri in uris)
        {
            if (uri.Length <= 1 || !order.TryAdd(uri, order.Count)) continue;
            Add('"' + uri + '"', uri);
            Add('\'' + uri + '\'', uri);
            Add('>' + uri + '<', uri);
        }
    }

    private void Add(string pattern, string uri)
    {
        var node = root;
        foreach (var character in pattern)
        {
            if (!node.Children.TryGetValue(character, out var next))
            {
                next = new Node();
                node.Children.Add(character, next);
            }
            node = next;
        }
        node.Uri = uri;
    }

    public IEnumerable<string> Match(string text)
    {
        var matches = new HashSet<string>(StringComparer.Ordinal);
        for (var start = 0; start < text.Length; start++)
        {
            if (text[start] is not ('"' or '\'' or '>')) continue;
            var node = root;
            for (var index = start; index < text.Length; index++)
            {
                if (!node.Children.TryGetValue(text[index], out var next)) break;
                node = next;
                if (node.Uri is { } uri) matches.Add(uri);
            }
        }
        return matches.OrderBy(uri => order[uri]);
    }
}
