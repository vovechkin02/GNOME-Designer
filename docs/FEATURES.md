# GNOME-Designer 0.29.0 feature coverage

## Resource lifetime and engineering closure (0.29.0)

- Awaited renderer and Shell disposal, request admission/cancellation/draining, EOF-first WSL termination, cancellation of native deferred captures and AT-SPI spool/process ownership.
- Current/retired resource generation management, auxiliary-preview leases, safe project transitions, retryable failed candidate cleanup and conservative retention when primary worker shutdown fails.
- Per-document undo/redo retention of 1,000 edits and 16,000,000 changed UTF-16 code units; bounded Output and Problems UI retention. Saved documents and full audit reports remain independent of those limits.
- GTK3/GTK4 child layout Strategy implementations share the existing XML validation and mutation rules. Architecture checks prohibit discarded asynchronous disposal tasks. See [LIFETIME.md](LIFETIME.md).
- Windows/WSL end-to-end lifecycle qualification, strict universal formatting compliance, and final release packaging remain outstanding.

## Persistent desktop visual configuration (0.28.0)

- Five typed component categories, shared versioned contract and source-backed JSON persistence with external-change protection.
- Temporary UUID-scoped native preview, acknowledged revisions, rollback and explicit saved-source restoration; existing CSS and actor editors unchanged.
- Cooperating production runtime and reference St fixture; integration instructions for the actual Majoris Desktop Shell. Production component wiring and native runtime qualification remain outstanding.
- See [desktop layout configuration](DESKTOP-LAYOUT.md).

## GTK document editing and project profiles (0.27.0)

- Reviewed XML-local identity refactoring, reference classification, collision and stale-source protection, external literal-reference review and atomic undo.
- Verified lexical XML patching for scalar and attribute changes and minimal subtree replacement when possible; structural fallback remains.
- Native logical geometry constraint anchors, preserve-gap or align, strength, existing equality replacement review and stale frame rejection.
- Per-project native controls, adapters, sample flags and trusted Shell extension restoration with confirmation; project switch clears previous registrations.
- Named portable visual preview settings, validated repository-relative imports/exports. Theme and native trust remain project-local.
- Remaining: arbitrary constraint host creation, complex bindings and object-valued properties, fully lossless structural edits, generated Meson and unsaved GResource compilation. See [document editing and profiles](DOCUMENT-PROFILES.md).

## Theme project management (0.26.0)

- Conventional theme package discovery and index.theme names; explicit GTK3, GTK4, shared GTK, Shell and GDM assignments, ordered entries, per-variant native GTK base selection, provider priorities and installed-theme preferences.
- Recursive CSS staging including unsaved local imported stylesheets and source-relative assets; GTK3 staged provenance, native Gtk.Settings base selection in the private worker, and Shell import snapshots.
- Configured Sass entries compile with sassc from bounded local snapshots; literal dependency links and four GTK toolkit/scheme sample renders are available in the package validation report. Explicit stylesheet destination selection for widget class rules.
- Remaining: arbitrary package build recipes, modern Sass modules, exact compiled-Sass source mapping, complex CSS references, full libadwaita override qualification and imported GDM guest styling. See [theme project management](THEME-PROJECT.md).

## Performance and responsiveness (0.25.0)

- Reversible text deltas retain the complete undo/redo sequence without retaining an entire source per small edit.
- Indexed XML identities, reusable CSS syntax and per-index selector parsing, indexed resource-reference discovery and native metadata reuse.
- Cancellable background preview preparation, renderer shutdown cancellation, coalesced outline refresh and identical-preview bitmap reuse.
- Exact external-change checks and native rendering evidence retained; optional Release-mode benchmark harness, with Windows measurements still outstanding. See [performance review](PERFORMANCE.md).

## Engineering architecture (0.24.0)

- Feature-based C# source and test organization, unchanged public namespaces and project names.
- Facade/adapter separation of the WSL renderer client, connection creation and JSON-line session. Explicit disposal prevents restarting a disposed session; malformed or interrupted transport is discarded.
- Native Python command controller, type catalog and CSS inspection service separated from preview-window ownership.
- Independent text memento history, common atomic file replacement for documents and local settings, and shared host-specific path identity.
- Engineering standards, pattern applicability audit and automated architecture guard. This is an incremental architecture pass, not a claim of universal formatting or GoF conformance; see [architecture review](ARCHITECTURE.md).


Source inventory, not runtime qualification. The 0.25.0 pass optimizes existing functionality without intentionally changing the source formats or preview protocol. See VERIFICATION.md for actual checks.

