#!/usr/bin/env bash
# Establish the private profile before starting D-Bus, including its activated services.
set -euo pipefail
[[ $# == 2 ]] || { echo 'Usage: launch-integrated.sh source.css session-directory' >&2; exit 2; }
[[ $EUID != 0 ]] || { echo 'Do not run Shell preview as root.' >&2; exit 2; }
script_dir=$(cd -- "$(dirname -- "$0")" && pwd)
base=$(mktemp -d -t gnome-designer-shell.XXXXXXXX)
trap 'rm -rf -- "$base"' EXIT
export GNOME_DESIGNER_BASE="$base"
export HOME="$base/home" XDG_CONFIG_HOME="$base/config" XDG_DATA_HOME="$base/data" XDG_CACHE_HOME="$base/cache" XDG_STATE_HOME="$base/state"
mkdir -p "$HOME" "$XDG_CONFIG_HOME" "$XDG_DATA_HOME" "$XDG_CACHE_HOME" "$XDG_STATE_HOME"
export DCONF_PROFILE="$base/dconf-profile" GSETTINGS_BACKEND=dconf
printf 'user-db:gnome-designer-%s\n' "${base##*.}" > "$DCONF_PROFILE"
dbus-run-session -- env GNOME_DESIGNER_PRIVATE_BUS=1 /usr/bin/python3 "$script_dir/session.py" "$1" "$2"
