using System.Text.RegularExpressions;
using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    /// <summary>Review XML references and likely external consumers before renaming a Builder ID.</summary>
    private void RenameWidgetId()
    {
        if (current == null || ui == null || selection == null || multiSelection.Count > 1 || ui.FindKey(selection) is not { } node || node.Name != "object" || node.Attribute("id") is not { } id) throw new InvalidOperationException("Select a single object with an explicit Builder ID.");
        var document = current;
        var model = ui;
        var before = document.Text;
        var key = selection;
        using var dialog = new Form { Text = "Rename widget ID", Width = 780, Height = 490, StartPosition = FormStartPosition.CenterParent };
        var input = new TextBox { Text = id.Value, Dock = DockStyle.Top };
        var details = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
        var notice = new Label { Dock = DockStyle.Top, Height = 55, Text = "Only recognized XML-local Builder references will change. Vala/JavaScript, other UI files, CSS IDs and preview sample keys are not rewritten. Review all consumers before applying." };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42 };
        var review = new Button { Text = "Review", AutoSize = true };
        var apply = new Button { Text = "Apply reviewed rename", AutoSize = true, Enabled = false };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        WidgetRenamePlan? plan = null;
        bool? ObjectProperty(XElement owner, string property)
        {
            if (!catalog.TryGetValue(UiDocument.EffectiveType(owner), out var type)) return null;
            var field = type.Properties.FirstOrDefault(p => p.Name == property);
            if (field == null) return null;
            return IsAssignable(UiDocument.EffectiveType(node), field.Type);
        }
        input.TextChanged += (_, _) => { plan = null; apply.Enabled = false; details.Clear(); };
        review.Click += (_, _) =>
        {
            try
            {
                if (current != document || document.Text != before) throw new InvalidOperationException("Document changed; reopen the rename editor.");
                plan = model.PlanRename(key, input.Text.Trim(), ObjectProperty);
                List<string> lines =
                [
                    $"{plan.OldId} → {plan.NewId}", "", "Recognized XML references:", .. plan.References,
                    "", "Ambiguous text retained:", .. plan.Review, "", "Possible external references (review manually):"
                ];
                var pattern = new Regex(@"(?<![\w-])" + Regex.Escape(plan.OldId) + @"(?![\w-])", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
                var candidates = (projectResources?.Files ?? []).Concat(open.Select(d => d.Path)).Distinct(SourcePaths.Comparer).Where(p => !SourcePaths.Comparer.Equals(p, document.Path) && Path.GetExtension(p).ToLowerInvariant() is ".vala" or ".c" or ".h" or ".js" or ".ui" or ".glade" or ".css" or ".scss").ToArray();
                foreach (var path in candidates.Take(2000))
                {
                    try
                    {
                        var draft = open.FirstOrDefault(d => SourcePaths.Comparer.Equals(d.Path, path));
                        if (draft == null && (!File.Exists(path) || new FileInfo(path).Length > 2_000_000)) { lines.Add("Not scanned: " + path); continue; }
                        if (pattern.IsMatch(draft?.Text ?? File.ReadAllText(path))) lines.Add(path);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or RegexMatchTimeoutException) { lines.Add("Not scanned: " + path); }
                }
                if (candidates.Length > 2000) lines.Add("Additional files not scanned (limit 2000).");
                if (PreviewData(document).Values.ContainsKey(plan.OldId)) lines.Add("Design-time sample values use the old ID; update them manually (source undo/redo remains independent).");
                lines.Add("\nThis is a literal-reference scan, not proof that no external references exist.");
                lines.Add("\n--- Proposed XML ---\n" + plan.After);
                details.Text = string.Join(Environment.NewLine, lines); apply.Enabled = true;
            }
            catch (Exception error) { plan = null; apply.Enabled = false; details.Text = error.Message; }
        };
        apply.Click += (_, _) =>
        {
            try
            {
                if (plan == null || current != document || document.Text != before) throw new InvalidOperationException("Review the current source first.");
                if (MessageBox.Show(dialog, "Apply this XML-local rename? You are responsible for reviewing external and ambiguous references.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                model.ApplyRename(plan); dialog.DialogResult = DialogResult.OK;
            }
            catch (Exception error) { MessageBox.Show(dialog, error.Message, Text); }
        };
        buttons.Controls.AddRange([review, apply, cancel]); dialog.Controls.Add(details); dialog.Controls.Add(input); dialog.Controls.Add(notice); dialog.Controls.Add(buttons); dialog.CancelButton = cancel;
        dialog.ShowDialog(this);
    }
}
