# Resource lifetime, architecture and engineering closure — 0.29.0

This release addresses Priority 4 of the revised roadmap, preserving the existing visual designer, project formats and renderer wire protocol. No new runtime dependencies have been added.

## Worker ownership and shutdown

- The primary GTK session admits requests under a lifecycle lock and serializes them through its existing single-request gate. Disposal atomically stops admission, cancels active and queued requests, waits for all admitted requests to finish their cleanup, and releases the connection, cancellation source and semaphore. Repeated disposal shares one task. Cleanup failures remain visible and prevent the same session from starting another worker.
- The WSL connection closes its input pipe first to allow the native worker, private D-Bus supervisor and Xvfb wrapper to exit normally. If the Windows process has not exited within four seconds, it requests process-tree termination and waits a further four seconds. A failure to stop is reported. Windows process termination alone cannot prove that every Linux descendant was reaped; verify WSL integration on the target machine.
- Native protocol closure stops deferred render/focus callbacks and terminates/reaps outstanding AT-SPI child readers, closing their temporary output spools. The GTK renderer clears native objects, providers and registered resources in its existing finalizer path.
- Shell stop writes the existing stop marker and tracks the asynchronous supervisor shutdown. A new nested Shell session waits for the previous stop. Window closing awaits pending Shell stops; a forced termination is attempted after the existing 12-second grace period. A failed stop retains its transport directory when process exit is not confirmed.
- Closing the main workspace stops new preview work, invalidates stale frames, cancels preparation and awaits primary renderer shutdown before releasing project resources and settings. Independent gallery shutdown awaits its requests. Project switching stops the previous renderer and Shell before releasing the old project lock and cache. Auxiliary preview/compilation operations and VM transactions are not forcibly interrupted; the user is asked to finish them before close/switch. The guest VM rollback policy is unchanged.

## Generated project resources

`ResourceGenerationCache` owns a set of unique compilation directories under the existing private local project preview directory. A failed or incomplete compilation does not replace the previous successful bundle list. Failed candidates are collected separately. A complete candidate is published atomically in memory; the previous generation becomes retired but remains on disk until no auxiliary consumer is active and the primary renderer has been retired if it may still use that generation. Collection is deferred during modal operations, active rendering, compilation and project transitions, and retried by project monitoring. Disabling automatic resources retires the current generation. A locked directory remains tracked for retry; a primary worker shutdown failure conservatively retains the project cache. No repository source file is modified by collection.

The idle collector is deliberately conservative. Cache size can temporarily exceed one generation while a preview holds an old snapshot or a file is locked. Abandoned private cache directories from a process crash are not automatically scavenged, since ownership of surviving WSL processes is not established. Do not delete arbitrary `preview-*` directories from another active session.

## Retention policy

| Buffer | Limit |
|---|---|
| Per-document undo and redo | 1,000 reversible deltas and 16,000,000 changed UTF-16 code units combined (about 32 MB of text payload, not a total managed heap limit) |
| Queued workspace diagnostics | 128 messages, oldest dropped with an overflow notice |
| Individual diagnostic | 8,192 characters plus a truncation marker |
| Workspace Output and gallery diagnostic text | 256,000 characters each |
| Problems list | 500 most recent entries |

History evicts complete oldest deltas so the remaining undo chain stays valid. An edit larger than the entire history budget establishes a new undo boundary; the actual edit and current document are retained. New edits discard the redo branch. The workspace emits a warning on the first eviction for a document until reload. Current text, dirty-state comparison, disk conflict detection, recovery snapshots and explicit save are unaffected. Full design audit reports can still be inspected and exported; the Problems list is only a bounded live summary. These are internal release defaults, not user-adjustable preferences.

## Architecture and standards

The new `ChildLayoutStrategy` is a GoF Strategy: the GTK3 packing and GTK4 object-layout implementations expose interchangeable layout wrapper ownership, grid field names and fixed translation encoding/decoding. The existing `UiDocument` context retains validation, complex-transform rejection and source commit responsibility. This targeted refactor does not attempt to convert every insertion branch or source mutation into a pattern object.

The lifetime coordinator, resource generation owner and bounded diagnostics helper separate new responsibilities. The architecture checker rejects discarded asynchronous disposal tasks, in addition to its earlier structural guards. The engineering standards describe these ownership and retention rules. Legacy formatting, full typed Command conversion, general layout-family decomposition and comprehensive analyzer cleanup are not claimed complete; they need a compilable baseline and specific justification.

## Verification

The packaging environment ran the existing runnable suites and new protocol/private-session lifetime checks: see `STATIC-CHECKS.txt`. The real Linux tests verify that both the direct child and private D-Bus session are gone after EOF and SIGTERM; they are not a Windows/WSL process-tree test. Seven new C# regression cases cover history, generation ownership, diagnostics, layout strategy equivalence, concurrent shutdown and cleanup-failure propagation. Run the full .NET 11 solution and Windows smoke tests, then the lifecycle checklist in `VERIFICATION.md`. Full native GTK4, actual Majoris Shell/GDM/VM and Windows runtime execution remain unqualified.
