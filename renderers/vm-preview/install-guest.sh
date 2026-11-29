#!/usr/bin/env bash
# Run inside the disposable VM only, after creating the root-owned configuration.
set -euo pipefail
[[ $EUID == 0 ]] || { echo 'Run as root inside the disposable guest.' >&2; exit 1; }
systemd-detect-virt --vm >/dev/null
[[ -f /etc/gnome-designer-vm.json ]] || { echo 'Create /etc/gnome-designer-vm.json first.' >&2; exit 1; }
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
install -d -m 755 /usr/local/libexec
install -m 755 "$here/guest.py" /usr/local/libexec/gnome-designer-vm-guest
install -m 644 "$here/gnome_designer_vm_scene.py" /usr/local/libexec/gnome_designer_vm_scene.py
install -m 644 "$here/gnome-designer-vm-rollback.service" "$here/gnome-designer-vm-rollback.timer" /etc/systemd/system/
systemctl daemon-reload
systemctl start gnome-designer-vm-rollback.service
systemctl enable --now gnome-designer-vm-rollback.timer
