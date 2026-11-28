# Verification checklist — 0.2.0

## Verified in source packaging environment

See `STATIC-CHECKS.txt` for the actual checks. Python, shell, JavaScript module, project/XML and JSON syntax checks passed, along with solution project-reference checks. The container does not have .NET 11 or PyGObject, so neither the C# build nor native GTK tests could run. No Windows or GNOME Shell session was available.

## Windows and WSL acceptance

1. Run `powershell -ExecutionPolicy Bypass -File tools/build.ps1`. Confirm all 14 core tests pass and the solution builds without errors.
2. In Debian 13 WSL run `bash tools/install-renderers.sh` and `/usr/bin/python3 tests/test_renderer.py`. Confirm GTK3 and GTK4 capture, widget parent metadata, adapter substitution, disabled state and input.
3. Launch the app; open the sample gallery; connect GTK4. Float each panel group, close/reopen to dock, restart and verify persisted split sizes and floating bounds. Toggle split view.
4. Open an actual Majoris XML UI. Ctrl-click siblings, change a common margin, undo, wrap consecutive GtkBox children, drag a toolbox widget between siblings, and inspect the saved XML for preserved signals and resources. Test GtkPaned and GtkCenterBox in GTK4 and GtkPaned in GTK3.
5. Load a theme CSS; choose a rule, add a catalog property, use the color/font dialog, inspect candidate styles, and find token references. Verify native parsing diagnostics and compare preview with the GTK inspector. Save and compile an SCSS fixture. Test conservative numeric correction and undo.
6. Select GtkButton, GtkDropDown and GtkListView in the toolbox and use the state matrix and RTL. Compare toolkit/scheme variants using a widget available in both versions for toolkit comparison. Register a trusted compiled GResource and test a resource-backed image. Load `samples/design-adapters.json` using matching sample class names; confirm a substitution warning and preservation of original source.
7. Open an SVG, edit basic fill/stroke or geometry and verify the librsvg preview. Save a preview baseline, compare unchanged and changed frames, and review the accessibility warnings.
8. In a compatible nested GNOME Shell 48 environment, save a Shell stylesheet and launch the isolated session. Inspect the actor tree, add a rule from an actor class, save, and confirm live reload. Test GDM reference image viewing separately; no live GDM preview is implemented.
9. Run `tools/publish.ps1` and optionally compile `packaging/GNOME-Designer.iss` with Inno Setup 6. Test installation on a clean Windows 11 machine; WSL/Debian dependencies remain a prerequisite.

Record Windows build output, native test results, target toolkit versions and observed rendering discrepancies. Do not mark features runtime-qualified based only on static checks.
