namespace GnomeDesigner.Core;

/// <summary>Bounds individual diagnostic messages and accumulated text independently of the UI.</summary>
internal static class BoundedDiagnostics
{
    public const int TextLimit = 256_000;
    public const int MessageLimit = 8_192;
    public const int ItemLimit = 500;

    public static string LimitMessage(string message)
    {
        if (message.Length <= MessageLimit) return message;
        var end = char.IsHighSurrogate(message[MessageLimit - 1]) ? MessageLimit - 1 : MessageLimit;
        return message[..end] + " … [truncated]";
    }

    public static int TrimPrefix(string text, int limit = TextLimit)
    {
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        var excess = text.Length - limit;
        if (excess <= 0) return 0;
        var newline = text.IndexOf('\n', excess - 1);
        var cut = newline >= 0 && newline < excess + 4096 ? newline + 1 : excess;
        if (cut < text.Length && char.IsLowSurrogate(text[cut])) cut++;
        return cut;
    }
}
