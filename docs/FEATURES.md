# GNOME-Designer feature coverage

Source implementation status, not a claim of runtime qualification. “Partial” indicates a real implemented subset with remaining work.

| Area | Status | Implemented / remaining |
|---|---|---|
| Windows workspace | Partial | Docked split panels and tabs; no floating/docking framework or saved layouts. |
| GTK Builder documents | Partial | Open, edit, save, undo, redo, template/unknown-node retention, conflict detection. Edited XML is serialized by LINQ to XML; lexical formatting/quote style is not guaranteed byte-for-byte. |
| Widget selection | Implemented | Outline and native-frame hit testing; single selection. |
| Layout editing | Partial | Insertion, resize requests, grid coordinates, reordering, reparenting, duplication, delete, copy/paste. No alignment guides, multi-select, container-specific insertion markers or comprehensive adapters. |
| Dynamic toolbox | Partial | Concrete introspected GTK/Adw widget types with runtime property metadata. Some controls require models or application adapters; complex, object, flags and construct-only editors are not comprehensive. |
| PropertyGrid | Partial | Scalar properties, enums, Booleans, existing XML values and computed geometry/foreground/font/state. No full GObject range/flags/object editor or complete computed CSS cascade. |
| GTK CSS | Partial | Rule/declaration and color token editing, color picker, native parser diagnostics, live preview and CSS load stack. No complete selector specificity/provenance engine, full property catalog, Sass compilation or comprehensive specialized editors. |
| Design system | Partial | Configurable spacing/radius/duration checks; primary/font displayed as settings but not currently enforced; no persistent settings, token dependency graph, or automatic correction. |
| Gallery | Partial | Sample widget page and per-widget render; no exhaustive state/variant matrix, sample factories, side-by-side renderer comparison or all custom widgets. |
| Native preview | Partial | WSL GTK3/4 frame capture and interaction; no runtime qualification, production custom widgets, bundled GResources, advanced input/IME or complete popup/out-of-frame handling. |
| Shell/GDM | Partial | Source editing and experimental external nested Shell CSS reload launcher. No in-canvas St inspector, actor tree, shell-extension design adapters, GDM/lock-screen preview or VM transport. |
| Asset tools | Partial | Bitmap/font preview, SVG source editing, file/resource browsing. No SVG visual editor or complete resource registration. |
| QA | Partial | Core test runner, native renderer smoke tests, static design validation. No golden image comparison or accessibility audit engine. |
| Packaging | Partial | Source ZIP and build helper; no Windows installer or CI-qualified binaries. |

## Architectural decisions

The Windows UI uses WinForms and built-in PropertyGrid without third-party runtime dependencies. The Linux worker uses Python with native GI bindings (not HTML/CSS simulation), Xvfb and ImageMagick capture. The worker returns widget coordinates with each frame and uses a private X display for input. This avoids unsupported foreign-window embedding. Capture and input are not equivalent to a production compositor and must be tested against the target stack.

The source editor is restricted to presentation files. Vala, JavaScript, Meson and resource XML discovery is read-only. Existing GTK signals and bindings are preserved in the saved document; preview sanitization removes them from its disposable copy. Custom widgets are rejected rather than running arbitrary application code. Only trusted repositories/styles should be opened; the preview process is isolated from the host display, not a security sandbox.