| Area | Current implementation | Remaining limitations |
|---|---|---|
| Windows workspace | Independent tool tabs, recursive splits, group/tab dragging, center/edge docking, compass and outline indicators, nested floating split trees, edge auto-hide flyouts, hide/show/pin, validated persistent layout and legacy migration, split XML/preview | Native Windows drag, focus, DPI, accessibility and performance qualification outstanding; fixed flyout size, no named profiles or document-tab docking |
| UI layout | Multi-selection, batch properties, wrap/unwrap, ordered box insertion, logical grid-cell/spanning editor with collision checks and atomic track insertion/removal, GTK3 Fixed/Layout and GTK4 Fixed coordinate placement and Alt-drag, explicit window/header/action-bar/overlay/paned/center/Adw slot insertion and moves, GTK3 packing, stack page metadata, notebook paired page/tab insertion/reorder/deletion, notebook action slots, Frame/Expander labels, MenuButton popovers, Assistant pages, AdwFlap/Carousel/WrapBox/BreakpointBin, native grid track suggestions | Runtime Windows and GTK4 validation outstanding; fixed positioning uses preview-relative geometry and integer translations only; arbitrary custom container insertion, complex breakpoint conditions, graphical constraint anchors and unsupported layout managers remain source-only; simple breakpoint and explicit constraint equation editors are available |
| XML | Undoable edits and source-preserving semantic handling | LINQ to XML may normalize lexical formatting; wrapper IDs are not updated in application code |
| PropertyGrid | Typed Boolean/decimal descriptors, native ranges, construct-only/deprecated metadata, checked flags, asset pickers, enum choices, references, color/font editors, child layout fields, source slot/page metadata and native style metrics | Native GTK4 scalar layout-child introspection for existing explicit layouts; unknown flags, object graph editing and unsupported managers remain source-only |
| CSS | Toolkit-specific property catalogs, structured gradient/shadow/box/typography/motion editors and staged keyframe timeline, configurable preview provider priority/order, tuple specificity, modeled direct/overridden/inherited declarations, conditional diagnostics, local imports with exact source offsets, sibling/structural and single-simple negation selectors, selectable native diagnostic CSS nodes and hidden sibling filtering, expanded shorthand components and reset effects, source alias and currentColor traces, native named-color lookup, source navigation/editing and UTF-8 GTK3 section mapping | Diagnostic tree grammar is unstable and unsupported dumps fall back; GTK4 per-property source provenance is not public; complex functions/shorthands, external providers, Sass and Shell cascade are not fully modeled |
| Design system | Persistent workspace/project policies, rule severity and documented exceptions, typography, spacing/radius/motion/primary tokens, chrome geometry, window controls, dock and context menus, repository-wide variant-aware comparison, source navigation, JSON reporting, reviewed literal corrections, native GTK/Shell checks; token graph, staged rename, aliases, swatches, contrast and variant sync | Static roles and declarations are conservative; arbitrary dynamic UI, full Sass/cascade, native color functions, cross-document undo, and universal computed-style consistency remain limited |
| Gallery | Searchable native catalog, 105 curated GTK3/4 and libadwaita/Majoris fixtures, custom CSS classes, fixture-specific state/style comparisons, representative data and localization presets, isolated dialogs and menu scenes, native display options, generated XML and PNG export | GTK4/WinForms integration unqualified; unsupported classes are bare previews, not exhaustive fixture/state coverage; popup capture clipping and no real localization catalogs |
| Native preview | GResources, explicit substitution adapters, trusted GI control loading and native catalog registration, widget ancestry and diagnostic style inspection | Built-in ImageKit/Media GI profiles and fixed Toolbar C ABI registration, native provenance and synthetic visual fixtures. Actual library runtime qualification outstanding; Toolbar requires GtkBuilder-compatible constructors; composite-template parent surrogates and standalone/attached popup scenes are supported; actual custom class semantics, complex bindings, popup surface clipping, IME and compositor limitations remain |
| Desktop | Integrated native screenshot canvas, synchronized St/Clutter actor tree, geometry selection, native metrics, live unsaved CSS overlays, actor-based selector editor, native stock scene controls, opt-in pointer and basic keyboard interaction, 14 semantic selector-based component roles, batch CSS edits, mapped Home menu scene, native sample notifications, temporary actor alignment, selectable base-theme replacement, trusted extension loading, capture export and supervised private profile | Native runtime not qualified; geometry hit testing is approximate; Majoris-specific selectors must be mapped; production JS layout changes, full IME, shortcuts and live extension resource sync remain outside this implementation; VM/GDM/lock-screen preview uses a separate libvirt canvas (below) |
| System appearance | Live console, GDM/lock scenes, opt-in native actor inspection with frozen visual selection, actor-based CSS editing, bounded navigation and pointer input, reviewed GResource image transfer, structural/bundle preflight, original backup/rollback, managed internal full-VM snapshots | Provisioned guest and manually enabled inspector required; separate console/actor samples, one unscaled display, no full text/drag input, arbitrary native layout mutation, authoritative St validation, VM provisioning or offline recovery; native runtime unqualified |
| Assets | SVG Designer with native librsvg preview, shape and path drawing, transformed geometry selection, anchors and Bézier controls, arc parameters, segment splitting, path extension, move/resize/rotate, copy/duplicate with local ID reconciliation, group/reorder, snap, zoom/pan, undo, PNG export, image/font viewing, multi-object selection and marquee, numeric root bounds, alignment and distribution, batch transforms, native Inkscape Boolean paths, explicit linear/radial gradient creation and handles, stop authoring | CSS-computed geometry, complex nested viewports, text authoring, freehand drawing, unrestricted Boolean operands, CSS/inherited/stroke gradient handles, advanced path tools, exact clip/mask hit testing, editable resource manifests; Windows runtime unqualified |
| Visual QA | Manual baselines/heatmaps; automated manifest suite, explicit baseline update, failure exit codes, differences and reports | Explicit AT-SPI tree/name and focus measurement quality gates added; native screenshot suites still require target-runtime execution, no automated Orca speech or complete WCAG audit |
| Accessibility and display quality | GTK3 ATK and GTK4 role/source hints; editable names, descriptions, single labeling relations; focus overlay and observed focus trace; conservative contrast and Pango text-fit review, source-only checks, JSON export, integer device scaling, text DPI, high contrast and four-way comparison; manifest quality gates; native AT-SPI tree inspector, physical-pixel contrast sampling, paired focus perimeter comparison, optional headless Wayland fractional capture suite | Actual GTK4 AT-SPI protocol, compositor scaling and WinForms runtime require target qualification; no complete screen-reader speech testing, automated glyph/background segmentation, native interactive fractional canvas or Shell/GDM accessibility |
| Majoris control integration | Versioned profiles, native GType and property metadata, preview-only ImageKit texture, idle Media controls, Toolbar/ToolbarGroup sequence layout and constructor preflight, nine-case qualification runner | Real installed libraries, Toolbar patch build, native screenshots and Windows runtime unqualified; no decoder, playback, HDR or production sessions |
| Packaging | .NET 11 version metadata, publish script, installer definition, CI, screenshot suite packaged with Windows app | No compiled Windows binaries or installer supplied |

