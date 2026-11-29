using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Writes complete replacements beside their target, never directly into the destination.</summary>
internal static class AtomicFile
{
    /// <summary>Replace a file with a complete byte snapshot; preserve the caller's encoding.</summary>
    public static void WriteBytes(string path, byte[] bytes)
    {
        Replace(path, temporary => File.WriteAllBytes(temporary, bytes));
    }

    /// <summary>Replace a file with UTF-8 text without a byte order mark.</summary>
    public static void WriteText(string path, string text)
    {
        Replace(path, temporary => File.WriteAllText(temporary, text, new UTF8Encoding(false)));
    }

    private static void Replace(string path, Action<string> write)
    {
        var temporary = path + ".gnome-designer-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            write(temporary);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
