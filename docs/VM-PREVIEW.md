# System appearance — live Majoris VM preview

**0.23.0 update:** follow [VM-APPEARANCE.md](VM-APPEARANCE.md) for the optional actor inspector, input, asset staging, validation and snapshot management. The legacy workflow below still applies to CSS-only previews; statements about unavailable features refer to 0.5.0. Wake now requires `allowInput`. The updated helper must be installed before using new commands.

GNOME-Designer 0.5.0 adds a native console capture backend for a deliberately provisioned, snapshot-backed Majoris VM. It uses libvirt/QEMU and the QEMU Guest Agent, rather than GTK mockups, nested desktop screenshots, or a greeter running on the development host. A VM is not created, started, snapshotted, or provisioned automatically. Hyper-V, VirtualBox and VMware backends are not implemented.

## 1. Prepare the isolated environment

- On a Linux hypervisor with libvirt/QEMU, install Majoris (Debian 13/GNOME Shell 48) in a **disposable** guest with a graphical display, a test account, and a working GDM session. Take a known-good VM snapshot using your hypervisor tooling. Do not use a production or personal desktop; guest screenshots may contain private information. Do not share writable host source trees with the guest.
- Add the QEMU guest-agent virtio channel named `org.qemu.guest_agent.0`. In the guest install the packages below and ensure the guest agent is running. The agent needs root access and its `guest-exec`, `guest-exec-status`, `guest-file-open`, `guest-file-write`, `guest-file-flush` and `guest-file-close` operations enabled. Access to a libvirt guest agent is privileged; use a trusted hypervisor and account with access only to appropriate development VMs. The application does not change SSH host verification, libvirt permissions, or the agent security policy.
- In Debian WSL install `libvirt-clients`, `python3` and `imagemagick`. Use `qemu:///system` for an available local libvirt system connection, or `qemu+ssh://developer@hypervisor/system` for a trusted remote Linux hypervisor. Configure SSH key authentication and verified host keys separately. The WSL client need not host a hypervisor itself. Confirm `virsh --connect <URI> list --all` and `virsh --connect <URI> domuuid <name>` work non-interactively. Use that exact UUID. No username/password is collected by the designer.

Inside the disposable **guest**, not the WSL development distribution:

```sh
sudo apt install qemu-guest-agent libglib2.0-bin python3
sudo systemctl start qemu-guest-agent.service
sudo cat /sys/class/dmi/id/product_uuid
gresource list /usr/share/gnome-shell/gnome-shell-theme.gresource
```

The DMI UUID must match the libvirt domain UUID (case-insensitive); custom SMBIOS UUIDs are unsupported. This binding prevents accidental changes to a different guest. The helper also requires real VM virtualization, root-owned opt-in configuration, and a fixed theme file under `/usr/share/gnome-shell`. Debian 13 ships the above resource bundle; Majoris may use a different path or members. Check the installed configuration before choosing it. GNOME 48 chooses stylesheet variants for color scheme and high contrast; select the actual member(s) used by the desired scene, not arbitrary guessed files. For stock Shell, the `gnome-shell-dark.css` resource is an example; the user session and unlock dialog can select a different variant or theme override.

Copy `samples/vm-guest.example.json` to `/etc/gnome-designer-vm.json` inside the guest, edit its `domainUuid`, `themeTarget`, `cssMembers`, and `mode`, and set owner `root:root` and mode `0644` or `0600`. `disposable` must be `true`.

- For a `.gresource` target, list one or more **exact** CSS resource paths (as returned by `gresource list`). The same text is applied to every configured member. For different full stylesheets, configure one member and preview it independently. Restore before changing configuration.
- For a plain `.css` target, set `cssMembers` to `[]`. Symlinks are resolved to a root-owned target inside `/usr/share/gnome-shell`; the symlink itself is not replaced.
- `append` adds overlay declarations to the original member/file. Use ordinary rules such as `samples/system-appearance-preview.css`; do not append an entire base theme or top-level imports. Each application starts from the same original, not the previous revision.
- `replace` replaces the entire configured CSS file/member with the bound document. It is intended for a complete stylesheet. Verify any imports or assets already exist in the guest at the expected relative/resource paths. The designer does not transfer external assets, compile SCSS automatically, or modify GDM configuration, extension code, authentication or user data.

Copy the `renderers/vm-preview` directory into the guest. After preparing the configuration, run `sudo bash renderers/vm-preview/install-guest.sh` from the copied repository. It installs the fixed helper and rollback timer, verifies the configuration through the expiry service, and enables the timer. Confirm `systemctl status gnome-designer-vm-rollback.timer`. Installation is a manual, intentional administrative step. No helper is installed on the Windows or WSL host by GNOME-Designer.

## 2. Use the System Appearance tab

