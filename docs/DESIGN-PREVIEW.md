# Advanced GTK design-time rendering (0.18.0)

## Composite templates

Open a repository with File > Open repository. The designer discovers `.ui` and `.glade` documents containing top-level composite templates in the active toolkit, and includes unsaved text from open documents. View > Inspect template definitions lists discovered classes and paths. View > Toggle repository template expansion enables/disables discovery per project. Native registered types take precedence over source templates.

When the preview encounters an unavailable custom class with a matching template, it creates a temporary Builder representation using the template's native parent. Nested instances expand recursively, with per-instance IDs, remapped known object references, companion objects and original root instance IDs. Literal instance root properties override template defaults. Multiple CSS classes merge. Conflicting structural children, ambiguous used classes, recursive dependencies and oversized previews are rejected. Original `n#` widget keys remain aligned with the document outline. Expanded internals are not independently source-editable from the instance; open the defining UI document to edit them. No application-specific GType is synthesized and application modules, signal handlers and callbacks are never run. Custom object properties, internal-child semantics requiring custom code, factory templates, subclass virtual methods, and dynamic templates cannot be reconstructed. Explicit native registrations/adapters remain necessary where appropriate.

## Representative visual data

Select a UI document and open **View > Design-time sample values**. Choose an explicit widget ID and a supported visual property, add a sample, and optionally enable direct scalar binding simulation. Values are stored in local project profiles (or in the session for loose documents) and are never written into the UI file. The preview evaluates simple `bind-source`/`bind-property` chains with literal or supplied visual values, including the supported Boolean inversion flag, and simple single-lookup GTK4 expression bindings. Unresolved bindings produce diagnostics; supply a target override to simulate other values. This is a one-time snapshot per render, not a live binding engine. Bidirectional bindings, nested expression chains, transforms, callbacks, object-valued values and application state are not executed. An explicit source ID is required for persisted overrides; renaming it makes the old override unresolved.

## Dialog and popover scenes

Top-level GtkWindow/GtkDialog objects render normally. A standalone GtkPopover is attached to a temporary native menu button; standalone AdwDialog subclasses are presented on a disposable window. For an attached popover within a mapped owner, select it in the outline and choose **View > Show selected popup / dialog**; Clear popup scene or changing the selected source object closes the explicit scene on the next render. Native popup capture uses the existing X11 screenshot and logical host bounds. Separate popup surfaces can extend outside the capture or lack reliable host-relative hit testing. Use Interact for normal menu behavior. Standalone popups already attached to another top-level object must be previewed through their owner. No production responses or business actions are invoked. Fractional Wayland popup scenes are not supported.

## Adaptive layout

**Layout > Responsive preview size** offers common logical viewport presets; toolbar width/height remain editable. GTK evaluates real breakpoint conditions. Native `current-breakpoint` evidence is surfaced for hosts that expose it.

Select an AdwWindow, AdwApplicationWindow, AdwDialog, AdwBreakpointBin or a descendant, then **Layout > Responsive breakpoint editor**. Add, edit or explicitly remove a breakpoint. Simple min/max width/height conditions in px/sp/pt and supported scalar setter rows are authored using the native `<condition>` and `<setter>` syntax. Existing complex conditions can be retained unchanged; unsupported/complex setters require source editing. Target IDs are scoped to the host. Each operation is undoable and does not save automatically.

Select an existing GtkConstraintLayout or a widget with an explicit `layout-manager` property, then **Layout > Constraint layout editor**. Add, edit or remove a constraint with target, target attribute, relation, optional source/source attribute, multiplier, constant and strength. Direct child IDs, the `super` target, and named existing guides are listed; existing guides and unrelated XML are preserved. This editor does not replace a container's layout manager, create guides, implement a graphical constraint solver or guarantee that the constraints are satisfiable. The host must support the native constraint layout. Values are validated syntactically; GTK performs actual layout and runtime validation. Each edit is a single undo step and rejects stale source revisions.

Native syntax references: [GTK ConstraintLayout](https://docs.gtk.org/gtk4/class.ConstraintLayout.html), [libadwaita adaptive layouts](https://gnome.pages.gitlab.gnome.org/libadwaita/doc/main/adaptive-layouts.html), [GTK Builder](https://docs.gtk.org/gtk4/class.Builder.html).

## Example repository

Open `samples/template-project` and test `window.ui`, `status-card.ui`, `badge.ui`, `responsive.ui`, and `constraints.ui`. The constraint example is a source-editing fixture, not a qualified native constraint host. See `VERIFICATION.md` for runtime acceptance. The full Windows and GTK4/PyGObject integration tests require the target environment.