## Implementation boundaries

WinForms on .NET 11 and separate PyGObject preview workers are retained. Native CSS diagnostic output uses GTK's own debug representation. A guarded decoder accepts a limited node-only grammar and rejects unknown formats; widget-tree mode remains available. The cascade model is not a native CSS evaluator. GTK3 uses native section tracking where available. See [CSS cascade](CSS-CASCADE.md). Native control loading is opt-in and only for installed, trusted and design-safe GI libraries; it is not a sandbox or a production application runner. Docking uses a purpose-built split/tab tree and retains existing live controls when rebuilding the Windows chrome; see [Workspace docking](WORKSPACE-DOCKING.md). Baseline comparisons are image-based and environment-dependent. No application logic generation or production service integration was added.

The Shell canvas uses a separate GJS extension and Python supervisor. Frames and metadata are emitted together, and native screenshot-taken signals align measurements with captures. The CSS preview defaults to overlay mode and can optionally replace the base St theme while preserving extension stylesheet registrations. Only the selected source document is staged; changes in imported CSS and extension source trees may require restart. Trusted extensions are copied to the disposable profile and may execute code as the Linux user. They are not sandboxed.

The VM canvas uses the fixed QEMU guest-agent helper only in an explicitly provisioned snapshot-backed guest. GDM restart is disruptive; the rollback timer restores the file on disk, not running Shell resources. No host theme changes, VM provisioning or authentication automation. See [VM setup](VM-PREVIEW.md).

SVG editing is semantic and source-backed. Native librsvg performs the styled render; editor overlays use explicit SVG geometry and transform attributes. They do not reproduce the native CSS cascade, filters, clipping, or arbitrary nested SVG coordinate systems. See [SVG Designer](SVG-DESIGNER.md).