1. Open **Tools > System appearance / live VM**, then **Connect**. Enter the libvirt URI and UUID. Status must confirm the opt-in guest before the first screenshot. The bridge uses that same UUID for subsequent screenshots, guest requests and console wake. The actual screenshot is from virtual display 0; it may show boot, desktop, login, or lock depending on the guest state. Session hints in the inspector are not an authoritative visual classifier.
2. Open your CSS in the existing document workspace, return to System Appearance, and **Bind CSS**. The bound document stays selected for guest edits even if you open another file. Closing it unbinds it. **Edit style** selects an existing selector or accepts a new selector, offers CSS properties and a color picker, and edits the original document with undo/redo. It does not write the document to disk. This is a selector-based editor, not a greeter actor inspector.
3. **Apply CSS** stages the bound unsaved text in the guest. The bridge chunks UTF-8 bytes through QGA into a private temporary guest file, then invokes the fixed helper. The helper changes only the configured file or resource members; all other bundle resource paths and bytes are retained when recompiling. Compression representation may differ. The original resource is backed up byte-for-byte. Native St parsing is not performed by the helper, so invalid CSS may prevent the greeter from starting. The snapshot and rollback are essential.
4. **Login screen** requests `systemctl --no-block restart gdm3.service` in the guest after an explicit warning. This terminates the guest graphical session and may discard its unsaved work. The next capture reflects the actual display, not a fabricated GDM frame. The restart request is asynchronous; wait for the guest to show its new scene. Check **Status** for graphical session hints. If GDM autologin is configured, disable it manually in the test guest when testing the greeter.
5. To test the lock screen, log into the disposable account through your normal VM console **after** staging the theme and restarting GDM, so a fresh Shell loads it. **Lock screen** sends `loginctl lock-session` only if exactly one active local graphical user session exists. **Wake** sends Space to the VM display to reveal the unlock prompt when appropriate; it may activate a focused control. Confirm the scene visually. No credentials, authentication bypass, full keyboard or pointer forwarding, or unlock automation are implemented. Use the hypervisor console for manual interaction. A previously running Shell may retain its old resources; use a fresh session for accurate theme testing.
6. **Live capture** polls while the tab is active, **Refresh** takes a single frame, and **Capture PNG** exports the displayed capture. Turn live capture off before comparing a specific frame. The native console image is scaled to fit the Windows canvas; it is not an actor tree. A capture failure stops automatic polling until a manual refresh succeeds. Status includes capture time and the last known transaction state; use Status to refresh the guest state after a lease expires.
7. **Restore** writes the original bytes back. Restart GDM/fresh Shell as appropriate to see the original appearance. **Disconnect** requires a successful restore and clears the capture. If exiting without explicitly restoring, the user must confirm that the guest lease will handle on-disk rollback. The lease does not restart graphical sessions. Saving the source CSS is a separate explicit operation and never changes the guest automatically.

## 3. Rollback and recovery

Each successful apply renews a 15-minute lease; the installed systemd timer checks about every 30 seconds (including after guest boot). It restores the original bytes on disk if the deadline has passed. If GNOME is still running it may retain the staged theme until restarted. The timer cannot run while the guest is off, paused, or its systemd environment is broken. There is no promise that malformed CSS, external theme changes, or interrupted package upgrades can be automatically recovered. Do not update packages or edit the target externally while a transaction is active.

A root-private state directory `/var/lib/gnome-designer-vm` retains `original` and `transaction.json`. The helper journals accepted digests before replacement, atomically replaces the target, detects unrelated external edits and refuses to overwrite them, retaining the backup. A conflict or bad backup requires manual resolution. Do not change the guest configuration while a transaction exists. For recovery, open a guest console or SSH session, inspect `journalctl -u gnome-designer-vm-rollback.service` and `journalctl -u gdm3.service`, then request a restore from the designer. If unavailable, invoke the same fixed helper manually as root, substituting the actual configured UUID:

```sh
printf '%s' '{"operation":"restore","domainUuid":"YOUR-DOMAIN-UUID"}' | sudo /usr/local/libexec/gnome-designer-vm-guest
```

For an external edit conflict, compare the retained backup with the current file and restore manually only after verifying the intended target and package state, or revert the known-good VM snapshot. Verify the original hash before restarting GDM. Never remove the state directory to force a new transaction. Abandoned upload staging files are removed by the expiry service after 15 minutes. Guest process timeouts may mean the action completed after the bridge stopped; check Status before retrying.

To remove the helper, first restore successfully and reload GDM. Then disable the rollback timer, remove its installed unit files, helper and opt-in config, and run `systemctl daemon-reload`. Keep the original backup if a conflict exists.

## 4. References and qualification

- [libvirt virsh commands](https://www.libvirt.org/manpages/virsh.html) — `screenshot`, `send-key`, `qemu-agent-command`.
- [QEMU Guest Agent protocol](https://www.qemu.org/docs/master/interop/qemu-ga-ref) — guest execution and chunked file writes.
- [Debian 13 GNOME Shell common files](https://packages.debian.org/trixie/all/gnome-shell-common/filelist) — bundled theme location.
- [GNOME Shell 48 session modes](https://github.com/GNOME/gnome-shell/blob/gnome-48/js/ui/sessionMode.js) and [stylesheet resolution](https://github.com/GNOME/gnome-shell/blob/gnome-48/js/ui/main.js) — GDM and unlock mode variants and resource lookup.

The new independent tests exercise transactions and mocked libvirt transport; native GNOME, actual Majoris assets, Windows compilation and real guest operations require the acceptance checklist. No VM image or production theme files are supplied.
