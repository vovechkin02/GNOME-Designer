# GNOME-Designer 0.2.0 feature coverage

This is a source implementation inventory, not runtime qualification. All items listed as partial have working source paths but require further development and/or target-platform validation.

| Area | Added in 0.2.0 | Remaining limitations |
|---|---|---|
| Windows workspace | Docked/floating panel groups, restored positions and splitter sizes, split XML/preview view | No arbitrary drag-to-dock framework, auto-hide or drag-tab docking |
| UI layout | Ctrl-click multi-selection, batch common properties, consecutive sibling wrapping, box insertion positions, guide, GtkPaned/CenterBox/Stack adapters | No full layout manager adapter coverage, absolute-position tools or general multi-widget structural operations |
| XML | Batch undo, source-safe wrapping; previous source preservation retained | LINQ to XML may normalize lexical formatting; IDs are preserved, not renamed automatically |
| PropertyGrid | Native numeric ranges, construct-only properties, enum/flag choices, object reference choices, literal color and font dialogs | Not a full object graph/flags combination editor; metadata coverage depends on GI; some properties intentionally read-only |
| CSS | Common property catalog, value suggestions, native parser diagnostics, simple selector candidate specificity, source paths, token references, SCSS compilation | Candidate results are not authoritative cascade/computed CSS; selectors with combinators, nested CSS nodes, media rules and inheritance are not fully resolved. Sass output is separate, not bidirectionally mapped. |
| Design system | Persistent rules, primary token and font checks, conservative numeric correction in one undo step | No full token graph, semantic color classification or cross-file atomic refactoring |
| Gallery | Six-state matrix, individual preview states, RTL, sample models for supported list/dropdown controls, GTK3/4 and light/dark comparison | Not exhaustive across widget types; state flags simulate styling and do not guarantee real interaction semantics; no high-contrast or DPI matrix |
| Native preview | Compiled GResource registration, explicit custom type substitution map, CSS node/parent/orientation metadata | Custom type substitutions are approximations, not actual ImageKit/Media rendering; custom libraries not loaded; original popup/IME/compositor limitations remain |
| Desktop | Isolated nested Shell live saved-CSS reload, actor hierarchy/properties snapshot, create class rule, external VM/GDM reference image | Shell rendering remains external; no in-canvas St interaction, production shell extension adapters, live VM transport or native GDM preview |
| Assets | Native librsvg preview, editable common SVG element attributes, existing image/font preview | No vector path drawing or full SVG editor; GResource manifests remain read-only |
| Visual QA | PNG baseline save, pixel difference heatmap and percentage, basic accessible-name review | Not an automated screenshot suite or full accessibility/contrast/AT-SPI audit |
| Packaging | .NET 11 version metadata, publish script, optional Inno Setup script, Windows and Debian CI definitions | No verified binaries, installer or CI run in supplied ZIP |

## Architectural decisions

The Windows frontend stays WinForms on .NET 11. The existing PyGObject workers remain the native GTK engines. GTK frame rendering and selection overlays are separate; there is no attempt to render GTK as a Windows control. CSS inspection is conservative and does not claim to reproduce GTK's private computed cascade. Custom adapters are explicit class-to-GTK-widget substitutions and never execute unknown application code. Shell snapshots expose native geometry and classes, not application text. The preview processes are not security sandboxes: use only trusted source files, libraries and resources.
