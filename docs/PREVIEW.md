# Native preview environment

## GTK

Use Debian 13 (GTK 3.24, GTK 4.18, libadwaita 1.7 package families) or the exact Majoris development environment. Install the actual Majoris fonts in that distribution and load the desired theme CSS through the designer. The included stylesheet is illustrative, not the production Majoris theme.

The Windows app starts `wsl.exe -d <distribution> --exec ...` with a separate Xvfb display and `GDK_BACKEND=x11`. Each toolkit uses a separate process. The worker exchanges one JSON object per line with the host; PNG bytes are base64 encoded. Requests: `catalog`, `render`, `input`, `capture`, `inspect-css`. Each response contains `result` or `error`. The worker is disposable and does not install themes into GTK's user configuration. Relative CSS URL/import references are resolved against the original stylesheet directory where possible. GTK `resource://` references can be resolved by registering trusted compiled `.gresource` bundles through Resources > Register preview GResource. Registration is scoped to the renderer, not installed system-wide.

Controls based on application-specific classes can use explicit preview-only substitution maps (Resources > Load design adapters; see `samples/design-adapters.json`). Keys are actual GTK GType class names from your XML, values are available native widget types. A substitution is only an approximation; the original source is not changed and the custom implementation is not executed. `<template>` roots are previewed using their declared parent type; the original XML stays intact. Unmapped unsupported types fail with a diagnostic rather than silently becoming generic controls. Use the matching GTK version for each source file.

### Trusted native controls

Use Resources > Load trusted native controls to select a JSON array of installed GObject introspection namespaces and widget classes. `samples/native-controls.example.json` is a format example only, not an installed package or a verified ImageKit/Media binding. Replace the namespace, version, classes and toolkit with the actual installed GI metadata. The names in `classes` are GI class names; the catalog uses their real GType names. Install the shared library and typelib in the selected Debian environment (and configure `GI_TYPELIB_PATH` / library lookup where needed). The worker registers only explicitly listed concrete Gtk.Widget subclasses, and restarts when the manifest changes. Native classes take precedence over substitutions. Some application widgets require resource bundles or separate design-safe adapters, and template roots still preview as their declared parents. This does not compile or execute arbitrary Vala source. Native libraries can execute initialization and widget code in WSL: load only trusted, design-safe libraries. Version 0.12.0 also provides built-in Majoris profiles and a fixed Toolbar ABI registration backend, with opt-in synthetic visual samples. Actual upstream libraries are not bundled or runtime-qualified in this release; see [Native Majoris controls](NATIVE-MAJORIS-CONTROLS.md).

### Native CSS inspection

Theme > Inspect native CSS node tree requests `GtkStyleContext.to_string()` with SHOW_STYLE and RECURSE for the selected rendered widget. It reports the toolkit's own diagnostic CSS subtree and style values, including internal CSS nodes. The format is deliberately displayed as raw diagnostic text rather than parsed as a stable API. GTK4 deprecates this diagnostic API but the target 4.18 family retains it. The properties grid also displays native margins, padding and border widths where available. The separate source candidate view matches simple selectors and descendant/child combinators on runtime widget ancestry, not the full internal CSS node tree; conditional and potentially inherited candidates are labeled. It is not a complete provider cascade, shorthand resolver or source provenance engine. References: https://docs.gtk.org/gtk4/method.StyleContext.to_string.html and https://docs.gtk.org/gtk4/flags.StyleContextPrintFlags.html.

### Automated visual suite

From Windows choose Visual QA > Run visual regression suite or Update visual suite baselines. Select a trusted manifest, baseline folder and separate report folder. The UI launches the Debian worker and shows its JSON report. Alternatively, from the repository in Debian run:

```sh
/usr/bin/python3 tools/visual_suite.py samples/visual-suite.json --baselines ./visual-baselines --output ./visual-results --update
/usr/bin/python3 tools/visual_suite.py samples/visual-suite.json --baselines ./visual-baselines --output ./visual-results
```

Review baseline images before treating them as approved. Each case starts a fresh Xvfb/GTK worker and supports `toolkit`, `ui`, `styles`, `resources`, `width`, `height`, `dark`, `rtl`, `gallery`, `state`, `matrix`, `rootId`, `adapters`, `nativeControls`, `fuzzPercent`, `maxChangedPercent` and `allowWarnings`. Paths are relative to the manifest. Each run writes actual PNGs, difference PNGs when comparable, and `report.json`. Missing baselines, warnings (unless opted out), size changes, comparison failures and renderer errors return a failing exit status. Baselines are modified only by an explicit update run. Compare on the same GTK versions, installed fonts and display configuration; animations and platform differences can affect pixel results. Use trusted manifests only.

## GNOME Shell — integrated canvas

The Shell preview uses native St/Clutter/Mutter, not GTK. Install GNOME Shell 48, GJS and D-Bus in the selected Debian development environment (for example `sudo apt install gnome-shell gjs dbus-daemon`); this is optional and is not installed by the normal GTK dependency script. The environment needs a working parent Wayland compositor and a non-root Linux user. WSLg compatibility with a nested desktop is not guaranteed. A dedicated Majoris VM is the reference environment when WSL cannot host the nested session; a separate libvirt/QEMU VM transport is now available (see [VM preview](VM-PREVIEW.md)).

