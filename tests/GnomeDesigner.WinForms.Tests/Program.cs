using GnomeDesigner.Core;
using GnomeDesigner.WinForms;

namespace GnomeDesigner.WinForms.Tests;

/// <summary>Exercises live control ownership in a Windows desktop session without a GTK worker.</summary>
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            WorkspaceLifetime();
            Console.WriteLine("PASS WorkspaceLifetime");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void WorkspaceLifetime()
    {
        using var owner = new Form { Width = 1200, Height = 800, StartPosition = FormStartPosition.CenterScreen };
        var document = new TextBox { Text = "Unsaved document", Multiline = true };
        var panels = new WorkspacePanels(owner, document);
        var controls = DockLayout.ToolNames.ToDictionary(name => name, name => new TextBox { Text = name + " live state", Multiline = true });
        foreach (var (name, control) in controls) panels.Register(name, control);
        owner.Controls.Add(panels.Host);
        owner.Show();
        try
        {
            var initial = DockLayout.Default().Float(["Properties"], new(-100000, -100000, 450, 400))
                .Park("Toolbox", DockEdge.Left, false).Park("Tokens", DockEdge.Bottom, true);
            initial = initial.Move(["Outline"], initial.GroupFor("Properties")!.Id, DockPlacement.Bottom);
            panels.Initialize(new WorkspaceSettings { Docking = initial });
            Application.DoEvents();
            var snapshot = panels.Snapshot();
            Require(snapshot.IsValid() && snapshot.Floating.Single().Root.IsSplit, "Restored floating split tree invalid.");
            Require(controls["Properties"].FindForm() != owner && controls["Outline"].FindForm() == controls["Properties"].FindForm(), "Floating tool ownership wrong.");
            Require(controls["Toolbox"].Parent == null && controls["Tokens"].Parent == null, "Parked tools attached prematurely.");
            Require(Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(controls["Properties"].FindForm()!.Bounds)), "Off-screen floating window was not recovered.");
            panels.ShowPanel("Toolbox");
            Application.DoEvents();
            Require(controls["Toolbox"].Parent != null && controls["Toolbox"].FindForm() == owner, "Auto-hide flyout did not reuse the tool.");
            panels.ShowPanel("Tokens");
            Application.DoEvents();
            Require(controls["Tokens"].Parent != null && panels.Snapshot().IsInMain("Tokens"), "Hidden tool could not be recovered.");
            var floating = controls["Properties"].FindForm()!;
            floating.Close();
            Application.DoEvents();
            Require(panels.Snapshot().Floating.Length == 0 && controls["Properties"].FindForm() == owner, "Floating close did not return tools.");
            panels.RestoreDocked();
            Application.DoEvents();
            Require(panels.Snapshot().Parked.Length == 0 && controls.Values.All(control => control.FindForm() == owner && !control.IsDisposed), "Restore-all lost a live control.");
            panels.Reset();
            Application.DoEvents();
            Require(panels.Snapshot().IsValid() && document.FindForm() == owner && document.Text == "Unsaved document", "Reset changed or disposed document.");
            foreach (var (name, control) in controls) Require(control.Text == name + " live state", "Tool state was lost: " + name);
        }
        finally
        {
            panels.Shutdown();
            owner.Close();
        }
        Require(controls.Values.All(control => control.IsDisposed), "Shutdown leaked live tool controls.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
