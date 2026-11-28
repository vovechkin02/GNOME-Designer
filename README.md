# GNOME-Designer 0.16.0

Visual-only GTK and GNOME theme design environment for Windows 11. C#, WinForms and **.NET 11** (`net11.0-windows`), with separate native GTK3/GTK4/libadwaita preview workers in Debian WSL. Open `GNOME-Designer.slnx`.

## Getting started

1. Install a .NET 11 SDK and a Visual Studio version supporting .NET 11 and WinForms, with the .NET desktop development workload.
2. Install WSL 2 and Debian 13. In Debian, run `bash tools/install-renderers.sh` from the repository.
3. On Windows run `powershell -ExecutionPolicy Bypass -File tools/build.ps1`, then `dotnet run --project src/GnomeDesigner.WinForms`.
4. Choose your WSL distribution (default `Debian`), toolkit, and **Connect**. Open `samples/widget-gallery.ui` with GTK4; load `samples/majoris-example.css` using **Theme > Load preview stylesheet**.
5. Open an existing Majoris repository directly. Original XML and CSS remain the source of truth. Save explicitly to write changes.

## New in 0.16.0

- **Native accessibility:** private D-Bus session for GTK previews, external read-only AT-SPI tree inspection with actual names, roles, states, relations, action names, screen bounds and unique source-ID mapping; JSON export.
- **Focus and contrast evidence:** paired keyboard-focus captures with perimeter pixel change/contrast and area-reference measurements; side-by-side review; two-point rendered pixel contrast sampler with 1:1 physical pixel view.
- **Fractional qualification:** optional isolated headless Sway/Wayland GTK4 runner at 125%, 150% and 175%; verifies native GDK surface scale, compositor logical viewport and physical mode, and screenshot dimensions. The existing interactive canvas remains X11.
- **Quality gates:** explicit native AT-SPI names and complete-tree requirements, optional per-transition focus reference thresholds, no baseline replacement on failed gates. See [advanced accessibility](docs/ADVANCED-QUALITY.md).

## Previously in 0.15.0

- **Advanced cascade:** GTK single-simple-selector negation, specificity, directional state matching and bounded selector traversal. Invalid compound negation remains uncertain.
- **Native CSS nodes:** guarded decoding of the native node-only diagnostic tree, selectable internal nodes, visibility-aware sibling positions and separate widget evidence.
- **Shorthands:** border and outline components, border-image resets, color/style lists, elliptical radii, simple background colors, text decoration and transition lists. Complex forms remain uncertain.
- **Value resolution:** source-level GTK color aliases, scoped GTK 4.16+ custom property aliases, nested fallback expressions and currentColor tracing. Native named-color lookup is displayed separately.
- **Provenance:** exact UTF-8 section-column navigation when native line evidence matches the original source; safe line fallback after staging changes. Four new independent/native tests and eight new C# cases. See [CSS cascade](docs/CSS-CASCADE.md).

## Previously in 0.14.0

- **Specialized containers:** GTK3/GTK4 Frame and Expander label/content slots, GTK4 MenuButton popover/content, Notebook action slots, Assistant page metadata, legacy HBox/VBox packing, AdwFlap slots, AdwCarousel and AdwWrapBox sequence editing, AdwBreakpointBin content and GtkTreeExpander child support.
- **Native grid placement:** GTK3/GTK4 workers return native attachment coordinates, fill alignment, direction, homogeneity and spacing. The canvas suggests cells from native allocations, including empty intersections, unequal tracks and RTL. Ambiguous axes fall back to the logical editor.
- **GTK4 native layout-child metadata:** registered, trusted layout managers and existing ordinary children with explicit layout metadata can expose supported scalar child properties. Read-only, bound, complex and stale values are protected; arbitrary custom insertion is not inferred.
- **Qualification:** eight new C# regression cases, two independent layout evidence cases, one registry case, a new native GTK3 fixture test and expanded GTK3/GTK4 integration checks. See [GTK layout adapters](docs/GTK-LAYOUT.md) and `samples/special-layout-gtk3.ui` / `samples/special-layout-gtk4.ui`.

## Previously in 0.13.0

