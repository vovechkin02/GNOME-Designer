using System.Text.Json;

namespace GnomeDesigner.Core;

/// <summary>Owns request serialization, response framing and connection recovery.</summary>
internal sealed class JsonLineRendererSession(Func<IRendererConnection> connect) : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim gate = new(1, 1);
    private IRendererConnection? connection;
    private Exception? cleanupFailure;
    private readonly object lifecycle = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? shutdown;
    private int active;

    /// <summary>Serialize access and count admitted requests through their final cleanup.</summary>
    public async Task<T> RequestAsync<T>(object request, CancellationToken cancellation = default) where T : class
    {
        CancellationTokenSource requestLifetime;
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(shutdown != null, this);
            requestLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, lifetime.Token);
            active++;
        }
        try
        {
            await gate.WaitAsync(requestLifetime.Token).ConfigureAwait(false);
            try
            {
                requestLifetime.Token.ThrowIfCancellationRequested();
                if (cleanupFailure != null) throw new IOException("Previous renderer cleanup failed.", cleanupFailure);
                if (connection == null || connection.HasExited)
                {
                    Stop();
                    connection = connect();
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(requestLifetime.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                await connection.Input.WriteLineAsync(JsonSerializer.Serialize(request, Options).AsMemory(), timeout.Token).ConfigureAwait(false);
                await connection.Input.FlushAsync(timeout.Token).ConfigureAwait(false);
                var line = await connection.Output.ReadLineAsync(timeout.Token).ConfigureAwait(false) ??
                    throw new IOException("GTK renderer exited. Check WSL and renderer dependencies.");
                return Decode<T>(line);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or JsonException)
            {
                await Task.Run(Stop).ConfigureAwait(false);
                throw;
            }
            finally { gate.Release(); }
        }
        finally
        {
            requestLifetime.Dispose();
            lock (lifecycle)
            {
                if (--active == 0 && shutdown != null) drained.TrySetResult();
            }
        }
    }

    private static T Decode<T>(string line) where T : class
    {
        using var json = JsonDocument.Parse(line);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("Renderer response must be a JSON object.");
        if (root.TryGetProperty("error", out var error))
        {
            if (error.ValueKind != JsonValueKind.String)
                throw new JsonException("Invalid renderer error envelope.");
            throw new InvalidOperationException(error.GetString());
        }
        if (!root.TryGetProperty("result", out var result))
            throw new JsonException("Missing renderer result envelope.");
        return result.Deserialize<T>(Options) ?? throw new IOException("Empty renderer response.");
    }

    private void Stop()
    {
        var previous = connection;
        connection = null;
        if (previous == null) return;
        try { previous.Dispose(); }
        catch (Exception error)
        {
            cleanupFailure = error;
            throw;
        }
    }

    /// <summary>Cancel all admitted requests, await their cleanup, then dispose transport and synchronization primitives.</summary>
    public ValueTask DisposeAsync()
    {
        lock (lifecycle)
        {
            if (shutdown == null)
            {
                // The worker takes the same lock before proceeding, so shutdown is published before cancellation.
                shutdown = Task.Run(ShutdownAsync);
                if (active == 0) drained.TrySetResult();
            }
            return new ValueTask(shutdown);
        }
    }

    private async Task ShutdownAsync()
    {
        lock (lifecycle) { }
        lifetime.Cancel();
        await drained.Task.ConfigureAwait(false);
        try
        {
            Stop();
            if (cleanupFailure != null) throw new IOException("Renderer cleanup failed.", cleanupFailure);
        }
        finally
        {
            lifetime.Dispose();
            gate.Dispose();
        }
    }
}
