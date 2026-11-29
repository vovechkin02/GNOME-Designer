namespace GnomeDesigner.Core;

/// <summary>Stores reversible text changes within explicit per-document retention limits.</summary>
internal sealed class DocumentHistory(int maxEntries = 1000, long maxCharacters = 16_000_000)
{
    private readonly LinkedList<TextChange> undo = new();
    private readonly LinkedList<TextChange> redo = new();
    private long retained;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    internal long RetainedCharacters => retained;
    internal bool WasTrimmed { get; private set; }

    /// <summary>Remember changed text, discarding oldest entries rather than creating a broken history chain.</summary>
    public void Record(string previous, string next)
    {
        if (maxEntries < 1 || maxCharacters < 1)
            throw new InvalidOperationException("Invalid history limits.");
        foreach (var change in redo)
            retained -= change.Cost;
        redo.Clear();
        var prefix = 0;
        var shared = Math.Min(previous.Length, next.Length);
        while (prefix < shared && previous[prefix] == next[prefix])
            prefix++;
        var suffix = 0;
        while (suffix < shared - prefix && previous[^(suffix + 1)] == next[^(suffix + 1)])
            suffix++;
        var removed = previous.Length - prefix - suffix;
        var inserted = next.Length - prefix - suffix;
        if ((long)removed + inserted > maxCharacters)
        {
            undo.Clear();
            retained = 0;
            WasTrimmed = true;
            return;
        }
        var entry = new TextChange(prefix, previous.Substring(prefix, removed), next.Substring(prefix, inserted));
        undo.AddLast(entry);
        retained += entry.Cost;
        while (undo.Count > maxEntries || retained > maxCharacters)
        {
            retained -= undo.First!.Value.Cost;
            undo.RemoveFirst();
            WasTrimmed = true;
        }
    }

    public string? Undo(string current) => Restore(undo, redo, current, true);
    public string? Redo(string current) => Restore(redo, undo, current, false);

    public void Clear()
    {
        undo.Clear();
        redo.Clear();
        retained = 0;
        WasTrimmed = false;
    }

    private static string? Restore(LinkedList<TextChange> from, LinkedList<TextChange> to, string current, bool reverse)
    {
        if (from.Last is not { } item)
            return null;
        var change = item.Value;
        var expected = reverse ? change.Inserted : change.Removed;
        var replacement = reverse ? change.Removed : change.Inserted;
        if (change.Offset > current.Length - expected.Length || !current.AsSpan(change.Offset, expected.Length).SequenceEqual(expected.AsSpan()))
            throw new InvalidOperationException("Document history does not match the current source revision.");
        var restored = string.Concat(current.AsSpan(0, change.Offset), replacement.AsSpan(), current.AsSpan(change.Offset + expected.Length));
        from.RemoveLast();
        to.AddLast(item);
        return restored;
    }

    private sealed record TextChange(int Offset, string Removed, string Inserted)
    {
        public long Cost => (long)Removed.Length + Inserted.Length;
    }
}