- **Advanced vector selection:** Ctrl/Shift-click, marquee and select-all, shared bounding boxes, batch move, resize, rotate and delete, plus numeric root geometry bounds.
- **Arrangement:** align six edges/centers, distribute horizontal or vertical centers or equal gaps; curve extrema and transformed geometry bounds are evaluated in root coordinates.
- **Boolean paths:** union, difference, intersection and exclusion via an isolated Inkscape geometry job; adjacent sibling closed shapes only, native curves retained when returned, empty results and atomic undo supported.
- **Gradients:** create linear/radial fills, drag start/end/center/radius/focus and stop offsets, edit stop color/opacity, add/remove stops, support explicit bounding-box and user-space units and gradient transforms.
- **Qualification:** thirteen new core test cases and six independent Boolean tests, including actual native result-mask rendering. See [SVG Designer](docs/SVG-DESIGNER.md) and `samples/vector-advanced.svg`.

For existing WSL installations, install Inkscape (`sudo apt-get install inkscape`) to enable Boolean operations. Other SVG editing remains available without Inkscape.

## Previously in 0.12.0

- **Native Majoris controls:** opt-in versioned ImageKit and Media GI profiles, fixed Toolbar C ABI GType registration, native catalog and observed-value provenance.
- **Visual fixtures:** deterministic ImageKit memory texture, idle Media view/controls, native Toolbar and group composition; preview-only samples, no application sessions.
- **Toolbar integration:** sequence layout editing, constructor preflight, upstream compatibility patch for GtkBuilder initialization.
- **Qualification:** independent nine-case light/dark/HiDPI runner, catalog and native GType assertions, PNGs and JSON reports with diagnostics; no baseline replacement.

See [Native Majoris controls](docs/NATIVE-MAJORIS-CONTROLS.md) for installing the upstream libraries, applying the reviewed Toolbar patch if needed and running target-machine qualification.

## Previously in 0.11.0

- **Accessibility:** GTK3 ATK names/descriptions/roles; GTK4 native roles plus source/name hints; visual editing of accessible labels, descriptions and single labeling relations; source-only review for unrendered widgets.
- **Focus:** native focus target overlay, forward/backward keyboard traversal and observed transition history.
- **Contrast:** opaque sRGB contrast calculator, AA/AAA reference thresholds, conservative widget contrast estimates and explicit unknown evidence.
- **Display quality:** native 1×/2× GTK X11 scaling, independent text DPI from 100–200%, high-contrast profiles, logical/physical geometry and capture dimensions, four-way preview comparison.
- **Visual QA:** Pango text fit diagnostics, source and native review, JSON export, six-case quality suite with scale, name, text and focus assertions. Failed quality gates cannot replace reviewed baselines.

See [Accessibility and display quality](docs/ACCESSIBILITY-QUALITY.md) for qualification and limitations.

## Previously in 0.10.0

- **Cascade inspector:** loaded-provider priority and registration order, tuple specificity, declaration order, direct/inherited/overridden/uncertain rows, source location and import ancestry.
- **Provider controls:** reorder loaded GTK stylesheets and assign preview-only priority (1–1000); variant selection is respected. No source files are changed by provider configuration.
- **Source inspection:** relative imports, grouped/descendant/child/sibling selectors, structural pseudo-classes against widget metadata, basic box shorthands, exact source navigation and conflict-checked declaration editing.
- **Native evidence:** GTK3 computed longhand source sections with CSS tracking enabled; GTK4 and GTK3 native metrics and diagnostic node dumps are presented separately from the modeled cascade.
- **Qualification:** four native GTK3 ABI tests, four independent CSS staging tests, ten additional core regression cases.

See [CSS cascade and provenance](docs/CSS-CASCADE.md) for the workflow and limits.

## Previously in 0.9.0

