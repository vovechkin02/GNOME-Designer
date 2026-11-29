#!/usr/bin/env bash
# Explicit installation inside a disposable GNOME 48 guest only. Enable separately per session.
set -euo pipefail
[[ $(id -u) == 0 ]] || { echo 'Run as root inside the disposable guest.' >&2; exit 1; }
/usr/local/libexec/gnome-designer-vm-guest --expire >/dev/null
systemd-detect-virt --vm >/dev/null
python3 - <<'PY'
import json
with open('/etc/gnome-designer-vm.json') as stream:
    if json.load(stream).get('allowActorInspection') is not True:
        raise SystemExit('Set allowActorInspection in the guest configuration first.')
PY
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
target=/usr/share/gnome-shell/extensions/system-inspector@gnome-designer.local
install -d -m 755 "$target"
install -m 644 "$here/guest-inspector/metadata.json" "$here/guest-inspector/extension.js" "$target/"
echo 'Enable the extension explicitly in the disposable user and/or GDM session; see docs/VM-APPEARANCE.md.'
