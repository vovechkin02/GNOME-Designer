# Majoris Shell design adapters — 0.22.0

The integrated Shell canvas now includes semantic component roles, a native sample notification scene, basic keyboard input, optional native actor alignment and base theme replacement. The renderer remains a separate GNOME Shell 48 preview session. Nothing in this feature rewrites application or extension JavaScript.

## Connect the real components

1. Open the Majoris desktop repository and its existing Shell CSS. Start the integrated Shell preview (Tools menu). The Shell environment must be non-root and have GNOME Shell 48, GJS, D-Bus and a compatible parent Wayland compositor. Load trusted built extensions through Extensions and restart. Required schemas/libraries must already exist.
2. Open a component in the nested desktop or use Interact in the canvas. Turn off Interact and select the actual actor in the tree or image. For a short-lived banner, freeze the canvas while it is visible.
3. Open **Components**, choose a semantic role, and select a native actor name (`#name`) or CSS class (`.class`). Use canvas selection or the list of visible selectors. Select Load selector values when changing the selector. The match count and single-actor bounds are from the current displayed native frame, not an assumed production selector. A class can match several actors.
4. Edit the listed source-backed properties in the grid, or open the structured Visual value editor. Blank values leave declarations unchanged. Apply CSS + mapping edits the last unconditional exact rule (or creates a new rule) in one undoable batch. Only Save writes the source. Mapping is persisted in the active repository profile, or kept in memory when no project is open. A changed source snapshot is rejected. The editor does not infer the full St cascade; inherited/provider or programmatically overridden values may differ from the listed source values.
5. Optional Preview alignment requests a temporary `x_align`/`y_align` change on exactly one currently visible actor. The native parent layout may ignore it. Reset alignment, another alignment request, or session stop restores the prior values. It is not a persistent dock position or production notification alignment setting. A live actor that disappears must be selected again.

Roles: Home menu launcher, menu surface, search, app grid, recent files and footer; dock surface, icon and running indicator; notification banner and icon; top bar, context menu and quick settings. Production Majoris selectors are intentionally not hardcoded because the actual extension source was unavailable for this release. Stock suggestions for a few GNOME components are subject to native match validation. Roles describe visual properties only and do not automatically recognize component logic.

## Scenes and input

- Map the **Home menu launcher** to a unique visible reactive St.Button. Close the overview, then use Scene > Home menu (mapped launcher). The request checks the actor and sends a native click at its center; a toggle may close an already open menu. The frame scene status is a request acknowledgement, not proof the menu opened. For custom launchers that are not St.Button, use Interact and manually open the menu.
- Scene > Sample notification submits the provided title/body through GNOME Shell's own `Main.notify` mechanism; presentation, policy, timeout and extension placement remain native. It does not contact a real application service. Use synthetic text only. Freeze a visible banner to inspect its source styling; alignment still requires a live actor.
- Interact forwards printable characters and basic navigation keys (Return, Backspace, Escape, Tab, Shift+Tab, arrows, Delete, Home, End, Page Up/Down). Requests have bounded queues and expiry; key strokes are paired press/release operations. It is not full shortcut, physical key-chord or IME forwarding; WinForms character input does not currently combine surrogate pairs. Use the nested desktop for other input.

## Theme modes

Overlay is the default; it preserves the stock theme and registers the selected staged source as a custom stylesheet. Theme mode > Replace base constructs a new St.Theme with the staged source as its sole base stylesheet, preserving custom extension stylesheet registrations. Use a complete theme rather than the small sample overlay. The staged source is preflight-loaded; on reported failure the previous accepted theme remains active. St may accept some unsupported properties with warnings. Switch back to Overlay to restore the original base layers with current extension stylesheets. External Shell-owned reloads are detected, and session stop removes the preview. This is a nested preview operation, not host theme installation; GResources beyond the installed Shell resources and unsaved imported CSS are not automatically bundled.

## Included acceptance fixture

`samples/shell-adapter-fixture/` is a small native St extension (not the Majoris production extension), guarded by the designer-session environment variable. Load its directory through Extensions, open `samples/shell-preview-components.css`, and use overlay mode. Map the following roles manually:

| Role | Fixture selector |
|---|---|
| Home menu launcher | `#designer-fixture-launcher` |
| Home menu surface | `#designer-fixture-home` |
| Search | `#designer-fixture-search` |
| App grid | `#designer-fixture-grid` |
| Recent files | `#designer-fixture-recent` |
| Footer | `#designer-fixture-footer` |
| Dock surface | `#designer-fixture-dock` |
| Dock icon | `.designer-fixture-icon-image` |

Open the menu, edit its surface and search padding, test the menu launcher scene and use Interact to type in the search entry. Test a real native notification separately. Fixture JavaScript is syntax-checked but not executed against Shell during packaging. Never use this fixture as a complete base theme or a replacement for the real Majoris extension.

## Qualification and scope

Run `python3 tests/test_shell_session.py`, `node --test tests/test_shell_adapters.mjs`, and the .NET core suite. The Node tests cover protocol validation and actual controller logic with API doubles; native GNOME execution must be performed separately. See [verification](VERIFICATION.md). GNOME 48 implementation references: [Main theme and notify APIs](https://github.com/GNOME/gnome-shell/blob/48.0/js/ui/main.js), [St theme API](https://github.com/GNOME/gnome-shell/blob/48.0/src/st/st-theme.h), [Clutter virtual input](https://github.com/GNOME/mutter/blob/48.0/clutter/clutter/clutter-virtual-input-device.h).

Remaining: real extension-specific persistent layout contracts (dock positioning, launcher grid structure, notification placement), exact compositor hit testing, live extension resource synchronization, animation inspection and complete Shell cascade provenance. This release uses configurable native selectors, not verified production Majoris bindings. WinForms and the native GNOME 48 runtime were not available for verification in the packaging environment. Trusted extension code is not sandboxed; the isolated configuration does not protect the Linux user's other files from arbitrary extension code.


**0.28.0 update:** persistent source-backed layout configuration is now available for cooperating extensions. See [desktop layout configuration](DESKTOP-LAYOUT.md). The production Majoris extension must implement the contract; the reference fixture implements it for acceptance.
