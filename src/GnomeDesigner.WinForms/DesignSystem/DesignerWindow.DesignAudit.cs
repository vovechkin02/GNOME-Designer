using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private void EditDesignRules()
    {
        using var window = new DesignPolicyWindow(designRules, projectProfile != null);
        if (window.ShowDialog(this) != DialogResult.OK) return;
        if (window.UseProject && projectProfile != null) projectProfile.DesignPolicy = window.Policy;
        else
        {
            settings.Rules = window.Policy;
            if (projectProfile != null) projectProfile.DesignPolicy = null;
        }
        settings.Save(); PersistProject(true);
        ValidateAll();
    }

    private DesignAuditScope CaptureDesignScope(bool repository, IEnumerable<SourceDocument>? documents = null)
    {
        var previousCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        try { return DesignAuditScope.Capture(rootFolder, documents ?? open, designRules, repository, settings.TokenVariants); }
        finally { Cursor = previousCursor; }
    }

    private void DisplayDesignFindings(IEnumerable<DesignFinding> findings, bool log = true)
    {
        var active = findings.Where(f => !f.Suppressed).ToArray();
        problems.Items.Clear();
        foreach (var finding in active)
            AddProblem($"[{finding.Severity}] {Path.GetFileName(finding.Path)} · {finding.Target}: {finding.Message}");
        if (active.Length > BoundedDiagnostics.ItemLimit) Log($"Problems shows the most recent {BoundedDiagnostics.ItemLimit} findings; use the audit report for the full result.");
        if (log) Log($"Design audit: {active.Count(f => f.Severity == DesignSeverity.Error)} errors, {active.Count(f => f.Severity == DesignSeverity.Warning)} warnings, {active.Count(f => f.Severity == DesignSeverity.Info)} informational findings.");
    }

    private void ValidateCurrentDesign()
    {
        if (current != null && DesignAuditScope.IsSource(current.Path)) DisplayDesignFindings(DesignAudit.Scan(current, designRules, rootFolder), false);
    }

    private void ValidateAll() => DisplayDesignFindings(CaptureDesignScope(false).Findings);
    private void ValidateProject() => DisplayDesignFindings(CaptureDesignScope(rootFolder != null).Findings);
    private void OpenDesignAudit() => ReviewDesignAudit(rootFolder != null);

    private void ReviewDesignAudit(bool repository, IEnumerable<SourceDocument>? subset = null)
    {
        var scope = CaptureDesignScope(repository, subset);
        DisplayDesignFindings(scope.Findings);
        using var window = new DesignAuditWindow(scope);
        if (window.ShowDialog(this) != DialogResult.OK) return;
        if (window.Navigate is { } finding)
        {
            var document = scope.Documents[finding.Path];
            if (document.Text != scope.Snapshots[finding.Path]) throw new InvalidOperationException("Source changed since the audit; scan again.");
            document.EnsureUnchangedOnDisk();
            if (!open.Contains(document)) AddDocument(document);
            else documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == document);
            if (finding.Offset >= 0) NavigateCssOffset(document, finding.Offset, finding.Length);
            return;
        }
        if (window.Changes.Length == 0) return;
        // All file/text checks run before edits. Existing drafts retain their original disk fingerprints.
        scope.Preflight(window.Changes);
        var previous = current;
        foreach (var change in window.Changes)
        {
            var doc = scope.Documents[change.Path];
            if (!open.Contains(doc)) AddDocument(doc);
        }
        scope.Preflight(window.Changes);
        ThemeTokenScope.Apply(window.Changes, scope.Documents);
        if (previous != null && open.Contains(previous)) documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == previous);
        PersistProject(true);
        DisplayDesignFindings(CaptureDesignScope(repository, subset).Findings);
        Log($"Staged {window.Changes.Length} corrected documents. Review and save explicitly; each document has its own undo step.");
    }

    private void InspectNativeDesign()
    {
        if (views.SelectedTab == shellPage && shellDocument != null && shellFrame != null && !shellPaused && shellFrame.Applied == shellFrame.Attempted && string.IsNullOrEmpty(shellFrame.Error) && DateTime.UtcNow - shellLastFrame < TimeSpan.FromSeconds(5))
        {
            var findings = DesignAudit.NativeShell(shellDocument.Path, shellFrame, designRules, rootFolder);
            DisplayDesignFindings(findings);
            ShowText("Native Shell design compliance (explicit dock actor allocations)", string.Join(Environment.NewLine, findings.Where(f => !f.Suppressed).Select(f => f.Target + ": " + f.Message).Prepend("Only recognized, visible dock actors are checked. No findings does not certify the complete Shell.")));
            return;
        }
        if (current == null || !IsUi(current.Path) || frame == null || frameRevision != revision || rendering || galleryType != null)
            throw new InvalidOperationException("Render the current GTK UI or an active Shell scene before inspecting native design compliance.");
        var result = DesignAudit.Native(current, frame, designRules, rootFolder, TextScale == 100);
        DisplayDesignFindings(result);
        ShowText("Native GTK design compliance", string.Join(Environment.NewLine, result.Where(f => !f.Suppressed).Select(f => f.Target + ": " + f.Message).Prepend("Current logical allocation and Pango evidence only; title/header geometry is skipped at nonstandard text scales. No findings does not certify the complete interface.")));
    }
}
