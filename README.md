# GNOME-Designer

Visual-only GTK and GNOME theme design environment for Windows 11. The solution uses C#, WinForms and **.NET 11** (`net11.0-windows`), with a toolkit-independent document core and isolated native GTK3/GTK4/libadwaita renderers in Debian WSL.

## Getting started

1. Install a .NET 11 SDK and a Visual Studio version supporting .NET 11 and WinForms, with the .NET desktop development workload. Open `GNOME-Designer.slnx`.
2. Install WSL 2 and a Debian distribution (Debian 13 is the reference environment). From a Debian terminal in the repository, run `bash tools/install-renderers.sh`.
3. On Windows, run `powershell -ExecutionPolicy Bypass -File tools/build.ps1` to build and run the core test suite. Alternatively run `dotnet build GNOME-Designer.slnx` and `dotnet run --project src/GnomeDesigner.WinForms`.
4. Set the WSL distribution name in the toolbar (default `Debian`), select GTK 4 or GTK 3 and choose **Connect**. Open `samples/widget-gallery.ui` with GTK 4 and load `samples/majoris-example.css` using **Theme > Load preview stylesheet**. Select widgets in the outline or preview and edit their properties.
5. Open a Majoris source repository using **File > Open repository**. Use original `.ui` and `.css` files; no proprietary conversion is required. Changes are staged in memory until Save. The GTK preview uses the real Linux toolkit and does not execute application event handlers.

## Implemented source capabilities

- WinForms workspace with project tree, searchable toolbox, document tabs, design/source views, native property grid, CSS rule/token tabs, diagnostics and adjustable split panels.
- GTK Builder XML documents: widget selection, insertion, duplication, deletion, reordering, container reparenting, clipboard XML, size requests, grid layout coordinates, CSS classes, undo/redo, save-as and external edit conflict detection. Templates and signals in the source are retained.
- Native GTK3 and GTK4/libadwaita catalog/property introspection via PyGObject. Actual rendered PNG frames and native widget bounds; design selection, interactive input, light/dark and configurable preview size.
- GTK CSS declaration and selector creation, value editing, color picker, named color and CSS custom-property editing, loaded stylesheet stack and runtime parse diagnostics.
- Design-system checks for spacing, radius and animation duration; per-repository scan; editable rule settings during the session.
- Sample control gallery and individual widget previews. PNG/JPEG and font preview; SVG source and resource/project discovery.
- Experimental nested GNOME Shell 48 preview launcher for saved shell CSS; isolated profile and D-Bus session. A compatible parent Wayland compositor is required.

## Important limits

This is an initial integrated implementation, not a fully qualified replacement for Visual Studio's designer. The native Windows/WSL build and runtime need verification. See [feature coverage](docs/FEATURES.md), [preview setup](docs/PREVIEW.md), and [verification](docs/VERIFICATION.md). GTK rendering uses Python/PyGObject rather than Vala to share introspection logic between toolkit versions. No app logic, event handler generation, production service execution, or permanent host-theme installation is included.
