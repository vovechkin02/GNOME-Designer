using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private readonly VmConsoleCanvas vmCanvas = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(35, 35, 35) };
    private readonly TextBox vmDetails = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly Label vmStatus = new() { Dock = DockStyle.Bottom, Height = 48, AutoEllipsis = true, Text = "No VM connected. Use an explicitly provisioned disposable Majoris guest." };
    private readonly System.Windows.Forms.Timer vmTimer = new() { Interval = 1500 };
    private readonly List<ToolStripItem> vmActions = [];
    private TabPage? vmPage;
    private VmPreviewClient? vmClient;
    private bool vmBusy;
    private bool vmLive = true;
    private bool vmModified;
    private bool vmConflict;
    private string? vmTarget;
    private byte[]? vmPng;
    private SourceDocument? vmDocument;
    private string vmUri = "qemu:///system";
    private string vmUuid = "";
    private bool vmClosing;

    /// <summary>Builds the native guest system appearance canvas and explicit scene actions.</summary>
    private void InitializeVmCanvas()
    {
        var split = Split(Orientation.Vertical, 480, 800, 550);
        split.Panel1.Controls.Add(vmCanvas);
        var inspector = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        inspector.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        inspector.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        inspector.Controls.Add(vmActorTree, 0, 0); inspector.Controls.Add(vmDetails, 0, 1);
        split.Panel2.Controls.Add(inspector);
        InitializeVmInteraction();
        var toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden, CanOverflow = true };
        void Add(string label, Func<Task> action, bool connected = true)
        {
            var button = new ToolStripButton(label);
            button.Click += async (_, _) => await RunVmActionAsync(action);
            toolbar.Items.Add(button);
            if (connected) vmActions.Add(button);
        }
        Add("Connect", ConnectVmAsync, false);
        Add("Status", async () => await VmCommandAsync("status"));
        Add("Bind CSS", () => { BindVmDocument(); return Task.CompletedTask; });
        Add("Edit style", () => { EditVmStyle(); return Task.CompletedTask; });
        Add("Apply CSS", ApplyVmCssAsync);
        Add("Validate CSS", ValidateVmCssAsync);
        Add("Inspect scene", InspectVmSceneAsync);
        Add("Edit selected actor", () => { EditVmActor(); return Task.CompletedTask; });
        Add("CSS + assets", ApplyVmAssetsAsync);
        Add("Checkpoints", ManageVmSnapshotsAsync);
        vmInteract.Click += (_, _) => ToggleVmInteraction();
        toolbar.Items.Add(vmInteract); vmActions.Add(vmInteract);
        Add("Login screen", async () => { if (ConfirmVm("Restart GDM in the disposable guest? This ends graphical user sessions and discards unsaved guest work.")) await VmCommandAsync("restart-gdm"); });
        Add("Lock screen", async () => { if (ConfirmVm("Lock the active graphical session in the disposable guest?")) await VmCommandAsync("lock"); });
        Add("Wake", async () => { if (ConfirmVm("Send Space to the VM console? It may activate a focused control.")) await VmCommandAsync("wake"); });
        Add("Restore", RestoreVmAsync);
        Add("Capture PNG", () => { SaveVmCapture(); return Task.CompletedTask; });
        Add("Disconnect", DisconnectVmAsync);
        var live = new ToolStripButton("Live capture") { Checked = true, CheckOnClick = true };
        live.CheckedChanged += (_, _) => vmLive = live.Checked;
        toolbar.Items.Add(live);
        Add("Refresh", CaptureVmAsync);
        vmPage = new TabPage("System Appearance");
        vmPage.Controls.Add(split);
        vmPage.Controls.Add(vmStatus);
        vmPage.Controls.Add(toolbar);
        views.TabPages.Add(vmPage);
        vmTimer.Tick += async (_, _) =>
        {
            if (vmLive && views.SelectedTab == vmPage && vmClient != null && !vmBusy && vmScene == null)
                await RunVmActionAsync(CaptureVmAsync, false);
        };
        UpdateVmActions();
    }

    private void ShowVmCanvas() => views.SelectedTab = vmPage;

    private void UpdateVmActions()
    {
        foreach (var action in vmActions) action.Enabled = vmClient != null && !vmBusy;
    }

    private async Task RunVmActionAsync(Func<Task> action, bool dialog = true)
    {
        if (vmBusy || vmClosing) return;
        vmBusy = true;
        UpdateVmActions();
        try { await action(); }
        catch (Exception error)
        {
            if (IsDisposed || vmClosing) return;
            vmStatus.Text = "VM preview: " + error.Message;
            Log(vmStatus.Text);
            // Stop repeated errors and never label a stale frame as live.
            vmTimer.Stop();
            vmInteract.Checked = false; vmCanvas.ForwardNavigation = false;
            if (dialog) MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { vmBusy = false; if (!IsDisposed && !vmClosing) UpdateVmActions(); }
    }

    private bool ConfirmVm(string text) => MessageBox.Show(this, text, "Disposable VM — " + vmUuid, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private async Task ConnectVmAsync()
    {
        if (vmClient != null) throw new InvalidOperationException("Disconnect the current VM before changing its connection.");
        using var dialog = new Form { Text = "Connect disposable Majoris VM", Width = 680, Height = 280, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog };
        var uri = new TextBox { Dock = DockStyle.Fill, Text = vmUri };
        var uuid = new TextBox { Dock = DockStyle.Fill, Text = vmUuid };
        var hint = new Label { Dock = DockStyle.Fill, Text = "Use a snapshot-backed, disposable Majoris guest with a preinstalled guest helper and QEMU guest agent. Libvirt may be local to WSL or on a trusted SSH-accessible host. The guest UUID must match its opt-in configuration. Never connect a production VM. Screenshots contain real guest content." };
        var accept = new Button { Text = "Connect", Dock = DockStyle.Fill, DialogResult = DialogResult.OK };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(12) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); table.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        table.Controls.Add(new Label { Text = "Libvirt URI" }, 0, 0); table.Controls.Add(uri, 1, 0);
        table.Controls.Add(new Label { Text = "Domain UUID" }, 0, 1); table.Controls.Add(uuid, 1, 1);
        table.Controls.Add(hint, 0, 2); table.SetColumnSpan(hint, 2); table.Controls.Add(accept, 1, 3);
        dialog.Controls.Add(table); dialog.AcceptButton = accept;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!Guid.TryParseExact(uuid.Text.Trim(), "D", out var id)) throw new InvalidOperationException("Enter the full libvirt domain UUID.");
        vmUuid = id.ToString("D"); vmUri = uri.Text.Trim();
        var client = new VmPreviewClient(distribution.Text.Trim(), vmUri, vmUuid);
        vmStatus.Text = "Checking guest identity and opt-in configuration…";
        var result = await client.RequestAsync("status");
        if (vmClosing) return;
        vmClient = client;
        ReadVmStatus(result);
        await CaptureVmAsync();
    }

    private void ReadVmStatus(JsonElement result)
    {
        vmAllowedAssets = result.TryGetProperty("assetMembers", out var assets) ? assets.EnumerateArray().Select(item => item.GetString() ?? "").ToArray() : [];
        vmCapabilities = result.TryGetProperty("capabilities", out var caps) ? caps.Clone() : default;
        vmModified = result.GetProperty("transaction").ValueKind != JsonValueKind.Null;
        vmTarget = result.GetProperty("target").GetString();
        vmConflict = result.GetProperty("conflict").GetBoolean();
        var expiry = vmModified ? DateTimeOffset.FromUnixTimeSeconds(result.GetProperty("transaction").GetProperty("expires").GetInt64()).ToLocalTime().ToString("g") : "none";
        vmDetails.Text = $"Domain: {vmUuid}\r\nTarget: {vmTarget}\r\nMode: {result.GetProperty("mode").GetString()}\r\nBound CSS: {vmDocument?.Path ?? "none"}\r\nRollback expiry: {expiry}\r\n\r\nGuest status (session hints, not visual classification):\r\n" + JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
        vmStatus.Text = vmConflict ? "Guest theme conflict — automatic restore refused; inspect the retained backup." : vmModified ? "Guest theme staged. Restart GDM or reload the guest Shell to see the changed resources." : "No active guest theme transaction; capture shows the actual VM console.";
    }

    private async Task VmCommandAsync(string command, string? css = null)
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        var result = await client.RequestAsync(command, css);
        if (vmClosing || vmClient != client) return;
        if (command != "wake") ReadVmStatus(result);
        await CaptureVmAsync();
    }

    private void BindVmDocument()
    {
        if (current == null || !current.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Open or create a CSS document, then return to System Appearance and select Bind CSS.");
        vmDocument = current;
        vmStatus.Text = "Bound source: " + current.Path + " — unsaved edits can be staged explicitly.";
    }

    private void EditVmStyle()
    {
        if (vmDocument == null) throw new InvalidOperationException("Bind a CSS document first.");
        var selectors = new Stylesheet(vmDocument).Rules.Select(rule => rule.Selector).Distinct().ToArray();
        EditShellStyleRule(vmDocument, selectors, "System appearance CSS", true);
        vmStatus.Text = "Source edited. Apply CSS to stage the unsaved revision in the guest.";
    }

    private async Task ApplyVmCssAsync()
    {
        var document = vmDocument ?? throw new InvalidOperationException("Bind a CSS document first.");
        if (vmConflict) throw new InvalidOperationException("Resolve the guest theme conflict before applying CSS.");
        if (!ConfirmVm($"Stage the unsaved CSS revision in {vmTarget}? A 15-minute rollback lease restores the original on disk, but running Shell processes may need reload. No host theme or source file is changed.")) return;
        // Mark uncertain as modified until the guest reports otherwise, including timeout cases.
        vmModified = true;
        await VmCommandAsync("apply", document.Text);
    }

    private async Task CaptureVmAsync()
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        var result = await client.RequestAsync("capture");
        if (vmClosing || vmClient != client) return;
        ClearVmScene();
        SetVmCapture(result);
        vmTimer.Start();
    }

    private void SetVmCapture(JsonElement result)
    {
        var png = Convert.FromBase64String(result.GetProperty("png").GetString() ?? "");
        using var stream = new MemoryStream(png);
        using var image = Image.FromStream(stream);
        var bitmap = new Bitmap(image);
        var previous = vmCanvas.Image;
        vmCanvas.Image = bitmap;
        previous?.Dispose();
        vmPng = png;
        vmCaptureTime = DateTimeOffset.UtcNow;
        vmStatus.Text = $"Native VM console — {bitmap.Width} × {bitmap.Height} — {DateTime.Now:T}" + (vmConflict ? " | Guest theme conflict; inspect Status." : vmModified ? " | Guest preview may be staged; check Status/Restore." : "");
    }

    private void SaveVmCapture()
    {
        if (vmPng == null) throw new InvalidOperationException("No VM capture available.");
        using var dialog = new SaveFileDialog { Filter = "PNG image|*.png", FileName = "majoris-system-appearance.png" };
        if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, vmPng);
    }

    private async Task RestoreVmAsync()
    {
        if (!ConfirmVm("Restore the original guest theme on disk? A GDM restart or fresh Shell session is required for the original appearance.")) return;
        await VmCommandAsync("restore");
    }

    private async Task DisconnectVmAsync()
    {
        if (vmClient == null) return;
        // Always ask the guest to restore; local transaction state may be stale.
        if (!ConfirmVm("Restore the original guest theme and disconnect? Running Shell processes may need a reload.")) return;
        var result = await vmClient.RequestAsync("restore");
        if (vmClosing) return;
        ReadVmStatus(result);
        ClearVmCanvas();
    }

    private void ClearVmCanvas()
    {
        vmTimer.Stop(); ClearVmScene(); vmInteract.Checked = false; vmCanvas.ForwardNavigation = false; vmAllowedAssets = []; vmCapabilities = default; vmClient = null; vmDocument = null; vmModified = false; vmConflict = false; vmTarget = null; vmPng = null;
        var image = vmCanvas.Image; vmCanvas.Image = null; image?.Dispose();
        vmDetails.Clear(); vmStatus.Text = "Disconnected. Reload the guest Shell after restoring its theme if necessary.";
    }

    private bool CanCloseVm()
    {
        if (vmBusy) { vmLive = false; vmTimer.Stop(); MessageBox.Show(this, "A VM operation is in progress. Automatic capture is paused; close after it completes."); return false; }
        if (vmClient != null && !ConfirmVm("Close without explicit guest restore? The guest timer restores expired changes on disk; a fresh Shell session may be required. Choose No to return and Disconnect first.")) return false;
        return true;
    }

    private void StopVmCanvas()
    {
        vmClosing = true;
        ClearVmCanvas();
        vmTimer.Dispose();
    }
}
