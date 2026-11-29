using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private int previewConsumers;
    private readonly HashSet<SourceDocument> historyWarnings = new();
    private bool projectSwitching;
    private bool resourceMaintenance;
    private bool shutdownComplete;
    private readonly List<Task> shellShutdowns = new();
    private string? rendererResourceGeneration;
    private bool resourceCleanupBlocked;

    /// <summary>Keep project files alive while an auxiliary preview or dialog owns a snapshot.</summary>
    private IDisposable PreviewConsumer()
    {
        if (projectClosing || projectSwitching || resourceMaintenance)
            throw new InvalidOperationException("The workspace is changing; retry after it finishes.");
        previewConsumers++;
        return new ConsumerLease(this);
    }

    private sealed class ConsumerLease(DesignerWindow owner) : IDisposable
    {
        private bool released;
        public void Dispose()
        {
            if (released) return;
            released = true;
            owner.previewConsumers--;
        }
    }

    private async Task StopRendererAsync()
    {
        var previous = renderer;
        renderer = null;
        rendererIdentity = null;
        rendererResourceGeneration = null;
        if (previous == null) return;
        previous.Diagnostic -= Log;
        try { await previous.DisposeAsync(); }
        catch { resourceCleanupBlocked = true; throw; }
    }

    private async Task ReleaseShellAsync(ShellPreviewSession session)
    {
        try { await session.DisposeAsync(); }
        catch (Exception error) { Log("Shell shutdown: " + error.Message); }
    }

    private async Task AwaitShellShutdownsAsync()
    {
        await Task.WhenAll(shellShutdowns.ToArray());
        shellShutdowns.Clear();
    }

    /// <summary>Collect retired resource generations only after every relevant consumer is idle.</summary>
    private async Task CollectRetiredResourcesAsync()
    {
        if (projectClosing || projectSwitching || resourceMaintenance || resourceCleanupBlocked || compilingResources || rendering || previewConsumers != 0 || !Enabled || Application.OpenForms.Cast<Form>().Any(form => form != this && form.Modal) || resourceGenerations is not { HasRetired: true } cache) return;
        resourceMaintenance = true;
        Enabled = false;
        var restart = renderer != null && !SourcePaths.Comparer.Equals(rendererResourceGeneration, cache.Current);
        try
        {
            if (restart) await StopRendererAsync();
            foreach (var error in cache.Collect()) Log("Resource cleanup will retry: " + error);
        }
        catch (Exception error) { Log("Resource cleanup deferred: " + error.Message); }
        finally
        {
            resourceMaintenance = false;
            Enabled = true;
            if (restart || renderPending) { renderPending = false; ScheduleRender(); }
        }
    }

    private void AddProblem(string message)
    {
        if (IsDisposed || projectClosing) return;
        while (problems.Items.Count >= BoundedDiagnostics.ItemLimit) problems.Items.RemoveAt(0);
        problems.Items.Add(BoundedDiagnostics.LimitMessage(message));
    }
}