Theme token analysis is lexical and source-backed; it is not an authoritative cascade or a Sass evaluator. Scope membership and variants are explicitly chosen. Batch changes are staged, then applied to open documents with individual undo and explicit save. See [Theme tokens](THEME-TOKENS.md).

The GTK layout editor uses logical grid coordinates with conservative native allocation-derived placement suggestions. Unknown track boundaries remain unresolved; the user confirms the suggested cell. It checks source revision and rejects occupied single slots, malformed layout metadata and non-translation fixed transforms. See [GTK layout adapters](GTK-LAYOUT.md).

## System appearance designer (0.23.0)

Guest actor metadata from an explicitly enabled GNOME 48 extension, frozen console selection, fixed console navigation/click/scroll actions, approved resource-member asset packages, structural/resource preflight and managed internal full-VM snapshots extend the original isolated libvirt backend. All modifications are explicit and opt-in; CSS and image resources share the original bundle rollback. See [VM-APPEARANCE.md](VM-APPEARANCE.md).

## Majoris Shell design adapters (0.22.0)

Semantic Home menu, dock, notification and other desktop component roles are bound explicitly to current native selectors. Existing source declarations can be inspected and edited together, with native geometry evidence and project-local mappings. Temporary native alignment tests never rewrite extension JavaScript. Basic text/navigation keys, a mapped launcher scene, sample notifications and staged base theme replacement are integrated. Actual Majoris extension selectors and GNOME 48 execution require target qualification. See [SHELL-ADAPTERS.md](SHELL-ADAPTERS.md).

## Comprehensive control gallery (0.21.0)

The gallery is a separate visual-only workspace backed by live GTK catalog discovery and a packaged fixture catalog. It uses the active project styles and assets, configurable sample data, native state flags, class comparisons and display stress options. Samples and diagnostic reports never modify application source. Bare types are explicitly distinguished from curated fixtures. See [CONTROL-GALLERY.md](CONTROL-GALLERY.md).

## Majoris design system enforcement (0.20.0)

Configurable default or per-repository policies include token scales, typography, title/header geometry, right-side window controls, dock uniformity, context menu spacing/icon restrictions, explicit severities and reasoned path/target exceptions. Repository-wide source discovery and appearance-variant-aware component comparisons feed a filterable audit, source navigation, JSON reporting and reviewed multi-document literal corrections. Current GTK and Shell frames supply separately labeled geometry/font evidence. Fixes are staged only, with conflict checks and individual undo. Unknown/dynamic roles, complete computed cascade comparisons, programmatic menus, arbitrary GDM actors and automatic structural fixes remain outside this feature. See [DESIGN-SYSTEM.md](DESIGN-SYSTEM.md).

## Visual property and CSS editors (0.19.0)

Native scalar and flag editors, direct asset pickers, categorized GTK3/GTK4/St property catalogs, structured CSS value editors and an isolated native GTK style sample are implemented. Gradient stops support a literal percentage stop ramp; shadows, four-sided spacing, border/outline components, elliptical radii, typography, color alpha and common motion values use structured fields. The staged GTK keyframe workspace can edit, add and remove frames and request paused native samples at explicit timeline positions. Shell/VM selector editors reuse compatible fields; complete St semantics, font-feature and complex CSS expressions, multi-layer gradient images, exact introduction versions and arbitrary object-valued GTK properties are not covered. See [VISUAL-PROPERTIES.md](VISUAL-PROPERTIES.md).

## Advanced GTK design-time rendering (0.18.0)

Project-local template definitions expand into native base widgets with nested instances, scoped IDs, companion objects and source-instance selection mapping. Representative scalar overrides and optional simple binding snapshots remain preview-only and are stored in local project profiles. Native registered controls take precedence. Popup/dialog host scenes, adaptive viewport presets, native active-breakpoint evidence, simple breakpoint authoring and existing constraint equation editing are implemented. Expanded internals are read-only in instance views; native subclass behaviors, expression trees, object-valued overrides and arbitrary constraint host creation are not simulated. See [DESIGN-PREVIEW.md](DESIGN-PREVIEW.md).

## Project/resource management (0.17.0)

Repository-local preview preferences, manifest indexing and editing, explicit resource compilation and registration, native font/icon configuration, searchable asset pickers, external-change monitoring and conflict-safe document sessions are implemented. Discovery is static; arbitrary Meson expressions/generated resources, complete cross-language dependency analysis and unsaved bundle inputs are not evaluated. See [PROJECT-RESOURCES.md](PROJECT-RESOURCES.md).