- **Grid placement:** interactive logical cell/spanning editor, occupied-cell display, collision checks, signed coordinates, row/column insertion and removal with span adjustment and one-step undo. Drop onto a grid or Alt-drag an existing grid child to choose its exact cell.
- **Fixed layouts:** drop using native preview-relative coordinates, Alt-drag to move, and numeric X/Y editing for GTK3 Fixed/Layout and GTK4 Fixed. GTK4 writes native GskTransform translations; complex transforms remain untouched.
- **Container slots:** explicit insertion and relocation for window titlebars, header/action bars, overlays, GTK4 paned/center boxes, libadwaita toolbar and split views, and supported row widgets. Occupied single slots are rejected.
- **Page containers:** GTK3 stack packing, GTK4 StackPage and AdwViewStackPage metadata, paired notebook page/tab insertion, movement and deletion, and additional GTK3 packing fields.
- **Safety:** stale-source and frame checks, native layout-source separation, preserved signals and bindings, logical grid bounds and source-only fallback for unsupported constructs.
- **Qualification:** 13 new core tests, GTK3/GTK4 layout fixtures, native GTK3 Builder smoke test, and expanded renderer integration cases.

See [GTK layout adapters](docs/GTK-LAYOUT.md) for controls, supported markup and limits. Use `samples/layout-gtk3.ui` or `samples/layout-gtk4.ui` with the matching preview toolkit.

## Previously in 0.8.0

- **Workspace docking:** independently movable tool tabs, group dragging, arbitrary nested split trees, tab insertion and reordering, main workspace edge docking, compass and drop-region indicators.
- **Floating workspaces:** multiple owned floating windows containing tab groups and nested splits; docking between windows and return-to-workspace on close.
- **Auto-hide:** four edge strips, hover/click flyouts, pinning, independent hidden tools, context menu alternatives and restore/reset commands.
- **Persistence:** versioned validated layout trees, proportional splitters, active tabs, window bounds, parked tools and last-home metadata; legacy four-slot migration and monitor bounds recovery.
- **Qualification:** 10 additional core tests and an opt-in Windows live-control smoke test.

See [Workspace docking](docs/WORKSPACE-DOCKING.md) for gestures, commands and limitations.

## Previously in 0.7.0

- **Theme token workspace:** repository-wide GTK named colors, CSS custom properties and simple Sass variables; exact definition/reference locations, static import diagnostics and transitive dependency/impact analysis.
- **Variant editing:** explicit Shared/Light/Dark file assignments, source-backed aliases, light/dark swatches and opaque contrast estimates, batch editing, color picker, and explicit counterpart synchronization.
- **Refactoring:** conservative cross-file rename with collision/unsupported-syntax guards, staged multi-file undo/redo, source review and conflict-aware application to open documents. Save separately.
- **Native preview:** optional scheme filtering of explicitly loaded GTK entry stylesheets; source-level analysis does not replace native cascade validation.

Open a repository and choose Theme > Theme token workspace. See [Theme tokens](docs/THEME-TOKENS.md) for the workflow, samples and limitations.

## Previously in 0.6.0

- **SVG Designer:** create or open SVG documents, select vector elements on a native librsvg preview, inspect the element hierarchy and edit presentation/geometry attributes.
- **Drawing:** rectangles, ellipses, circles, lines, polygons, polylines, line paths, cubic and quadratic Bézier curves and elliptical arcs. Extend an open path, close/reopen it, convert shapes to paths, move anchors and control handles, split curves/arcs and delete nodes.
- **Geometry:** transform-aware move, bounding-box resize and rotation, zoom, middle-button panning, root-unit snapping and numeric segment editing. Copy, paste, duplicate with unique local IDs, group, ungroup attribute-free groups and reorder siblings.
- **Preview:** debounced native frames, source-relative temporary files, geometry-only fallback, explicit SVG save and PNG export. One source undo revision per completed edit.

Use File > New SVG or open `samples/vector-editor.svg` and choose Resources > Open SVG Designer (or double-click its asset preview). See [SVG Designer](docs/SVG-DESIGNER.md) for controls, compatibility and limits.

## Previously in 0.5.0

- **System Appearance workspace:** actual libvirt/QEMU guest console capture, live refresh, native PNG export and graphical session status.
- **GDM and lock screen:** explicit guest-only GDM restart and active graphical session lock; wake the console using a fixed Space key. Manual login/unlock uses the hypervisor console.
- **Guest CSS designer:** bind unsaved CSS, edit selector declarations, apply in append or replace mode to a configured plain CSS file or selected GResource members, and restore the original file.
- **Recovery:** explicitly provisioned disposable VM, UUID validation, private guest upload, byte-for-byte original backup, atomic replacement, external-change detection and 15-minute on-disk rollback lease.

