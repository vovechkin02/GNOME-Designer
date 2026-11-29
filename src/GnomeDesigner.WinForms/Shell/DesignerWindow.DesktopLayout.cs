using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    /// <summary>Choose an explicitly configured extension and edit its source-backed visual contract.</summary>
    private void OpenDesktopLayoutEditor()
    {
        if (shellExtensions.Count == 0)
            ConfigureShellExtensions();
        var candidates = shellExtensions.Where(path => File.Exists(Path.Combine(path, DesktopLayoutContract.FileName))).ToArray();
        if (candidates.Length == 0)
            throw new InvalidOperationException("No selected extension supplies majoris-desktop-layout.json. See docs/DESKTOP-LAYOUT.md for the integration contract.");
        using var chooser = new Form { Text = "Desktop layout source", Width = 760, Height = 300, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.AddRange(candidates.Cast<object>().ToArray());
        list.SelectedIndex = 0;
        var select = new Button { Dock = DockStyle.Bottom, Height = 36, Text = "Edit selected extension", DialogResult = DialogResult.OK };
        chooser.Controls.Add(list);
        chooser.Controls.Add(select);
        chooser.AcceptButton = select;
        if (chooser.ShowDialog(this) != DialogResult.OK || list.SelectedItem is not string folder)
            return;
        var uuid = DesktopLayoutContract.ExtensionUuid(folder);
        var path = Path.Combine(folder, DesktopLayoutContract.FileName);
        var source = open.FirstOrDefault(document => SourcePaths.Comparer.Equals(document.Path, path)) ?? SourceDocument.Open(path);
        if (source.IsDirty) throw new InvalidOperationException("Save or discard the open source draft before using the layout editor.");
        source.EnsureUnchangedOnDisk();
        using var editor = new DesktopLayoutWindow(source, folder, uuid, shellSession);
        editor.ShowDialog(this);
    }
}
