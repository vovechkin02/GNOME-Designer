using System.Text;

namespace GnomeDesigner.Core;

/// <summary>Recovery records keep the original disk fingerprint and never overwrite it automatically.</summary>
public sealed record ProjectDraft(string Path, string? DiskHash, string? Text);
public sealed record ProjectSession(ProjectDraft[] Documents, int ActiveIndex)
{
    public static ProjectSession Capture(IEnumerable<SourceDocument> documents, SourceDocument? active, bool drafts)
    {
        var all = documents.Where(d => drafts || Path.IsPathRooted(d.Path)).ToArray();
        return new(all.Select(d => new ProjectDraft(d.Path, d.DiskFingerprint, drafts && (d.IsDirty || !Path.IsPathRooted(d.Path)) ? d.Text : null)).ToArray(), Array.IndexOf(all, active));
    }

    public static SourceDocument Restore(ProjectDraft draft)
    {
        if (Path.IsPathRooted(draft.Path) && File.Exists(draft.Path))
        {
            try
            {
                var document = SourceDocument.Open(draft.Path);
                if (draft.Text == null) return document;
                if (draft.DiskHash != null && draft.DiskHash == document.DiskFingerprint) { document.Change(draft.Text); return document; }
            }
            catch (Exception error) when (draft.Text != null && (error is IOException or UnauthorizedAccessException or DecoderFallbackException)) { }

        }
        if (draft.Text == null) throw new FileNotFoundException("Session file no longer exists.", draft.Path);
        var name = "recovered-" + Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(draft.Path);
        var recovered = new SourceDocument(name, "");
        recovered.Change(draft.Text);
        return recovered;
    }
}