Use a snapshot-backed Majoris VM with QEMU Guest Agent and the included opt-in helper. See [VM setup and recovery](docs/VM-PREVIEW.md). No virtual machine is automatically provisioned; no native actor inspection is available in the VM canvas.

## Previously in 0.4.0

- **GNOME Shell design tab:** native stage screenshots and matching actor metadata, geometry-based selection, synchronized hierarchy and read-only native properties, fit/zoom, freeze and PNG export.
- **Shell theme editing:** select an actor's class, name or active pseudo-class, edit an exact CSS declaration using a property catalog and color picker, and preview unsaved source revisions. Undo/redo and explicit saves remain in the original document model.
- **Shell interaction:** desktop, overview, applications, calendar and quick settings scenes; optional mouse-only interaction forwarded to the nested compositor. No arbitrary script evaluation or application logic editing.
- **Trusted extensions:** opt in to copying built GNOME Shell 48 extensions (including compatible Majoris components) into the disposable profile. Restart the session to load changes.
- **Session lifecycle:** separate D-Bus and dconf profile, temporary stylesheet revisions, relative resource resolution, revision diagnostics, stop and heartbeat timeout. A nested session is not a security sandbox.

Open `samples/shell-preview-example.css`, choose Tools > Start integrated Shell preview, and use the GNOME Shell tab. See [preview setup](docs/PREVIEW.md) for prerequisites and limitations.

## Previously in 0.3.0

- **Workspace:** drag panel group headers onto other headers to swap dock slots; float/redock and persist placement. Workspace > Reset dock layout restores the defaults.
- **Layout:** GTK3 Box, Fixed, Paned, Stack and Overlay child properties; GTK4 Grid and Overlay layout fields; grid insertion respects spans; single-step resize and safe unwrap.
- **CSS:** native widget ancestry, descendant/child selector candidates, possible inherited declarations and conditional rule context; computed box metrics; native GTK CSS node/style diagnostic dump.
- **Native controls:** load an explicit manifest of installed, trusted GI widget types into the native renderer. Actual custom widget drawing and properties are available when the libraries expose compatible GTypes through GI. Substitutions remain a separate option.
- **Visual QA:** manifest-driven native screenshot runs, explicit baseline updates, threshold comparisons, PNG differences and JSON reports. Launch from Visual QA or run `tools/visual_suite.py` in Debian. See [preview setup](docs/PREVIEW.md).

## Previously in 0.2.0

- **Workspace:** float/redock panel groups, persist workspace/settings, split source and preview.
- **Edit:** Ctrl-click native preview widgets for common property batch edits; wrap consecutive GtkBox siblings; drag into box insertion positions. Additional container slots.
- **Theme:** property catalog and literal pickers, source style candidates, token usages, Sass compilation, persistent design rules and conservative correction.
- **View:** widget state matrix, individual states, RTL; sample GTK models for supported gallery controls.
- **Resources:** register compiled GResources; load explicit custom class substitution maps; edit SVG attributes and preview through librsvg.
- **Tools:** external nested Shell preview, read-only native actor tree, class-based rule creation, external VM/GDM reference capture.
- **Visual QA:** side-by-side native toolkit/scheme previews, PNG baseline comparison, accessibility review.
- **Packaging:** source ZIP, publish script and optional Inno Setup definition, CI workflow definitions.

## Scope and verification

The tool does not implement application logic, event handler generation, production service execution or permanent host theme installation. Native loading is implemented for compatible trusted GI libraries; real Majoris custom library qualification, authoritative cascade/source provenance, Windows docking interaction qualification, full Shell theme replacement and exact hit-testing/keyboard forwarding, VM runtime qualification, guest actor inspection and advanced vector illustration features (see SVG Designer limitations) remain incomplete. See [feature inventory](docs/FEATURES.md), [preview setup](docs/PREVIEW.md) and [verification checklist](docs/VERIFICATION.md). Windows/WSL compilation and native execution were not available in the packaging environment.
