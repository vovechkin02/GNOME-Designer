using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private string? shellActorPath;

    private void InspectShellActors()
    {
        if (shellActorPath == null || !File.Exists(shellActorPath))
        {
            using var file = new OpenFileDialog { Filter = "GNOME Shell actor snapshot|*.json" };
            if (file.ShowDialog(this) != DialogResult.OK) return;
            shellActorPath = file.FileName;
        }
        using var form = new Form { Text = "GNOME Shell actor inspection", Width = 900, Height = 650, StartPosition = FormStartPosition.CenterParent };
        var split = Split(Orientation.Vertical, 400, 880, 580);
        var tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
        var grid = new PropertyGrid { Dock = DockStyle.Fill };
        var refresh = new Button { Dock = DockStyle.Top, Text = "Refresh actor snapshot" };
        var add = new Button { Dock = DockStyle.Bottom, Text = "Add selected class rule to current stylesheet" };
        form.Controls.Add(split); form.Controls.Add(refresh); form.Controls.Add(add);
        split.Panel1.Controls.Add(tree); split.Panel2.Controls.Add(grid);
        TreeNode Read(JsonElement actor)
        {
            string Value(string property) => actor.TryGetProperty(property, out var value) ? value.ToString() : "";
            var node = new TreeNode(Value("type") + " " + Value("name") + " " + Value("classes")) { Tag = actor.Clone() };
            if (actor.TryGetProperty("children", out var children)) foreach (var child in children.EnumerateArray()) node.Nodes.Add(Read(child));
            return node;
        }
        void Refresh()
        {
            using var json = JsonDocument.Parse(File.ReadAllText(shellActorPath!));
            var root = Read(json.RootElement);
            tree.Nodes.Clear(); tree.Nodes.Add(root); root.Expand();
        }
        refresh.Click += (_, _) => Safe(Refresh);
        tree.AfterSelect += (_, _) =>
        {
            if (tree.SelectedNode?.Tag is not JsonElement actor) return;
            var model = new PropertyModel();
            foreach (var p in actor.EnumerateObject().Where(p => p.Name != "children"))
            {
                var value = p.Value.ToString(); model.Add(p.Name, "Native actor", "Read-only St / Clutter snapshot", () => value);
            }
            grid.SelectedObject = model;
        };
        add.Click += (_, _) => Safe(() =>
        {
            if (current == null || !current.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) || tree.SelectedNode?.Tag is not JsonElement actor) return;
            if (!actor.TryGetProperty("classes", out var classes)) return;
            var name = (classes.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (name == null || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^[\w-]+$")) return;
            new Stylesheet(current).AddRule("." + name);
            Log("Added Shell class rule to " + current.Path + "; save to reload in the isolated session.");
        });
        Refresh(); form.ShowDialog(this);
    }

    private void OpenReferenceCapture()
    {
        using var dialog = new OpenFileDialog { Filter = "Reference capture|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        using var image = Image.FromFile(dialog.FileName);
        asset.Image?.Dispose(); asset.Image = new Bitmap(image);
        assetInfo.Text = "External Majoris VM / GDM reference capture (not live): " + dialog.FileName;
        views.SelectedIndex = 2;
    }
}
