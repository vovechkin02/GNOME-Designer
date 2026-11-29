namespace GnomeDesigner.Core;

/// <summary>Facade for requests to an isolated GTK process running in Debian WSL.</summary>
public sealed class RendererClient : IAsyncDisposable
{
    private readonly JsonLineRendererSession session;

    public event Action<string>? Diagnostic;

    public RendererClient(string distribution, int toolkit, int scale = 1, bool highContrast = false)
    {
        if (scale is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(scale));
        session = new JsonLineRendererSession(() => new WslRendererConnection(distribution, toolkit, scale, highContrast,
            text => Diagnostic?.Invoke(text)));
    }

    /// <summary>Send one request and deserialize its response using the existing wire format.</summary>
    public Task<T> RequestAsync<T>(object request, CancellationToken cancellation = default) where T : class =>
        session.RequestAsync<T>(request, cancellation);

    /// <summary>Stop the owned renderer session.</summary>
    public ValueTask DisposeAsync() => session.DisposeAsync();
}
