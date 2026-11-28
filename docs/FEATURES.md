# GNOME-Designer 0.5.0 feature coverage

Source inventory, not runtime qualification. Existing 0.4.0 functionality is retained; this pass adds live system appearance and disposable VM preview. See VERIFICATION.md for actual checks.

| Area | Current implementation | Remaining limitations |
|---|---|---|
| Windows workspace | Docked/floating panel groups, drag-to-swap four dock slots, persistent placement, split XML/preview | Arbitrary split/tab docking, auto-hide and drag-tab docking remain incomplete |
| UI layout | Multi-selection, batch properties, wrap/unwrap, box insertion, span-aware grid insertion, atomic resize; GTK3 Box/Fixed/Paned/Stack/Overlay packing, GTK4 Grid/Overlay fields | Full layout-manager coverage, visual grid-cell placement and GTK4 absolute-position tools still needed |
| XML | Undoable edits and source-preserving semantic handling | LINQ to XML may normalize lexical formatting; wrapper IDs are not updated in application code |
| PropertyGrid | Native ranges, construct-only properties, enum/flag choices, references, color/font editors, child layout fields and native style metrics | Full flags/object graph editing and exhaustive dynamic layout metadata |
| CSS | Property catalog, native parsing diagnostics, simple/descendant/child selector candidates, potentially inherited/conditional candidates, native computed metrics and native CSS node/style dump | Candidate matching is not an authoritative cascade; provider precedence, sibling/structural selectors, full source provenance, and structured parsing of all native computed values are not complete |
| Design system | Persistent rules, token usage, typography and conservative numeric correction | Semantic token graph and cross-file refactoring |
| Gallery | State matrix, RTL, supported sample models, GTK3/4 and light/dark comparisons | Exhaustive widget/state and DPI/high-contrast matrices |
| Native preview | GResources, explicit substitution adapters, trusted GI control loading and native catalog registration, widget ancestry and diagnostic style inspection | Actual Majoris custom libraries must expose compatible GI classes and be qualified; templates, popups, IME and compositor limitations remain |
| Desktop | Integrated native screenshot canvas, synchronized St/Clutter actor tree, geometry selection, native metrics, live unsaved CSS overlays, actor-based selector editor, native stock scene controls, opt-in pointer interaction, trusted extension loading, capture export and supervised private profile | Native runtime not qualified; geometry hit testing is approximate, keyboard/IME forwarding, full Shell theme replacement, extension-specific scene adapters, VM/GDM/lock-screen preview now uses a separate libvirt canvas (below) |
| System appearance | Libvirt/QEMU live console captures, PNG export, session status, explicit guest GDM restart, lock and wake, bound CSS source edits, configured guest CSS/GResource staging, original backup, restore and rollback lease | Provisioned QEMU guest required; no guest actor inspector, full keyboard/pointer forwarding, hypervisor management, automatic asset transfer or native guest CSS validation; runtime not qualified |
| Assets | Native SVG preview, common SVG attribute editing, image/font viewing | Full vector drawing/path editing and editable resource manifests |
| Visual QA | Manual baselines/heatmaps; automated manifest suite, explicit baseline update, failure exit codes, differences and reports | Native screenshot suites still require target-runtime execution; comprehensive accessibility/contrast/AT-SPI testing remains incomplete |
| Packaging | .NET 11 version metadata, publish script, installer definition, CI, screenshot suite packaged with Windows app | No compiled Windows binaries or installer supplied |

## Implementation boundaries

WinForms on .NET 11 and separate PyGObject preview workers are retained. Native CSS diagnostic output uses GTK's own debug representation and is intentionally not parsed as a stable schema. Candidate matching is independent of that diagnostic dump. Native control loading is opt-in and only for installed, trusted and design-safe GI libraries; it is not a sandbox or a production application runner. Docking is a four-slot swap mechanism, not a full IDE docking engine. Baseline comparisons are image-based and environment-dependent. No application logic generation or production service integration was added.

The Shell canvas uses a separate GJS extension and Python supervisor. Frames and metadata are emitted together, and native screenshot-taken signals align measurements with captures. The CSS preview is an overlay, not a replacement for the base Shell theme. Only the selected source document is staged; changes in imported CSS and extension source trees may require restart. Trusted extensions are copied to the disposable profile and may execute code as the Linux user. They are not sandboxed.

The VM canvas uses the fixed QEMU guest-agent helper only in an explicitly provisioned snapshot-backed guest. GDM restart is disruptive; the rollback timer restores the file on disk, not running Shell resources. No host theme changes, VM provisioning or authentication automation. See [VM setup](VM-PREVIEW.md).
