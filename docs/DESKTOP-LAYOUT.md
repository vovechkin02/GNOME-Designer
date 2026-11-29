# Persistent Majoris desktop visual configuration (0.28.0)

The designer can now edit a cooperating GNOME Shell extension's versioned `majoris-desktop-layout.json` source file, independently of CSS selectors and temporary actor alignment. This is a visual-only contract. It neither generates application code nor changes desktop behavior such as launching apps, power actions, or notification policy.

## Using the reference implementation

1. Copy `samples/shell-adapter-fixture` to a writable development folder. In GNOME-Designer open `samples/shell-preview-components.css`. Select the copied fixture through **GNOME Shell > Extensions** and start a new integrated preview in a compatible GNOME Shell 48 environment. The existing native actor and CSS editors remain available.
2. Open the reference Home menu using the launcher. The sample top bar also contains buttons for displaying representative notification banners and a context menu. These are fixture actors, not the production Majoris desktop or GNOME's stock message tray.
3. Choose **Layout settings** on the GNOME Shell toolbar, or **Tools > Desktop layout settings**. Select the configured extension. The five category tabs contain bounded numeric fields and enumeration choices. Move the dialog beside the preview canvas to watch results. Preview sends a revision to the running extension; wait for its acknowledgement. Acknowledgement confirms the consumer returned without an error, not that every native allocation exactly matches the requested dimensions.
4. **Restore saved values** restores the last source snapshot and, if a preview was sent, sends another revision. **Defaults** fills the versioned defaults. **Save source** explicitly writes the JSON using conflict-aware atomic replacement. It never writes JavaScript or installs a theme. Closing with unsaved edits requires confirmation and sends the last saved configuration back to the running session if needed. A rejected or timed-out preview is not proof of native success.
5. Restart the preview to verify persisted settings are loaded from the copied extension source. Production extensions read their installed copy when enabled. Rebuild/install or copy the updated source JSON as appropriate; the designer does not deploy it to the regular desktop.

Offline editing works for a configured extension without a running preview. If an existing source tab has unsaved changes, save or discard those changes before using this editor. External edits to the source reject saving instead of silently overwriting them. Source JSON is normalized on save; this is not a lexical JSON editor. The existing project profile controls which trusted extensions are selected; layout values are source-backed and intentionally are not stored in a local profile.

## Version 1 fields

All sizes are integer logical pixels; application column count is unitless. Native allocation constraints can override requested geometry. Missing fields use the canonical default; unknown properties, unsupported versions, out-of-range values and invalid choices are rejected. These initial defaults are design starting points, not claims about the current production Shell. The existing Majoris primary color, CSS rules and design policy remain independent.

| Component | Settings |
|---|---|
| Home menu | Width, height, search height, application columns, grid gap, padding, section gap |
| Dock | Screen edge, edge alignment, icon size, gap, padding, screen margin, running indicator size |
| Top bar | Height, item gap, horizontal padding, item alignment |
| Notifications | Screen anchor (top/bottom, left/center/right), banner width, screen margin, stack gap |
| Context menus | Minimum row height, row gap, menu padding, separator spacing |

The canonical catalog is `renderers/shell-preview/desktop-layout/contract.json`, embedded in the C# core and copied into the fixture. It defines all 26 fields, bounds, labels and choices. The source document has the following form (partial values allowed):

```json
{
  "schemaVersion": 1,
  "settings": {
    "dock": { "edge": "bottom", "iconSize": 48 },
    "notifications": { "anchor": "top-right" }
  }
}
```

## Integrating the production Majoris Desktop Shell repository

The actual production extension was not included in the source archive and its repository could not be fetched. No assumptions about its internal class names or lifecycle have been baked into this contract. The integration kit is intended to be copied into the actual extension source root:

- `renderers/shell-preview/desktop-layout/contract.json` **as** `desktop-layout-contract.json`;
- `desktop-layout.mjs`, `desktop-layout-runtime.js` and `majoris-desktop-layout.json` from the same folder.

Keep the canonical contract byte-equivalent in meaning; the designer verifies that it matches its embedded schema. Include these files in the extension's packaging/install rules. Set the initial values in `majoris-desktop-layout.json` to the actual Majoris defaults before deploying. Preserve existing visual behavior on adoption.

Import `DesktopLayoutRuntime` and create it *after* the extension has created the relevant actors/services. Register a synchronous, idempotent apply callback. The following describes the integration points, not actual Majoris production API names:

```js
import {DesktopLayoutRuntime} from './desktop-layout-runtime.js';

// At the end of the existing extension enable path:
this._visualLayout = new DesktopLayoutRuntime(this, settings => {
    // Call the extension's existing visual layout methods, for all five groups.
    this._applyVisualLayout(settings);
});
this._visualLayout.start();

// Before destroying actors in disable:
this._visualLayout?.stop();
this._visualLayout = null;
```

Implement `_applyVisualLayout(settings)` using actual production components. For Home menu, reflow the application grid without altering its model or actions; preserve search text and keyboard focus where possible. For the dock, update orientation/anchor, icon geometry and indicators using its existing positioning and monitor logic. For top bar, update only allocation and spacing while preserving status-area behavior. For notifications, apply the anchor, margin, banner width and stack gap in the existing placement code, not notification policy. For menus, apply row height, padding, separator gap and spacing without changing commands or removing accessibility metadata. Apply all values synchronously, retain the current values for future dynamically created actors and monitor changes, and avoid cumulative modifications when the same revision is applied repeatedly. Reject an unsupported configuration rather than silently claiming it was applied. Production enable should clean up any partially created actors on failure. The runtime tries to reapply the previous accepted values if a callback throws, and reports rollback failure explicitly. This is cooperative rollback, not an arbitrary native actor transaction.

The reference fixture's `_applyLayout` and `_position` show one implementation using St and Clutter. It is not a drop-in patch for production. Its synthetic application grid is rebuilt on changes; production should preserve existing models. It uses a single primary monitor and simple preferred-size positioning; the real dock must continue to handle monitor changes, screen bounds, overlap, panel and work-area constraints.

## Preview protocol and safety

The normal installed extension loads only the source configuration. With `GNOME_DESIGNER_SESSION` set in the existing trusted nested preview, the runtime additionally polls its own UUID-specific request file. Revisions increase monotonically and a complete normalized document is sent atomically. Acknowledgements match the requested revision. Rejected values do not replace accepted state. The Windows side restricts transport to the extension identity and path configured at startup; the Python supervisor removes recognized transport files on exit. No arbitrary commands, dynamic JavaScript, GSettings changes or host desktop mutations are generated by the layout editor. Trusted extensions execute code under the Linux user; the private session is not a security sandbox.

## Qualification

- `node --test tests/test_desktop_layout.mjs` covers contract/default parity, invalid values, revision handling, consumer rollback, source isolation, private UUID transport and the reference fixture's native API calls through doubles.
- `python3 tests/test_shell_session.py` includes scoped layout transport cleanup.
- The .NET regression suite adds four layout contract/persistence tests. Compile and run them with .NET 11 on Windows.
- Native acceptance requires GNOME Shell 48: change all five groups, check actor geometry, cancel edits, save and restart, and verify host files and settings remain unchanged. Repeat with the actual Majoris extension after the production integration above. Native GNOME Shell, Windows compilation, production adapter wiring and mixed-monitor geometry remain unqualified in this release.
