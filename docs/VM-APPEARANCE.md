# System appearance designer — 0.23.0

This release extends the existing [VM setup and rollback workflow](VM-PREVIEW.md). The target is an explicitly provisioned, disposable Majoris Debian 13 / GNOME Shell 48 VM, using libvirt/QEMU with the guest agent. No provisioning, host changes, authentication changes, credential handling, or installation on the development host is performed by the designer. Existing projects and source files remain independent of the guest.

## Upgrade and opt in

Restore any active theme transaction before upgrading the guest helper. Copy the updated `renderers/vm-preview` folder into the **disposable guest**, then run `sudo bash renderers/vm-preview/install-guest.sh`. The script now installs the companion `gnome_designer_vm_scene.py` beside the fixed helper. Use the existing UUID and theme target. The updated `samples/vm-guest.example.json` adds four optional configuration fields, all disabled/empty by default:

```json
{
  "allowActorInspection": true,
  "allowInput": true,
  "allowSnapshots": true,
  "assetMembers": ["/org/gnome/shell/theme/example-logo.svg"]
}
```

Merge only the needed keys into the existing root-owned `/etc/gnome-designer-vm.json`; do not replace the UUID, configured CSS members or target with the illustrative values. Choose exact image resource paths actually needed by your theme. Keep the 15-minute rollback timer enabled. `allowInput` now also gates the existing Wake command. Refresh Status after configuration changes. Each console capture and new privileged action checks the guest UUID and opt-in status. Do not run concurrent designer sessions or change the guest files, configuration or snapshots from another client during these operations.

## Native visual inspection

For read-only visual actor metadata, install the system extension inside the disposable guest using `sudo bash renderers/vm-preview/install-inspector.sh` after enabling `allowActorInspection`. This is an explicit separate installation. It does not automatically enable the extension for any user.

- For the disposable user's GNOME session, enable `system-inspector@gnome-designer.local` using `gnome-extensions enable system-inspector@gnome-designer.local` in that user's session (log out/in after installing if needed). Its metadata declares `user` and `unlock-dialog` modes.
- For GDM, the extension must be a system extension enabled for the actual greeter user. GNOME permits this mode for system extensions enabled in the `gdm` user's settings (see the [GJS session-mode documentation](https://gjs.guide/extensions/topics/session-modes.html)). Configure the guest's GDM-specific dconf profile using the distribution's existing profile and greeter settings; include this UUID in the existing `org.gnome.shell enabled-extensions` array **without removing other required UUIDs**. The Debian greeter account is typically `Debian-gdm`; verify it and the actual profile first. Do not set this key globally for normal accounts or change session modes, authentication, or extension security policy. If the installed GDM build does not permit the extension, leave inspection disabled and use the console and selector editor. Restart GDM using the explicit scene action to load the extension, with its existing disruptive-session warning.
- Use exactly one unscaled guest display (100% logical scale). The exporter samples mapped actors once per second into a private file under the session runtime directory. It exports CSS identifier tokens, types, transformed rectangles, foreground/background colors and child structure. It does not read entry text, labels, accessible names, user names, passwords or input events. Screenshots themselves still contain actual guest pixels: use dummy data and do not export captures containing private content.

Open **Tools > System appearance / live VM**, connect, and select **Inspect scene**. The helper selects exactly one active local graphical greeter or user session; it validates the runtime file owner, regular-file type, private mode, size, age, scene mode and bounds. It never follows a symlink or blocks on a FIFO. The bridge checks that the console screenshot and actor stage have equal dimensions. The canvas freezes while inspecting. Select a native tree node or click a suggested actor rectangle; use **Edit selected actor** to edit a CSS class/name selector in the bound source document. The source edit is undoable; apply it explicitly to the guest.

The console image and actor metadata are **separate samples**, not an atomic Clutter screenshot/pick pair. Geometry hit-testing is approximate; transient overlays, transforms, clipping, z-order, or animations can differ. Inspect again or select the correct tree node directly. Geometry values and computed colors are read-only. No arbitrary guest code or native layout-property mutation is exposed. The extension is not an AT-SPI or screen-reader inspector.

## Guest console interaction

Use a single video head with an absolute tablet input device in the VM. Select **Interact** and confirm. The canvas supports manual left/right clicks, wheel scrolling, Tab/Shift+Tab, Enter, Escape, Space, Backspace, Delete, arrows, Home/End and Page Up/Down. Coordinates are normalized after accounting for canvas letterboxing; a stale image is refused. QMP commands are limited to fixed `input-send-event` actions, and button release is attempted even if the press fails. Text input, arbitrary shortcuts, drag gestures, multi-monitor routing and credential entry are not implemented. Use the ordinary hypervisor console for manual login/unlock. The designer does not collect, automate or store credentials. The client uses a trusted libvirt connection; QMP access is privileged and must already be granted by the hypervisor administrator.

