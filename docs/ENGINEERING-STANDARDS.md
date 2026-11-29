# GNOME-Designer engineering standards

These standards apply to the Windows application, Linux preview services, tests, tooling and documentation. They establish the repository's engineering baseline for version 0.24.0 and subsequent changes. Existing code is migrated deliberately; a formatting-only mass rewrite is not required. Use American English in code, identifiers, comments and user-facing strings. Retain upstream names and wire-format spellings.

## Scope and compatibility

- GNOME-Designer is a visual design tool, not an application IDE. Do not generate production callbacks, execute arbitrary application code, or modify host GNOME configuration as part of a preview.
- Keep the C# projects on .NET 11 and WinForms, and the native renderers compatible with Debian 13 GTK3/GTK4/libadwaita and GNOME Shell 48 until the target baseline is explicitly revised.
- Preserve original source documents, comment/encoding behavior, resource identifiers, protocol contracts and saved project settings. New persisted formats require compatibility tests and migration decisions.
- Keep existing user-facing names and `GnomeDesigner.Core` / `GnomeDesigner.WinForms` namespaces stable. Feature folders organize source, not public API versions.

## Project and type structure

The dependency direction is WinForms -> Core; the Python and GJS workers are independent processes. Core cannot reference Windows Forms. UI event wiring and presentation belong in WinForms, document and geometry rules in Core, process details in infrastructure, and native widget facts in the rendering workers. Tests depend on the layer under test, not the reverse.

Place files in the existing feature directories. Prefer one substantial class per file; closely related records, small enums or private implementation details may share a file. A partial class should group one responsibility per file, not hide unrelated state. Extract an independently testable collaborator when a partial gains its own state or algorithm. Prefer a short, readable entry point that delegates actual work. Do not divide a class solely to meet a line count; files above roughly 400 lines require responsibility review, not automatic splitting.

Use explicit constructor dependencies for meaningful external boundaries. Prefer composition to inheritance. Do not add an interface merely to mirror a concrete class; introduce one where a real substitution boundary, test seam or multiple implementation exists. Keep public API minimal. Internal implementation details stay internal.

## C# style

The root `.editorconfig` is the formatter and IDE convention source. Existing legacy violations are reviewed incrementally. Use four spaces, LF, UTF-8, braces on separate lines, and no compressed multiline control flow in new code. Use file-scoped namespaces. Sort `System` imports before other imports; remove unused imports. Use PascalCase for types, methods, properties and events, camelCase for local variables, parameters and private instance fields. Use `I` for interfaces. Names describe the responsibility (`DocumentHistory`, `WslProcessFactory`), not an incidental implementation. A name ending in `Factory`, `Adapter`, `Strategy`, `Command`, `Observer` or `Service` must have the documented behavior associated with it.

Use `var` for initialized local variables when the type can be inferred and remains readable; use explicit types where they clarify an API boundary, a numeric conversion, a delegate, null handling or an otherwise ambiguous declaration. Public signatures and fields use explicit types. Avoid `dynamic` except at a documented external boundary. Prefer immutable records for transport contracts and value objects. Enable nullable reference types; do not suppress null warnings to bypass validation.

Organize a type by constants/static fields, instance state, constructors, public API, then private implementation (or coherent public/private method groups if easier to follow). Maintain consistent naming and avoid excessive blank lines. Use XML summaries for public classes, methods, properties and non-obvious internal collaborators; describe ownership, preconditions, error behavior, and side effects rather than repeating the name. Inline comments explain why a constraint exists. Do not document private trivial accessors with boilerplate.

## Python, JavaScript and scripts

Use four spaces for Python and JavaScript; two spaces for JSON/YAML unless an existing schema requires another format. Python uses `snake_case` functions, `PascalCase` classes, `UPPER_CASE` constants; JavaScript follows upstream GJS conventions. Imports precede constants and definitions. Keep `main()` minimal and guarded where appropriate. Separate native runtime initialization, protocol dispatch and data algorithms; pure code must be importable without initializing GTK. Add docstrings to modules and public functions/classes, including limits and ownership. Preserve the explicit native toolkit version selection, GLib main-thread access and existing preview isolation.

Do not interpolate user paths or values into a shell script. Pass fixed script text and independent arguments. All Windows WSL launches use `WslProcessFactory`; no silent alternative process invocation path. Validate input at protocol boundaries. Never mix logs into JSON stdout. Keep error envelopes, timeouts, resource limits, cancellation and cleanup predictable.

## Design patterns

Use GoF patterns where the problem actually matches the pattern. Document intent, participants and collaboration in the architecture review for nontrivial new implementations. A name alone does not establish adherence. A helper/factory function is not automatically GoF Factory Method; a tree record is not automatically a full Composite; event handlers are not Command objects. Do not introduce pattern classes solely to satisfy a checklist. See [ARCHITECTURE.md](ARCHITECTURE.md) for the implemented participants and remaining gaps.

## Persistence, resources and performance

Keep source changes explicit, reversible and conflict-aware. Write complete replacements beside the target before moving them into place; preserve encoding where a source snapshot owns it. Atomic replacement does not imply crash durability or an external-edit lock: keep existing conflict checks. Do not allow preview transformations or a canceled editor to write production files. Respect native GObject, process, stream, image and WinForms control lifetimes. A disposed transport must not start a replacement worker. Avoid blocking the Windows UI or GLib main loop; do not parallelize native widget mutation. Await disposal or explicitly retain its task until the owning workspace finishes. Never discard `DisposeAsync()` results. Admit requests before cancellation, drain admitted operations before disposing synchronization primitives, and keep resource generations alive until all consumers have released them. Use bounded diagnostic buffers and a documented undo-retention policy rather than unbounded collections. These rules do not permit truncating source files or full exported reports. See [LIFETIME.md](LIFETIME.md).

Measure before optimizing. Record baseline and change in runtime, allocations or render latency for performance-sensitive work. Avoid unnecessary abstractions, cross-process calls, repeated scans and unbounded caches. The performance pass is separate from this architecture release.

## Tests and review gate

Keep test sources in their feature area, use deterministic data, and do not contact production services. Unit tests validate pure algorithms and protocol boundaries; native integration tests require actual GTK/Shell/VM components; mocks are not native qualification. Do not duplicate the same assertions across layers unless they verify a genuinely different boundary. Existing Python/native script paths remain stable for CI and users. Add or adjust tests when a refactor changes a boundary or lifecycle. Record passed, failed, skipped and not-run checks separately.

Before release run:

```bash
python3 tools/check_architecture.py
python3 tests/test_renderer_protocol.py
```

On Windows with the .NET 11 SDK:

```powershell
powershell -ExecutionPolicy Bypass -File tools/build.ps1 -WorkspaceSmoke
```

Run the native suite in `.github/workflows/build.yml` on the supported Debian environment. Format new or edited C# with the repository rules and review compiler/analyzer diagnostics. The architecture checker enforces only structural invariants; it cannot prove SOLID or GoF semantics, formatting compliance, successful compilation, or runtime correctness.
