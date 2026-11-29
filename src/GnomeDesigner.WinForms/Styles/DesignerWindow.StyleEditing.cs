using System.Xml.Linq;
using GnomeDesigner.Core;

namespace GnomeDesigner.WinForms;

internal sealed partial class DesignerWindow
{
    private void AddClassRule()
    {
        if (ui == null || selection == null || ui.FindKey(selection) is not { } node) return;
        var name = Ask("CSS class", "custom-class");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_-]*$")) throw new ArgumentException("Invalid CSS class name.");
        var owner = current ?? throw new InvalidOperationException("Select a UI document first.");
        var key = selection;
        var ownerText = owner.Text;
        var kind = toolkit.SelectedIndex == 1 ? 3 : 4;
        var destinations = open.Where(d => Path.GetExtension(d.Path).Equals(".css", StringComparison.OrdinalIgnoreCase) && !IsShellStylesheet(d.Path) && (ThemeAssignment(d.Path) is not { } assignment || ThemeProject.Matches(assignment.Engine, kind))).Select(d => d.Path)
            .Concat((ActiveTheme?.Sheets ?? []).Where(s => ThemeProject.Matches(s.Engine, kind) && Path.GetExtension(s.Path).Equals(".css", StringComparison.OrdinalIgnoreCase)).Select(s => ProjectResources.LocalPath(rootFolder!, s.Path)))
            .Concat(styles.Where(p => !IsShellStylesheet(p) && (ThemeAssignment(p) is not { } assignment || ThemeProject.Matches(assignment.Engine, kind))))
            .Distinct(SourcePaths.Comparer).ToArray();
        using var dialog = new Form { Text = "CSS rule destination", Width = 690, Height = 400, StartPosition = FormStartPosition.CenterParent };
        var list = new ListBox { Dock = DockStyle.Fill };
        list.Items.Add("(Class only — do not create a rule)"); list.Items.AddRange(destinations); list.SelectedIndex = 0;
        var apply = new Button { Text = "Apply", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(list); dialog.Controls.Add(apply); dialog.AcceptButton = apply;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (current != owner || owner.Text != ownerText || selection != key || ui?.FindKey(key!) is not { } selected) throw new InvalidOperationException("UI selection changed.");
        owner.EnsureUnchangedOnDisk();
        SourceDocument? target = null;
        string? result = null;
        if (list.SelectedIndex > 0)
        {
            var path = destinations[list.SelectedIndex - 1];
            target = open.FirstOrDefault(d => SourcePaths.Comparer.Equals(d.Path, path)) ?? SourceDocument.Open(path);
            target.EnsureUnchangedOnDisk();
            var staged = new SourceDocument(target.Path, target.Text);
            var parsed = new Stylesheet(staged);
            if (!parsed.Rules.Any(r => r.Selector == "." + name)) parsed.AddRule("." + name);
            result = staged.Text;
        }
        ui.SetClasses(selected, string.Join(" ", UiDocument.Classes(selected).Append(name)));
        if (target != null && result != null)
        {
            if (!open.Contains(target)) AddDocument(target);
            target.Change(result);
            documents.SelectedTab = documents.TabPages.Cast<TabPage>().First(p => p.Tag == owner);
        }

    }
    private void LoadStyles()
    {
        using var dialog = new OpenFileDialog { Filter = "GTK CSS|*.css", Multiselect = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (var path in dialog.FileNames) if (!styles.Contains(path)) styles.Add(path);
        ScheduleRender();
    }
    private void ShowRule(Stylesheet? parsed = null)
    {
        if (current == null || !IsCss(current.Path) || selectedRule < 0) return;
        var css = parsed ?? new Stylesheet(current);
        if (selectedRule >= css.Rules.Count) return;
        var rule = css.Rules[selectedRule];
        var target = current; var snapshot = target.Text;
        var model = new PropertyModel();
        model.Add("Selector", "Identity", "CSS selector", () => rule.Selector);
        var index = 0;
        foreach (var declaration in rule.Declarations)
        {
            var name = declaration.Name;
            var display = rule.Declarations.Count(d => d.Name == name) > 1 ? $"{name} ({++index})" : name;
            model.Add(display, VisualCatalog.For(CurrentCssEngine).FirstOrDefault(p => p.Name == name)?.Category ?? Category(name), "Source CSS declaration; native parser validates the installed toolkit.", () => declaration.Value, value =>
            {
                if (current != target || target.Text != snapshot) throw new InvalidOperationException("Stylesheet changed during editing.");
                target.EnsureUnchangedOnDisk(); css.Set(declaration, value);
            }, VisualCatalog.Choices(name), editor: CssEditor(name, declaration.Value));
        }
        properties.SelectedObject = model;
    }
    private void ShowToken()
    {
        if (current == null || !IsCss(current.Path) || tokens.SelectedIndex < 0) return;
        var css = new Stylesheet(current);
        var token = css.Tokens[tokens.SelectedIndex];
        var model = new PropertyModel();
        model.Add("Name", "Token", "Named CSS color or custom property", () => token.Name);
        model.Add("Value", "Token", "CSS token value", () => token.Value, value => css.Set(token, value));
        properties.SelectedObject = model;
    }
    private void AddRule()
    {
        if (current == null || !IsCss(current.Path)) return;
        var value = Ask("CSS selector", "button.suggested-action");
        if (value != null) new Stylesheet(current).AddRule(value);
    }
    private void AddDeclaration()
    {
        if (current == null || !IsCss(current.Path) || selectedRule < 0) return;
        var target = current; var snapshot = target.Text;
        var css = new Stylesheet(target);
        if (selectedRule >= css.Rules.Count) return;
        var rule = css.Rules[selectedRule];
        var name = PickCssProperty();
        if (name == null) return;
        var initial = VisualCssValue.DefaultValue(name);
        var value = VisualCssValue.Parse(name, initial) != null
            ? CssStructuredEditor.TryEdit(name, initial, CurrentCssEngine == CssEngine.Shell || Path.GetExtension(target.Path).Equals(".scss", StringComparison.OrdinalIgnoreCase) ? null : v => RenderStyleSampleAsync($"#designer-value-sample {{ {name}: {v}; }}"), this)
            : Ask("CSS value", initial);
        if (value == null) return;
        if (target != current || target.Text != snapshot) throw new InvalidOperationException("Stylesheet changed during editing.");
        target.EnsureUnchangedOnDisk(); css.AddDeclaration(rule, name, value);
    }
    private void EditColor()
    {
        if (current == null || !IsCss(current.Path)) return;
        var css = new Stylesheet(current);
        var token = tokens.SelectedIndex >= 0 ? css.Tokens[tokens.SelectedIndex] : null;
        var declaration = token == null && selectedRule >= 0 ? css.Rules[selectedRule].Declarations.FirstOrDefault(d => d.Name == properties.SelectedGridItem?.Label) : null;
        if (token == null && declaration == null) return;
        using var dialog = new ColorDialog { FullOpen = true };
        try { dialog.Color = ColorTranslator.FromHtml(token?.Value ?? declaration!.Value); } catch (Exception) { }
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var value = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        if (token != null) css.Set(token, value); else css.Set(declaration!, value);
    }
    private string? Ask(string title, string value)
    {
        using var dialog = new Form { Text = title, Width = 480, Height = 150, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
        var box = new TextBox { Dock = DockStyle.Top, Text = value };
        var button = new Button { Text = "OK", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(box); dialog.Controls.Add(button); dialog.AcceptButton = button;
        return dialog.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }
}
