#!/usr/bin/env bash
# Opt-in preview. Requires a nested Wayland-capable GNOME Shell environment.
set -euo pipefail
if [[ $# -lt 1 || $# -gt 2 ]]; then echo "Usage: $0 /path/to/saved/gnome-shell.css [actor-json-output]" >&2; exit 2; fi
source_css=$(realpath "$1")
[[ -f "$source_css" ]] || { echo "Stylesheet not found." >&2; exit 1; }
command -v gnome-shell >/dev/null || { echo "GNOME Shell must be installed." >&2; exit 1; }
[[ -n ${WAYLAND_DISPLAY:-} ]] || { echo "A parent Wayland compositor is required." >&2; exit 1; }
export GNOME_DESIGNER_ACTORS="${2:-}"
base=$(mktemp -d -t gnome-designer-shell.XXXXXXXX)
trap 'rm -rf "$base"' EXIT
script_dir=$(cd -- "$(dirname -- "$0")" && pwd)
export HOME="$base/home" XDG_CONFIG_HOME="$base/config" XDG_DATA_HOME="$base/data" XDG_CACHE_HOME="$base/cache" XDG_STATE_HOME="$base/state"
mkdir -p "$HOME" "$XDG_CONFIG_HOME" "$XDG_DATA_HOME" "$XDG_CACHE_HOME" "$XDG_STATE_HOME"
export GSETTINGS_BACKEND=dconf
extension="$XDG_DATA_HOME/gnome-shell/extensions/preview@gnome-designer.local"
mkdir -p "$extension"
cp "$script_dir/extension.js" "$script_dir/metadata.json" "$script_dir/adapter-protocol.mjs" "$extension/"
# @import resolves relative assets against the original source stylesheet.
printf '@import url("%s");\n' "$(/usr/bin/python3 -c 'import pathlib,sys; print(pathlib.Path(sys.argv[1]).as_uri())' "$source_css")" > "$extension/preview.css"
export GNOME_DESIGNER_EXTENSION="$extension" GNOME_DESIGNER_SOURCE="$source_css"
# Use a separate D-Bus session and temporary dconf profile. Never enable the extension in the host session.
dbus-run-session -- bash -c '
    set -e
    gsettings set org.gnome.shell enabled-extensions "[\"preview@gnome-designer.local\"]"
    gsettings set org.gnome.shell disable-user-extensions false
    # Touch the import file when the source changes, so the extension reloads it.
    (previous=""; while sleep 1; do current=$(stat -c "%y:%s" "$GNOME_DESIGNER_SOURCE" 2>/dev/null || true); if [[ "$current" != "$previous" ]]; then touch "$GNOME_DESIGNER_EXTENSION/preview.css"; previous="$current"; fi; done) &
    watcher=$!
    trap "kill $watcher 2>/dev/null || true" EXIT
    gnome-shell --nested --wayland
'
