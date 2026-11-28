# Native preview environment

## GTK

Use Debian 13 (GTK 3.24, GTK 4.18, libadwaita 1.7 package families) or the exact Majoris development environment. Install the actual Majoris fonts in that distribution and load the desired theme CSS through the designer. The included stylesheet is illustrative, not the production Majoris theme.

The Windows app starts `wsl.exe -d <distribution> --exec ...` with a separate Xvfb display and `GDK_BACKEND=x11`. Each toolkit uses a separate process. The worker exchanges one JSON object per line with the host; PNG bytes are base64 encoded. Requests: `catalog`, `render`, `input`, `capture`. Each response contains `result` or `error`. The worker is disposable and does not install themes into GTK's user configuration. Relative CSS URL/import references are resolved against the original stylesheet directory where possible. GTK `resource://` references require resource registration and are not yet resolved by the preview.

Controls based on application-specific classes require future trusted design-time adapters. `<template>` roots are previewed using their declared parent type; the original XML stays intact. Unsupported types fail with a diagnostic rather than silently becoming generic controls. Use the matching GTK version for each source file.

## GNOME Shell

GTK CSS and GNOME Shell St CSS are different engines. The GTK canvas is disabled for recognized Shell/GDM source paths rather than misrepresenting the result. In a compatible GNOME Shell 48 Linux session with a Wayland parent compositor, try:

```sh
bash renderers/shell-preview/launch.sh /absolute/path/to/gnome-shell.css
```

This experimental launcher uses a temporary profile and private D-Bus session, loads a disposable extension, and reloads its CSS import when the saved source changes. It does not install the stylesheet into the regular desktop profile. It previews a real nested Shell externally, not in WinForms. Close the nested session to clean up. WSLg does not guarantee compatibility with a complete nested GNOME desktop; use a dedicated Majoris VM when necessary. GDM and lock-screen preview require additional isolated-session integration. Do not run the launcher as root or in a production desktop account without understanding nested-session requirements.

## Troubleshooting

- Check `wsl -l -v` and use the exact distribution name.
- Run `bash tools/install-renderers.sh` inside that distribution.
- Check the Output tab for renderer errors. Verify `python3-gi`, `gir1.2-gtk-4.0`, `gir1.2-gtk-3.0`, `gir1.2-adw-1`, `xvfb`, `xdotool`, and ImageMagick are available.
- Try the included gallery before opening an application-specific UI; unsupported runtime classes and complex bindings may require adapters.
