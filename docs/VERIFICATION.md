# Verification checklist

## Automated tests

On Windows with .NET 11 SDK:

```powershell
dotnet build GNOME-Designer.slnx -c Release
dotnet run --project tests/GnomeDesigner.Tests -c Release
```

On Debian with GTK preview prerequisites installed:

```sh
python3 tests/test_renderer.py
```

The core runner covers XML semantic preservation, bound property protection, grid layout, copy/reparenting, undo/redo, CSS source edits and syntax diagnostics, design warnings, and conflict detection. The native integration runner checks both GTK backends, catalog metadata, rendering, widget geometry and pointer input.

## Manual qualification

- Start Windows application and resize all panels. Open both samples, connect GTK4, confirm actual preview and property metadata.
- Edit a button label and CSS class, drag in a widget, edit a grid child coordinate, resize, reorder, duplicate, reparent, undo/redo. Save and compare the original XML's unrelated signals, comments, IDs and bindings.
- Load the sample stylesheet, edit radius, padding and primary token, confirm native appearance changes. Try an invalid declaration and confirm diagnostics. Toggle dark mode.
- Use interaction mode to focus an entry and click a switch. Test keyboard input, popup behavior and DPI/zoom.
- Open a GTK3 document and switch toolkit; verify native appearance and legacy packing properties.
- Open actual Majoris UI/theme repositories; record unsupported controls or resource dependencies. Confirm the original projects still compile and run.
- In a disposable GNOME 48 VM, qualify the nested Shell CSS launcher and validate that host configuration remains unchanged.

## Verification performed for this archive

The supplied execution environment lacks the .NET SDK, PyGObject and GTK typelib packages, and network access is unavailable. Windows build, core test execution and native GTK/Shell smoke tests therefore remain unverified. Python syntax, shell syntax, sample XML and project XML validation and ZIP integrity are checked locally; see `docs/STATIC-CHECKS.txt` for the executed checks.
