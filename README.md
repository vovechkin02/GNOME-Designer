# GNOME-Designer 0.2.0

Visual-only GTK and GNOME theme design environment for Windows 11. C#, WinForms and **.NET 11** (`net11.0-windows`), with separate native GTK3/GTK4/libadwaita preview workers in Debian WSL. Open `GNOME-Designer.slnx`.

## Getting started

1. Install a .NET 11 SDK and a Visual Studio version supporting .NET 11 and WinForms, with the .NET desktop development workload.
2. Install WSL 2 and Debian 13. In Debian, run `bash tools/install-renderers.sh` from the repository.
3. On Windows run `powershell -ExecutionPolicy Bypass -File tools/build.ps1`, then `dotnet run --project src/GnomeDesigner.WinForms`.
4. Choose your WSL distribution (default `Debian`), toolkit, and **Connect**. Open `samples/widget-gallery.ui` with GTK4; load `samples/majoris-example.css` using **Theme > Load preview stylesheet**.
5. Open an existing Majoris repository directly. Original XML and CSS remain the source of truth. Save explicitly to write changes.

## New in 0.2.0

- **Workspace:** float/redock panel groups, persist workspace/settings, split source and preview.
- **Edit:** Ctrl-click native preview widgets for common property batch edits; wrap consecutive GtkBox siblings; drag into box insertion positions. Additional container slots.
- **Theme:** property catalog and literal pickers, source style candidates, token usages, Sass compilation, persistent design rules and conservative correction.
- **View:** widget state matrix, individual states, RTL; sample GTK models for supported gallery controls.
- **Resources:** register compiled GResources; load explicit custom class substitution maps; edit SVG attributes and preview through librsvg.
- **Tools:** external nested Shell preview, read-only native actor tree, class-based rule creation, external VM/GDM reference capture.
- **Visual QA:** side-by-side native toolkit/scheme previews, PNG baseline comparison, accessibility review.
- **Packaging:** source ZIP, publish script and optional Inno Setup definition, CI workflow definitions.

## Scope and verification

The tool does not implement application logic, event handler generation, production service execution or permanent host theme installation. Actual custom rendering, exhaustive computed CSS, arbitrary drag docking, full GNOME Shell canvas and live GDM/VM transport remain incomplete. See [feature inventory](docs/FEATURES.md), [preview setup](docs/PREVIEW.md) and [verification checklist](docs/VERIFICATION.md). Windows/WSL compilation and native execution were not available in the packaging environment.