1. Open an existing Shell `.css` file such as `samples/shell-preview-example.css`. The source must have an existing path to resolve resources, but edits may remain unsaved.
2. Choose **Tools > Start integrated Shell preview**, accept the trusted-session prompt, and wait for the first native frame in the **GNOME Shell** tab. The nested desktop also opens in a Linux window. The Windows Output panel shows startup and native diagnostics.
3. Click an actor in the image, or select it in the hierarchy. The native inspector shows type, name, classes, pseudo-classes, mapped/visible status, opacity, transformed geometry and available foreground/background colors. Gray actors are not currently mapped or painted. Selection is geometry-based (smallest visible rectangle), not exact compositor picking, and a changed actor identity clears selection.
4. Select **Edit style**, choose an actor-derived class/name/pseudo-class selector, choose or enter a property and value, then apply. The editor changes the last unconditional exact-selector rule or adds a new rule in one undoable operation. A class may affect multiple actors. Save explicitly to write the original CSS. Live CSS updates unsaved edits; disable it for manual **Apply CSS**. Native metrics are read-only.
5. Use **Scene** to request the desktop, overview, applications, calendar or quick settings. These are real GNOME Shell 48 scene actions, not synthetic screenshots. The status shows the last requested scene and stylesheet revision, not a full runtime-state classifier. External interactions may change the scene. **Interact** enables mouse motion, left/right clicks and scrolling in the nested compositor. Turn it off to resume selection. Basic text and navigation keys are forwarded in Interact; full IME and arbitrary shortcuts are not implemented. Use Scene > Home menu (mapped launcher) and Sample notification after mapping the required roles. **Freeze** stops canvas updates and disables interaction; the session and stylesheet remain active. **Capture PNG** explicitly saves the currently displayed native frame. Use the external nested window for other interactions.
6. Use **Extensions** to choose up to eight trusted, built extension directories containing `metadata.json` and `extension.js`, declaring Shell version 48. Restart the preview. Copies are enabled in the disposable profile; installed dependencies, compiled schemas and any Majoris-specific runtime prerequisites must already be available. Use Components to map actual native actor selectors to semantic roles; no JavaScript is generated. Symlinks and duplicate UUIDs are rejected. Do not load untrusted code.
7. Stop the session with **Stop**, close the bound document or exit the designer. Save As to a different path requires restarting. Session termination is supervised and a missing heartbeat times out after 45 seconds. A hard kill can leave temporary files; remove only the relevant `gnome-designer-shell-*` temp directory after confirming the session is stopped.

The supervisor creates the private XDG/dconf profile before starting `dbus-run-session`. It stages the selected document as versioned CSS in a temporary directory, resolving ordinary relative `url()` and quoted `@import` references against the original source location. St loads the new overlay before unloading the previous accepted overlay. Native parse errors are shown where reported; St may tolerate some unsupported declarations. Theme mode also supports replacing the base St theme with the staged stylesheet while retaining extension stylesheets. It is not an authoritative cascade resolver. Imported CSS edits, unusual escaped paths, and extension source changes may need a restart. The native capture transport atomically publishes a versioned JSON envelope containing a PNG and actor hierarchy. Input is limited to recent pointer and allowlisted text/navigation events in that nested compositor. See [Shell adapters](SHELL-ADAPTERS.md). It is not a sandbox: extensions can access the Linux user's resources. The preview captures actual nested desktop content, so do not open private content there.

The legacy external launcher remains available for Linux command-line use:

```sh
bash renderers/shell-preview/launch.sh /absolute/path/to/gnome-shell.css
```

Tools > Inspect saved Shell actors opens a legacy JSON snapshot. Tools > Open VM / GDM reference capture shows an external screenshot only. For actual GDM, lock-screen and desktop console captures, use Tools > System appearance / live VM; see [VM setup and recovery](VM-PREVIEW.md).

Implementation references for the GNOME 48 target: [GNOME Shell screenshot API source](https://github.com/GNOME/gnome-shell/blob/gnome-48/src/shell-screenshot.c), [overview API](https://github.com/GNOME/gnome-shell/blob/gnome-48/js/ui/overview.js), [St theme loader](https://github.com/GNOME/gnome-shell/blob/gnome-48/src/st/st-theme.c), [Mutter virtual input interface](https://github.com/GNOME/mutter/blob/gnome-48/clutter/clutter/clutter-virtual-input-device.h), [nested Shell guidance](https://gjs.guide/extensions/development/debugging.html#running-a-nested-gnome-shell).

## Troubleshooting

- Check `wsl -l -v` and use the exact distribution name.
- Run `bash tools/install-renderers.sh` inside that distribution.
- Check the Output tab for renderer errors. Verify `python3-gi`, `gir1.2-gtk-4.0`, `gir1.2-gtk-3.0`, `gir1.2-adw-1`, `xvfb`, `xdotool`, and ImageMagick are available.
- Try the included gallery before opening an application-specific UI; unsupported runtime classes and complex bindings may require adapters.

## Sass and SVG

Install `sassc` and `librsvg2-bin` (included in the dependency script). Save an SCSS source before compiling; output is a user-selected separate CSS document. SVG preview uses the actual librsvg converter. Open the [SVG Designer](SVG-DESIGNER.md) to draw and edit vector geometry and path nodes. Source XML is parsed with DTD resolution disabled. Do not open untrusted resources or stylesheets.
