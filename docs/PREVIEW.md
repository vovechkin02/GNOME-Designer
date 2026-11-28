# Native preview environment

## GTK

Use Debian 13 (GTK 3.24, GTK 4.18, libadwaita 1.7 package families) or the exact Majoris development environment. Install the actual Majoris fonts in that distribution and load the desired theme CSS through the designer. The included stylesheet is illustrative, not the production Majoris theme.

The Windows app starts `wsl.exe -d <distribution> --exec ...` with a separate Xvfb display and `GDK_BACKEND=x11`. Each toolkit uses a separate process. The worker exchanges one JSON object per line with the host; PNG bytes are base64 encoded. Requests: `catalog`, `render`, `input`, `capture`, `inspect-css`. Each response contains `result` or `error`. The worker is disposable and does not install themes into GTK's user configuration. Relative CSS URL/import references are resolved against the original stylesheet directory where possible. GTK `resource://` references can be resolved by registering trusted compiled `.gresource` bundles through Resources > Register preview GResource. Registration is scoped to the renderer, not installed system-wide.

Controls based on application-specific classes can use explicit preview-only substitution maps (Resources > Load design adapters; see `samples/design-adapters.json`). Keys are actual GTK GType class names from your XML, values are available native widget types. A substitution is only an approximation; the original source is not changed and the custom implementation is not executed. `<template>` roots are previewed using their declared parent type; the original XML stays intact. Unmapped unsupported types fail with a diagnostic rather than silently becoming generic controls. Use the matching GTK version for each source file.

### Trusted native controls

Use Resources > Load trusted native controls to select a JSON array of installed GObject introspection namespaces and widget classes. `samples/native-controls.example.json` is a format example only, not an installed package or a verified ImageKit/Media binding. Replace the namespace, version, classes and toolkit with the actual installed GI metadata. The names in `classes` are GI class names; the catalog uses their real GType names. Install the shared library and typelib in the selected Debian environment (and configure `GI_TYPELIB_PATH` / library lookup where needed). The worker registers only explicitly listed concrete Gtk.Widget subclasses, and restarts when the manifest changes. Native classes take precedence over substitutions. Some application widgets require resource bundles or separate design-safe adapters, and template roots still preview as their declared parents. This does not compile or execute arbitrary Vala source. Native libraries can execute initialization and widget code in WSL: load only trusted, design-safe libraries. No specific Majoris ImageKit or Media library was supplied or qualified in this release.

### Native CSS inspection

Theme > Inspect native CSS node tree requests `GtkStyleContext.to_string()` with SHOW_STYLE and RECURSE for the selected rendered widget. It reports the toolkit's own diagnostic CSS subtree and style values, including internal CSS nodes. The format is deliberately displayed as raw diagnostic text rather than parsed as a stable API. GTK4 deprecates this diagnostic API but the target 4.18 family retains it. The properties grid also displays native margins, padding and border widths where available. The separate source candidate view matches simple selectors and descendant/child combinators on runtime widget ancestry, not the full internal CSS node tree; conditional and potentially inherited candidates are labeled. It is not a complete provider cascade, shorthand resolver or source provenance engine. References: https://docs.gtk.org/gtk4/method.StyleContext.to_string.html and https://docs.gtk.org/gtk4/flags.StyleContextPrintFlags.html.

### Automated visual suite

From Windows choose Visual QA > Run visual regression suite or Update visual suite baselines. Select a trusted manifest, baseline folder and separate report folder. The UI launches the Debian worker and shows its JSON report. Alternatively, from the repository in Debian run:

```sh
/usr/bin/python3 tools/visual_suite.py samples/visual-suite.json --baselines ./visual-baselines --output ./visual-results --update
/usr/bin/python3 tools/visual_suite.py samples/visual-suite.json --baselines ./visual-baselines --output ./visual-results
```

Review baseline images before treating them as approved. Each case starts a fresh Xvfb/GTK worker and supports `toolkit`, `ui`, `styles`, `resources`, `width`, `height`, `dark`, `rtl`, `gallery`, `state`, `matrix`, `rootId`, `adapters`, `nativeControls`, `fuzzPercent`, `maxChangedPercent` and `allowWarnings`. Paths are relative to the manifest. Each run writes actual PNGs, difference PNGs when comparable, and `report.json`. Missing baselines, warnings (unless opted out), size changes, comparison failures and renderer errors return a failing exit status. Baselines are modified only by an explicit update run. Compare on the same GTK versions, installed fonts and display configuration; animations and platform differences can affect pixel results. Use trusted manifests only.

## GNOME Shell

GTK CSS and GNOME Shell St CSS are different engines. The GTK canvas is disabled for recognized Shell/GDM source paths rather than misrepresenting the result. In a compatible GNOME Shell 48 Linux session with a Wayland parent compositor, try:

```sh
bash renderers/shell-preview/launch.sh /absolute/path/to/gnome-shell.css
```

This experimental launcher uses a temporary profile and private D-Bus session, loads a disposable extension, and reloads its CSS import when the saved source changes. It does not install the stylesheet into the regular desktop profile. It previews a real nested Shell externally, not in WinForms. The WinForms launcher supplies a temporary JSON path for native St/Clutter actor metadata, refreshed every 1.5 seconds. Use Tools > Inspect nested Shell actors; select Refresh to reload the tree. The actor name, style classes, pseudo-classes, geometry and available foreground color are inspectable; application text is not exported. Close the nested session to clean up. WSLg does not guarantee compatibility with a complete nested GNOME desktop; use a dedicated Majoris VM when necessary. GDM and lock-screen live preview require additional isolated-session integration. Tools > Open VM / GDM reference capture can display a screenshot from a real test VM but is not a live transport. Do not run the launcher as root or in a production desktop account without understanding nested-session requirements.

## Troubleshooting

- Check `wsl -l -v` and use the exact distribution name.
- Run `bash tools/install-renderers.sh` inside that distribution.
- Check the Output tab for renderer errors. Verify `python3-gi`, `gir1.2-gtk-4.0`, `gir1.2-gtk-3.0`, `gir1.2-adw-1`, `xvfb`, `xdotool`, and ImageMagick are available.
- Try the included gallery before opening an application-specific UI; unsupported runtime classes and complex bindings may require adapters.

## Sass and SVG

Install `sassc` and `librsvg2-bin` (included in the dependency script). Save an SCSS source before compiling; output is a user-selected separate CSS document. SVG preview uses the actual librsvg converter. Source XML is parsed with DTD resolution disabled. Do not open untrusted resources or stylesheets.
