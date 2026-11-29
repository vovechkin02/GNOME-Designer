namespace GnomeDesigner.Core;

/// <summary>Owns only generation directories created inside a private project preview cache.</summary>
internal sealed class ResourceGenerationCache(string root)
{
    private readonly HashSet<string> owned = new(SourcePaths.Comparer);
    public string? Current { get; private set; }
    public bool HasRetired => owned.Any(path => !SourcePaths.Comparer.Equals(path, Current));

    public string Create()
    {
        var path = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        owned.Add(path);
        return path;
    }

    public void Publish(string path)
    {
        if (!owned.Contains(path))
            throw new InvalidOperationException("Resource generation is not owned by this cache.");
        Current = path;
    }

    public void RetireCurrent() => Current = null;

    /// <summary>Remove failed candidates immediately, or retired generations once consumers are stopped.</summary>
    public string[] Collect(string? candidate = null)
    {
        var errors = new List<string>();
        foreach (var path in owned.Where(path => !SourcePaths.Comparer.Equals(path, Current) && (candidate == null || SourcePaths.Comparer.Equals(path, candidate))).ToArray())
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, true);
                owned.Remove(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                errors.Add(path + ": " + error.Message);
            }
        }
        return errors.ToArray();
    }
}
