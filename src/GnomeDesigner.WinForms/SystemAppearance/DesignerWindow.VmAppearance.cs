using System.Text;
using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private readonly TreeView vmActorTree = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly ToolStripButton vmInteract = new("Interact") { CheckOnClick = false };
    private VmScene? vmScene;
    private ShellActor? vmActor;
    private DateTimeOffset vmCaptureTime;
    private string[] vmAllowedAssets = [];
    private JsonElement vmCapabilities;

    private bool VmCapability(string key) => vmCapabilities.ValueKind == JsonValueKind.Object && vmCapabilities.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
    private VmViewport VmFit() => vmCanvas.Image is { } image ? VmViewport.Fit(vmCanvas.ClientSize.Width, vmCanvas.ClientSize.Height, image.Width, image.Height) : default;

    /// <summary>Bind inspection overlays and explicit console interaction to the existing canvas.</summary>
    private void InitializeVmInteraction()
    {
        vmActorTree.AfterSelect += (_, e) =>
        {
            vmActor = e.Node?.Tag as ShellActor;
            if (vmActor is { } actor)
                vmDetails.Text = $"{vmScene?.Mode} — sampled geometry (read-only)\r\n{actor.Type}\r\nName: {actor.Name}\r\nClasses: {actor.Classes}\r\nPseudo: {actor.Pseudo}\r\nBounds: {actor.X:0.##}, {actor.Y:0.##}, {actor.Width:0.##} × {actor.Height:0.##}\r\nForeground: {actor.Foreground}\r\nBackground: {actor.Background}\r\n\r\nSelectors: {string.Join(", ", actor.Selectors())}\r\nActor sample and console capture are not atomic; select a matching actor from the tree if needed.";
            vmCanvas.Invalidate();
        };
        vmCanvas.Paint += (_, e) =>
        {
            if (vmActor is not { } actor || vmScene == null) return;
            var fit = VmFit();
            var sx = fit.Width / vmScene.Width; var sy = fit.Height / vmScene.Height;
            using var pen = new Pen(Color.FromArgb(99, 102, 241), 2) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            e.Graphics.DrawRectangle(pen, (float)(fit.X + actor.X * sx), (float)(fit.Y + actor.Y * sy), (float)(actor.Width * sx), (float)(actor.Height * sy));
        };
        vmCanvas.MouseDown += async (_, e) =>
        {
            vmCanvas.Focus();
            if (vmBusy) return;
            if (vmInteract.Checked)
            {
                if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
                if (VmFit().Absolute(e.X, e.Y) is { } point)
                    await RunVmActionAsync(() => SendVmInputAsync(new { kind = "click", x = point.X, y = point.Y, button = e.Button == MouseButtons.Left ? "left" : "right" }));
            }
            else if (vmScene != null && VmFit().Point(e.X, e.Y) is { } position && vmScene.Hit(position.X, position.Y) is { } actor)
            {
                var node = vmActorTree.Nodes.Find(actor.Key, true).FirstOrDefault();
                if (node != null) { vmActorTree.SelectedNode = node; node.EnsureVisible(); }
            }
        };
        vmCanvas.MouseWheel += async (_, e) =>
        {
            if (vmInteract.Checked && !vmBusy && e.Delta != 0 && VmFit().Absolute(e.X, e.Y) is { } point)
                await RunVmActionAsync(() => SendVmInputAsync(new { kind = "scroll", x = point.X, y = point.Y, button = e.Delta > 0 ? "wheel-up" : "wheel-down" }));
        };
        vmCanvas.KeyDown += async (_, e) =>
        {
            if (!vmInteract.Checked || e.Control || e.Alt) return;
            var key = e.KeyCode switch
            {
                Keys.Tab => "KEY_TAB", Keys.Enter => "KEY_ENTER", Keys.Escape => "KEY_ESC", Keys.Space => "KEY_SPACE",
                Keys.Back => "KEY_BACKSPACE", Keys.Up => "KEY_UP", Keys.Down => "KEY_DOWN", Keys.Left => "KEY_LEFT", Keys.Right => "KEY_RIGHT",
                Keys.Home => "KEY_HOME", Keys.End => "KEY_END", Keys.PageUp => "KEY_PAGEUP", Keys.PageDown => "KEY_PAGEDOWN", Keys.Delete => "KEY_DELETE", _ => null
            };
            e.SuppressKeyPress = true;
            if (!vmBusy && key != null) await RunVmActionAsync(() => SendVmInputAsync(new { kind = "key", key, shift = e.Shift }));
        };
    }

    private void ToggleVmInteraction()
    {
        if (vmInteract.Checked) { vmInteract.Checked = false; vmCanvas.ForwardNavigation = false; return; }
        if (vmBusy || !VmCapability("allowInput")) { MessageBox.Show(this, "Guest console input is not enabled in the guest configuration. Refresh Status after configuring it."); return; }
        if (!ConfirmVm("Enable manual clicks, scrolling and navigation keys on the disposable guest? Use the hypervisor console for credentials. No text entry is forwarded.")) return;
        ClearVmScene(); vmInteract.Checked = true; vmCanvas.ForwardNavigation = true; vmCanvas.Focus();
        vmTimer.Start();
    }

    private async Task SendVmInputAsync(object value)
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        if (!vmInteract.Checked || DateTimeOffset.UtcNow - vmCaptureTime > TimeSpan.FromSeconds(8))
            throw new InvalidOperationException("Refresh the guest console before sending input.");
        await client.RequestAsync("input", value: value);
        if (!vmClosing && vmClient == client) await CaptureVmAsync();
    }

    private void ClearVmScene()
    {
        if (vmScene != null && vmDetails.Text.StartsWith(vmScene.Mode + " — sampled geometry", StringComparison.Ordinal))
            vmDetails.Text = "No frozen actor selection. Use Inspect scene to sample again or Status for guest information.";
        vmScene = null; vmActor = null; vmActorTree.Nodes.Clear(); vmCanvas.Invalidate();
    }

    private async Task InspectVmSceneAsync()
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        vmInteract.Checked = false; vmCanvas.ForwardNavigation = false;
        ClearVmScene();
        var result = await client.RequestAsync("inspect");
        if (vmClosing || vmClient != client) return;
        var scene = VmScene.Parse(result.GetProperty("scene"));
        ClearVmScene(); SetVmCapture(result);
        if (vmCanvas.Image?.Width != scene.Width || vmCanvas.Image?.Height != scene.Height) throw new InvalidOperationException("Scene dimensions do not match the console.");
        vmScene = scene;
        TreeNode Node(ShellActor actor)
        {
            var title = actor.Type + (actor.Name.Length > 0 ? " #" + actor.Name : "") + (actor.Classes.Length > 0 ? " ." + actor.Classes.Replace(' ', '.') : "");
            var node = new TreeNode(title) { Name = actor.Key, Tag = actor };
            node.Nodes.AddRange(actor.Children.Select(Node).ToArray()); return node;
        }
        var root = Node(scene.Root); vmActorTree.Nodes.Add(root); root.Expand(); vmActorTree.SelectedNode = root;
        vmStatus.Text = $"{scene.Mode} actor sample — frozen console; bounds are approximate (separate capture). Refresh or Interact to resume live capture.";
    }

    private void EditVmActor()
    {
        var document = vmDocument ?? throw new InvalidOperationException("Bind a CSS document first.");
        var selectors = vmActor?.Selectors() ?? [];
        if (selectors.Length == 0) throw new InvalidOperationException("Select a styled native actor or its ancestor first.");
        EditShellStyleRule(document, selectors, "System appearance actor styling", false);
        vmStatus.Text = "Source edited. Apply CSS or CSS + assets explicitly to stage the revision.";
    }

    private async Task ValidateVmCssAsync()
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        var document = vmDocument ?? throw new InvalidOperationException("Bind a CSS document first.");
        var result = await client.RequestAsync("validate", document.Text);
        if (vmClosing || vmClient != client) return;
        ReadVmStatus(result);
        var validation = result.GetProperty("validation");
        vmStatus.Text = $"Structural and resource preflight passed ({validation.GetProperty("bytes").GetInt64():N0} bytes). Native St grammar and appearance still require a guest restart and inspection.";
    }

    private async Task ApplyVmAssetsAsync()
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        var document = vmDocument ?? throw new InvalidOperationException("Bind a CSS document first.");
        if (vmConflict || vmAllowedAssets.Length == 0) throw new InvalidOperationException("Resolve any theme conflict and configure exact assetMembers in the guest first.");
        var css = document.Text;
        var paths = VmAssetReferences.Find(css).ToHashSet(StringComparer.Ordinal);
        using var dialog = new Form { Text = "Stage CSS and approved resource assets", Width = 850, Height = 520, StartPosition = FormStartPosition.CenterParent };
        var table = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false };
        table.Columns.Add(new DataGridViewCheckBoxColumn { Name = "include", HeaderText = "Include", FillWeight = 12 });
        table.Columns.Add(new DataGridViewTextBoxColumn { Name = "member", HeaderText = "Approved guest resource path", ReadOnly = true });
        table.Columns.Add(new DataGridViewTextBoxColumn { Name = "file", HeaderText = "Local source file", ReadOnly = true });
        table.Columns.Add(new DataGridViewButtonColumn { Name = "browse", HeaderText = "", Text = "Browse…", UseColumnTextForButtonValue = true, FillWeight = 18 });
        foreach (var member in vmAllowedAssets)
        {
            var matches = projectResources?.Entries.Where(entry => entry.Uri == member && entry.File != null).Select(entry => entry.File!).Distinct(SourcePaths.Comparer).ToArray() ?? [];
            var file = matches.Length == 1 ? matches[0] : "";
            table.Rows.Add(paths.Contains(member) && file.Length > 0, member, file);
        }
        table.CellContentClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 3) return;
            using var picker = new OpenFileDialog { Filter = "Theme images|*.svg;*.png;*.jpg;*.jpeg;*.webp", CheckFileExists = true };
            if (picker.ShowDialog(dialog) == DialogResult.OK) { table.Rows[e.RowIndex].Cells[2].Value = picker.FileName; table.Rows[e.RowIndex].Cells[0].Value = true; }
        };
        var apply = new Button { Text = "Review and stage", Dock = DockStyle.Bottom, Height = 34, DialogResult = DialogResult.OK };
        var hint = new Label { Dock = DockStyle.Top, Height = 55, Text = "Only exact guest-approved image members are transferable. Unique project resource matches referenced by explicit resource:// CSS URLs are suggested. Review every selected path; other asset references must already exist. CSS and assets share one rollback transaction." };
        dialog.Controls.Add(table); dialog.Controls.Add(apply); dialog.Controls.Add(hint); dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        table.EndEdit();
        if (document.Text != css) throw new InvalidOperationException("Bound CSS changed; reopen asset selection.");
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        long total = 0;
        foreach (DataGridViewRow row in table.Rows)
        {
            if (row.Cells[0].Value is not true) continue;
            var file = Convert.ToString(row.Cells[2].Value) ?? "";
            var info = new FileInfo(file);
            if (!info.Exists || info.Length <= 0 || info.Length > 8 * 1024 * 1024 - total) throw new InvalidOperationException("Missing or oversized asset: " + file);
            var bytes = File.ReadAllBytes(file); total += bytes.Length;
            if (total > 8 * 1024 * 1024 || assets.Count >= 32) throw new InvalidOperationException("Choose at most 32 assets totaling 8 MiB.");
            assets.Add((string)row.Cells[1].Value!, Convert.ToBase64String(bytes));
        }
        var cssBytes = Encoding.UTF8.GetBytes(css);
        if (assets.Count == 0 || cssBytes.Length > 4 * 1024 * 1024 || cssBytes.Length == 0) throw new InvalidOperationException("Select assets and nonempty CSS within the configured limits.");
        if (!ConfirmVm($"Stage CSS and {assets.Count} image resources ({total:N0} bytes) in {vmTarget}? Restore or lease expiry restores the whole original bundle.")) return;
        var package = JsonSerializer.SerializeToUtf8Bytes(new { css = Convert.ToBase64String(cssBytes), assets });
        vmModified = true;
        var result = await client.RequestAsync("apply-assets", package: package);
        if (!vmClosing && vmClient == client) { ReadVmStatus(result); await CaptureVmAsync(); }
    }

    private async Task ManageVmSnapshotsAsync()
    {
        var client = vmClient ?? throw new InvalidOperationException("Connect a VM first.");
        var result = await client.RequestAsync("snapshot-list");
        if (vmClosing || vmClient != client) return;
        using var dialog = new Form { Text = "Disposable VM checkpoints", Width = 720, Height = 430, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        foreach (var snapshot in result.GetProperty("snapshots").EnumerateArray()) list.Items.Add(snapshot.GetProperty("name").GetString() ?? "");
        var commands = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42 };
        string? operation = null;
        void Add(string label, string action)
        {
            var button = new Button { Text = label, AutoSize = true };
            button.Click += (_, _) => { if (action != "snapshot-create" && list.SelectedItem == null) return; operation = action; dialog.DialogResult = DialogResult.OK; };
            commands.Controls.Add(button);
        }
        Add("Create clean checkpoint", "snapshot-create"); Add("Revert selected", "snapshot-revert"); Add("Delete selected leaf", "snapshot-delete");
        dialog.Controls.Add(list); dialog.Controls.Add(commands);
        dialog.Controls.Add(new Label { Dock = DockStyle.Top, Height = 55, Text = "Only designer-created compatible full VM checkpoints are shown. Restore the guest theme before any modification. Reverting discards later guest disk and memory state; source files on Windows are unaffected." });
        if (dialog.ShowDialog(this) != DialogResult.OK || operation == null) return;
        var name = operation == "snapshot-create" ? null : list.SelectedItem as string;
        if (!ConfirmVm($"{operation} {name ?? "a new clean checkpoint"}? This acts on the disposable VM, not the source repository. Do not interrupt the hypervisor operation.")) return;
        ClearVmScene(); vmInteract.Checked = false; vmCanvas.ForwardNavigation = false;
        await client.RequestAsync(operation, value: name);
        if (vmClosing || vmClient != client) return;
        // Reversion can restart the guest agent; ask for fresh identity before displaying another frame.
        ReadVmStatus(await client.RequestAsync("status"));
        await CaptureVmAsync();
    }
}
