# Architecture review — 0.24.0

## Dependency and ownership boundaries

```text
WinForms (presentation, commands, tool windows)
  -> Core (source, layout, style, design rules, project models)
     -> Infrastructure (WSL process descriptions, atomic files, path identity)
     -> Rendering (JSON-line session, connection adapter, contracts)
        -> WSL worker process (JSON line requests/responses)
           -> RendererProtocol (dispatch and scheduling)
           -> Renderer (native window, resources and preview lifecycle)
              -> WidgetCatalog (native type registration and properties)
              -> NativeStyleInspector (CSS nodes, values and provenance)
```

The Windows Core assembly is UI-independent; WinForms is the composition root. Shell and VM use their existing distinct file/one-shot protocols. The WSL process-start factory is shared, but those session types intentionally remain separate: their ownership, timeout and rollback requirements differ.

## Source organization

`src/GnomeDesigner.Core` now uses Documents, Layout, Styles, Tokens, DesignSystem, Projects, Infrastructure, Rendering, Quality, Gallery, Properties, Vector, Shell, SystemAppearance and Workspace. `src/GnomeDesigner.WinForms` uses corresponding feature areas plus Commands. The Windows `Program.cs` remains the entry point; SDK default compile inclusion handles subfolders. The solution/project names, assembly identity, namespaces and test/native tool entry paths are unchanged. C# feature tests follow the same organization. Historical documentation that names a source file without a directory refers to its current feature-folder location.

`DesignerWindow.cs` is reduced from 810+ lines to 123 lines by moving menu wiring, source document lifecycle, widget editing, styles and preview operations into focused partials. These remain one shared UI coordinator; this is source organization, not a claim that the entire form now adheres to single responsibility. The native `gtk_renderer.py` is reduced from roughly 1,000 to 687 lines: actual type registration, CSS inspection and protocol scheduling now have independent owners and injected toolkit dependencies.

## 0.29.0 ownership and strategy update

`DesignerWindow.Lifetime` coordinates consumer leases, primary renderer and Shell shutdown, resource retirement and diagnostics. `ResourceGenerationCache` owns the generation set, publishing a complete candidate without deleting the old one. Collection requires an idle workspace; the form retires a worker that may still own the older generation. `JsonLineRendererSession` admits and counts each request under a lifecycle lock, cancels and drains admitted requests, then disposes transport and synchronization resources. Multiple callers share one shutdown task. Native `RendererProtocol` owns its AT-SPI helpers and spools and cancels deferred capture callbacks on closure.

`ChildLayoutStrategy` is now a genuine Strategy for toolkit-specific child layout storage: `PackingLayoutStrategy` and `ObjectLayoutStrategy` implement wrapper placement, grid property naming and fixed coordinate encoding/decoding. `UiDocument` delegates through the common strategy while retaining shared source validation, mutations and commit ownership. This is not a claim that every container insertion family is a separate Strategy. The remaining insertion switch and typed document command conversion should only be revisited where actual maintenance benefits justify the risk.

## GoF pattern review

| Pattern | Participants / decision | Assessment |
|---|---|---|
| Adapter | `IRendererConnection`, `WslRendererConnection`, client `JsonLineRendererSession`: adapt process streams to the session interface; tests substitute in-memory connections. | Implemented with explicit target and adapter. |
| Facade | `RendererClient` exposes one request API and disposal, hiding WSL and JSON framing. | Implemented; public contract unchanged. |
| Memento | `SourceDocument` (originator), immutable reversible text deltas (mementos), `DocumentHistory` (caretaker). | Implemented; bounded retention since 0.29.0. |
| Observer | `SourceDocument.Changed` and workspace subscribers; .NET events provide attach/detach. | Existing idiomatic implementation; lifetime review still required. |
| Command | `RendererProtocol.handlers` maps method names to bound callable actions. | Lightweight command dispatch, not a full GoF command-object hierarchy. Document operations currently use direct mutations plus mementos, not command objects. |
| Composite | `DockNode` recursively represents tabs and split trees; traversal handles both through one node model. | Composite-style model, not a full leaf/composite polymorphic implementation. |
| Strategy | `ChildLayoutStrategy`, `PackingLayoutStrategy`, `ObjectLayoutStrategy`; `UiDocument` is the context. | Implemented for toolkit-specific child layout storage and fixed/grid metadata; broader insertion dispatch remains conditional. |
| Factory Method | `WslProcessFactory` centralizes creation of ProcessStartInfo; a delegate creates renderer connections. | Simple factory/factory delegate, not GoF Factory Method with polymorphic creators. |
| Singleton / global state | Native runtime initializes once in each disposable worker; workspace settings are loaded explicitly. | Do not add Singleton merely to centralize dependencies. |

## Other architectural changes

- Shared `SourcePaths.Comparer` removes path-policy coupling from projects, design audit, styles and workspace to the token graph; `ThemeTokenGraph.PathComparer` remains a compatibility alias.
- `AtomicFile` centralizes sibling-temp replacement for source and settings writes. Project and workspace storage retain their existing JSON serialization settings. No multi-file atomicity or crash durability is claimed.
- `JsonLineRendererSession` owns the serialization gate, connection lifetime and response envelopes. Native error messages do not tear down an otherwise healthy stream; malformed/EOF/canceled requests do. Disposed sessions cannot reconnect. No protocol/schema change.
- `RendererProtocol` owns scheduling of capture, focus probes and accessibility polling. `WidgetCatalog` owns registered types; `NativeStyleInspector` is read-only. Each can be tested with doubles without importing the GTK worker entry point.
- CI checks explicit dependency direction, feature organization, stable namespaces, centralized WSL construction, path identity and absence of direct GI imports from the extracted pure service modules.

## Remaining review work

This is an incremental engineering pass, with no intentional feature additions or new runtime dependencies. The C# form still uses a large partial coordinator, the SVG canvas and editor remain sizeable, and `UiDocument.Layout` still combines several layout families. `Renderer` retains document preparation, resource lifecycle, GTK creation, allocation, input and capture; further decomposition should follow verified native integration, not speculative rewriting. A full conversion to typed undo commands or every container insertion family is not claimed.

The existing project structure still has several files with related DTOs and helper types. They are not split solely for file size. Legacy naming, comment coverage, compressed statements and warning cleanup need incremental review on a compilable baseline. The engineering standards are a documented target and CI structural guard, not a guarantee of universal compliance.

Priority 9 should profile renderer request latency, full-document reparse costs, source-index refresh, undo memory, CSS graph work, image lifetime and cancellation using representative projects. Preserve visual fidelity and all source-safety behavior. Priority 0 Windows compilation and native GTK4/GJS qualification is still outstanding and should precede major performance changes.
