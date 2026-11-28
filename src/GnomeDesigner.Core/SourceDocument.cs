using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Owns source text, undo history and conflict-aware persistence.</summary>
public sealed class SourceDocument
{
    private readonly Stack<string> undo = new();
    private readonly Stack<string> redo = new();
    private string saved;
    private byte[]? originalBytes;
    private readonly Encoding encoding;

    public SourceDocument(string path, string text)
    {
        Path = path;
        Text = saved = text;
        encoding = new UTF8Encoding(false, true);
    }

    private SourceDocument(string path, string text, byte[] bytes, Encoding sourceEncoding)
        : this(path, text)
    {
        originalBytes = bytes;
        encoding = sourceEncoding;
    }

    public string Path { get; private set; }
    public string Text { get; private set; }
    public bool IsDirty => Text != saved;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public event EventHandler? Changed;

    public static SourceDocument Open(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
        var text = reader.ReadToEnd();
        return new SourceDocument(path, text, bytes, reader.CurrentEncoding);
    }

    public void Change(string text)
    {
        if (text == Text)
            return;
        undo.Push(Text);
        redo.Clear();
        Text = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Undo() => Restore(undo, redo);
    public void Redo() => Restore(redo, undo);

    private void Restore(Stack<string> from, Stack<string> to)
    {
        if (from.Count == 0)
            return;
        to.Push(Text);
        Text = from.Pop();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Rejects edits based on a changed or removed original disk snapshot.</summary>
    public void EnsureUnchangedOnDisk()
    {
        if (originalBytes != null && (!File.Exists(Path) || !File.ReadAllBytes(Path).AsSpan().SequenceEqual(originalBytes)))
            throw new IOException("The file was changed outside GNOME-Designer. Save As or reopen it: " + Path);
    }

    public void Save(string? destination = null)
    {
        var target = destination ?? Path;
        if (string.IsNullOrWhiteSpace(target))
            throw new InvalidOperationException("Choose a destination first.");
        var same = string.Equals(System.IO.Path.GetFullPath(target), System.IO.Path.GetFullPath(Path.Length == 0 ? target : Path), StringComparison.OrdinalIgnoreCase);
        if (same) EnsureUnchangedOnDisk();
        if (same && !IsDirty && originalBytes != null)
            return;
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(Text)).ToArray();
        var temp = target + ".gnome-designer-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, target, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
        Path = target;
        originalBytes = bytes;
        saved = Text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
