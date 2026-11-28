# Native Majoris controls (0.12.0)

GNOME-Designer is still a visual-only tool. It does not launch Majoris applications, create playback sessions or decode arbitrary production media. Native libraries are trusted code executing inside disposable WSL preview workers, **not** a security sandbox. No library is downloaded, installed or enabled automatically.

## Upstream interface contracts

The built-in profiles use the current public source interfaces (reviewed November 28, 2026). Pin and review a local source revision for repeatable qualification. These version numbers refer to the GI namespace or shared-library ABI, not an assertion of a compatible package revision.

| Component | Registration | Builder classes | Upstream |
|---|---|---|---|
| ImageKit | `ImageKitGtk-2.0`, `ImageView` | `ImageKitView` | [Majoris Image GTK build](https://github.com/vovechkin02/Majoris-Image/blob/main/src/gtk/meson.build), [view source](https://github.com/vovechkin02/Majoris-Image/blob/main/src/gtk/image-view.vala) |
| Media | `MediaKitGtk-1.0`, `MediaView`, `MediaControls` | `MediaKitView`, `MediaKitControls` | [Majoris Media GTK build](https://github.com/vovechkin02/Majoris-Media/blob/main/src/gtk/meson.build), [view](https://github.com/vovechkin02/Majoris-Media/blob/main/src/gtk/media-view.vala), [controls](https://github.com/vovechkin02/Majoris-Media/blob/main/src/gtk/media-controls.vala) |
| Toolbar | `libmajoris-ui-gtk4.so.0`, fixed native C ABI | `MajorisUiToolbar`, `MajorisUiToolbarGroup` | [Majoris Theme toolbar specification](https://github.com/vovechkin02/Majoris-Theme/blob/main/docs/toolbar-design-system.md), [source](https://github.com/vovechkin02/Majoris-Theme/blob/main/ui/toolbar.vala) |

Install the matching GTK4 libraries in your Debian 13 WSL development distribution using their upstream package or Meson installation procedures. Run `bash tools/install-renderers.sh` for the designer's dependencies. ImageKit and Media must be built with GTK and introspection enabled (`-Dgtk=true -Dintrospection=enabled`); check that their core typelibs and dependent libraries are installed too. For custom prefixes configure `GI_TYPELIB_PATH`, `LD_LIBRARY_PATH` or the dynamic loader configuration in the actual WSL process environment. `pkg-config --modversion majoris-image-gtk4-1 majoris-media-gtk4-1 majoris-ui-gtk4` is a useful development-package check but does not establish rendering success. Do not mix GTK3 with these GTK4 libraries.

### Toolbar compatibility requirement

Majoris Theme does not currently generate a Toolbar GIR. GNOME-Designer therefore registers the two named GTypes through the fixed SONAME and two fixed `get_type` symbols. It does not load arbitrary library paths or arbitrary symbols from manifests. Its native registry uses GTypes rather than requiring a Python GI class for Toolbar.

The inspected Vala source performs child observation and CSS initialization after `Object()` in public creation methods. A GtkBuilder-created object may bypass that code. `patches/majoris-toolbar-gtkbuilder.patch` moves that initialization into GObject `construct` blocks. Review and apply the patch in a separate **Majoris-Theme** working tree if needed, then build and install that library using its upstream instructions. The designer does not modify the repository automatically.

```bash
# From a checkout of Majoris-Theme; set DESIGNER to the GNOME-Designer checkout.
git apply --check "$DESIGNER/patches/majoris-toolbar-gtkbuilder.patch"
git apply "$DESIGNER/patches/majoris-toolbar-gtkbuilder.patch"
meson setup build --prefix=/usr/local
meson compile -C build
# Run the upstream toolbar and layout tests before installing.
meson test -C build --print-errorlogs
sudo meson install -C build
sudo ldconfig
```

If the upstream source has already been corrected or diverges, inspect its constructors rather than forcing the patch. The worker checks empty GtkBuilder-created instances for their native CSS markers before accepting the types and refuses an uninitialized toolbar. The patch is supplied for review and has not been compiled against Majoris Theme here. The exact toolbar visual appearance requires the actual Majoris GTK4 stylesheet and assets, not just the component library.

## Windows workflow

1. Choose **Resources > Configure Majoris native controls** and enable only installed trusted libraries. The dialog replaces the previous native-control manifest; selecting one component does not require the others. It switches to GTK4. A missing library fails the requested native registration rather than silently substituting a generic widget.
2. Enable **Populate native controls with synthetic visual samples** if desired. The same option can be toggled independently from Resources. The ImageKit fixture uses a deterministic 160 × 96 opaque memory texture through the native `set_texture` API; no decoder or file access is invoked. Empty native Toolbar containers can be populated with sample buttons in preview only. Media uses its real idle view and transport controls without attaching a session or starting playback. Production `session` references are omitted from preview; explicitly declared nonvisual service objects remain rejected.
3. Open **Resources > Open Majoris control fixture**, or an existing GTK4 UI. The toolbox contains the registered native GTypes and the property grid uses their real GObject metadata. Toolbar/ToolbarGroup support ordered native child insertion, reordering and reparenting as GtkBox-derived visual containers. Child styling is explicit in source XML (e.g., `majoris-toolbar-control`); the editor does not synthesize application callbacks or run Vala helper methods for source edits. Select the control to see native origin, observed values, geometry, CSS classes, and accessibility hints.
4. Load your actual Majoris stylesheet(s) and test light/dark, state matrices, scaling and CSS inspection. `ImageKitView` and Media widget internals are not exposed as editable source children. Native library initialization and internal styling remain the library's responsibility.
5. Clear the native manifest to return to standard GTK. The existing explicit adapter map is still available for approximate previews; a substitution cannot satisfy native qualification.

## Qualification

Use **Resources > Qualify Majoris native controls** for the default-theme report, or run the CLI in WSL:

```bash
/usr/bin/python3 tools/qualify_controls.py --output /tmp/majoris-control-report
# One installed component; optional real Majoris entry stylesheets:
/usr/bin/python3 tools/qualify_controls.py --profile toolbar \
  --light-css /path/to/light/gtk.css --dark-css /path/to/dark/gtk.css \
  --output /tmp/toolbar-control-report
```

The destination must be a new directory. The nine-case full matrix starts independent workers for each of three profiles at light 1×, dark 1× and light 2×. It captures PNGs, verifies native catalog properties and exact mapped widget GTypes, checks live property values, verifies logical/physical viewport and scale, and rejects substitutions, missing metadata, warnings, critical native diagnostics or missing libraries. Reports include errors and continue through independent cases; the process exits nonzero unless every requested case passes. Optional light/dark CSS files are both required if either is supplied. Review the screenshots manually for spacing, clipping, colors and expected component appearance. No baselines are created or replaced by this command.

`/usr/bin/python3 tests/test_native_controls.py` runs dependency-independent profile and report-gate regression tests. It does not execute the actual Majoris library code. Run `tests/test_renderer.py` and `tools/build.ps1` as well before deployment.

This release does not qualify actual decoding, GPU/GL media frames, playback, HDR output, audio, production application sessions, arbitrary custom native layouts, or native Toolbar construction on an unpatched incompatible build. Those are outside visual-only scope or require target-machine verification. No actual Majoris GTK4 library or .NET 11 SDK was available in the packaging environment.
