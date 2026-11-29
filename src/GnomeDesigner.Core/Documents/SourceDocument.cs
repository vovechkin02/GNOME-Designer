using System.Buffers;
using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Owns source text, undo history and conflict-aware persistence.</summary>
public sealed class SourceDocument
{
    private readonly DocumentHistory history = new();
    private string saved;
    private byte[]? originalBytes;
    private string? diskFingerprint;
    private Encoding encoding;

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
    public string? DiskFingerprint => originalBytes == null ? null : (diskFingerprint ??= Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(originalBytes)));
    internal long HistoryCharacters => history.RetainedCharacters;
    public bool CanUndo => history.CanUndo;
    public bool HistoryWasTrimmed => history.WasTrimmed;
    public bool CanRedo => history.CanRedo;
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
        history.Record(Text, text);
        Text = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reloads a clean source after an explicit external-change review.</summary>
    public void Reload()
    {
        if (IsDirty) throw new InvalidOperationException("Save or recover the unsaved changes first.");
        var updated = Open(Path);
        Text = saved = updated.Text;
        originalBytes = updated.originalBytes;
        diskFingerprint = null;
        encoding = updated.encoding;
        history.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Undo() => Restore(history.Undo(Text));
    public void Redo() => Restore(history.Redo(Text));

    private void Restore(string? snapshot)
    {
        if (snapshot == null)
            return;
        Text = snapshot;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Rejects edits based on a changed or removed original disk snapshot.</summary>
    public void EnsureUnchangedOnDisk()
    {
        if (originalBytes != null && !MatchesDisk(originalBytes))
            throw new IOException("The file was changed outside GNOME-Designer. Save As or reopen it: " + Path);
    }

    private bool MatchesDisk(byte[] expected)
    {
        if (!File.Exists(Path)) return false;
        using var stream = File.OpenRead(Path);
        if (stream.Length != expected.Length) return false;
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var offset = 0;
            while (offset < expected.Length)
            {
                var count = stream.Read(buffer, 0, Math.Min(buffer.Length, expected.Length - offset));
                if (count == 0 || !buffer.AsSpan(0, count).SequenceEqual(expected.AsSpan(offset, count))) return false;
                offset += count;
            }
            return stream.ReadByte() == -1;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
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
        var preamble = encoding.GetPreamble();
        var bytes = new byte[checked(preamble.Length + encoding.GetByteCount(Text))];
        preamble.AsSpan().CopyTo(bytes);
        encoding.GetBytes(Text.AsSpan(), bytes.AsSpan(preamble.Length));
        AtomicFile.WriteBytes(target, bytes);
        Path = target;
        originalBytes = bytes;
        diskFingerprint = null;
        saved = Text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