## Theme preflight and asset transfer

**Validate CSS** builds the proposed revision from the original bundle or CSS file without changing the target or rollback journal. It checks UTF-8, balanced delimiters, comments/strings, resource membership, output size and the byte contents of modified resources. This is **structural and bundle preflight**, not the native St grammar parser. Successful preflight does not guarantee that GDM will load the stylesheet. Review and restart the relevant guest session, then restore as needed.

**CSS + assets** presents the exact guest-configured `assetMembers`. A unique project manifest entry with a matching resource URI is suggested automatically when an explicit `url(resource:///...)` reference appears in the bound CSS. Review the selections, or browse for the local image file explicitly. The helper accepts up to 32 PNG/JPEG/WebP/SVG assets totaling 8 MiB plus 4 MiB CSS. Raster headers are checked; SVG must be self-contained and inert (no external references, scripts, foreign objects, embedded stylesheet blocks or processing instructions beyond the XML declaration). This is not a complete image decoder/security validator; use trusted design files only. Assets can replace existing or introduce approved new members in the configured GResource bundle. Plain CSS targets and separate guest filesystem paths cannot receive assets.

CSS and asset bytes are staged together, compiled and checked before the original target changes. Rebuilding retains unrelated resource bytes, and the original bundle is restored byte-for-byte through the existing lease, conflict detection and explicit Restore. Reapplying always starts from the same original; omitted previously staged assets disappear. The normal Apply CSS action stages CSS only and likewise drops previous asset overrides. Automatic suggestion is limited to literal resource URLs in the bound CSS; imports, dynamic expressions, relative references and other registered bundles must be resolved separately. The designer never transfers fonts, binaries, arbitrary files, theme JS or credentials.

## VM checkpoints

**Checkpoints** lists, creates, reverts and deletes compatible GNOME-Designer full-VM internal snapshots. The UI calls them checkpoints; they are libvirt domain snapshots including disk and memory, not libvirt backup checkpoints. Requires `allowSnapshots`, a running opt-in guest with a clean restored theme transaction, compatible file-backed qcow2 writable disks, no shared writable filesystems or passed-through host devices, and libvirt/QEMU support for atomic internal full-state snapshots. Keep an independent known-good snapshot or backup before using this feature. Some firmware, devices or storage setups are incompatible; the bridge refuses unsupported configurations or passes through the hypervisor's failure without retrying with weaker flags.

- Create: the bridge generates a unique `gnome-designer-…` name, requests an atomic snapshot, and validates its embedded domain UUID, marker, running state, memory and internal writable disk coverage. Existing snapshots made outside this tool are not editable here.
- Revert: only a validated managed snapshot; requires explicit confirmation and a clean active guest. It discards later guest disk/memory state. It does not revert Windows source files. After the operation the designer checks guest identity again before displaying captures. If the agent is not immediately available, wait for the guest to resume and refresh Status manually.
- Delete: only a validated managed leaf snapshot without descendants, after explicit confirmation. No recursive deletion, forced reversion, external snapshots, domain start/stop or VM creation. Offline disaster recovery remains a hypervisor-console responsibility.

A timeout can mean libvirt completed the action after the client stopped. Check snapshot inventory and guest status before retrying. Do not use this feature on a production VM. To recover if a malformed theme prevents the guest helper from responding, use the independent known-good snapshot with your hypervisor's tooling.

## Qualification checklist

On the target Windows/WSL/Majoris setup, build the .NET 11 solution, install the helper and optionally the inspector. Confirm native GDM/user/unlock actor export, CSS class matching and frozen overlay; exercise actual pointer and keyboard input; preflight invalid syntax; stage a known SVG into an approved resource path, verify its guest appearance and restore the byte-identical bundle; then create/revert/delete a clean snapshot and confirm identity/rollback status. Verify that opt-in flags false, a wrong UUID, multi-head geometry, a stale sample, an unsupported asset path, active transactions and non-leaf snapshots are rejected. Inspect guest logs and the rollback service on failures. Native execution of this checklist has not been performed in the packaging environment.

Implementation references: [libvirt virsh](https://www.libvirt.org/manpages/virsh.html), [libvirt snapshot XML](https://libvirt.org/formatsnapshot.html), [QEMU QMP input protocol](https://www.qemu.org/docs/master/interop/qemu-qmp-ref.html), [GJS extension session modes](https://gjs.guide/extensions/topics/session-modes.html).
