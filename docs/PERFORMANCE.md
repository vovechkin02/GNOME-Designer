# Performance and refactoring — 0.25.0

The goal of Priority 9 is faster existing visual workflows, not fewer features or lower-quality previews. This pass keeps .NET 11, WinForms, the existing GTK/WSL wire protocol, the original source formats and all native screenshot dimensions. No additional runtime dependencies are introduced.

## Implemented hot-path changes

| Area | Previous cost | New implementation and safety |
|---|---|---|
| Undo/redo | A full prior string for every source change | One reversible contiguous text delta (common prefix/suffix removed). Exact UTF-16 restoration is retained within the available history. Since 0.29.0, history is explicitly bounded; see [LIFETIME.md](LIFETIME.md). Whole-document replacements can still be large. |
| Widget identity | Enumerate the complete XML tree and search its list on every key lookup | Lazy document-owned ordered object index plus element-to-index dictionary. LINQ to XML change notifications invalidate the index, including external in-memory element edits. Keys retain preorder semantics. |
| Source checks | Allocate a new byte array for every external-change check; recompute SHA-256 on each recovery snapshot | Pooled 64 KiB streaming byte comparison (still checks exact content, not just timestamps); cached fingerprint invalidated on save/reload. Save encodes into a single destination array with the original preamble. |
| CSS parsing | Repeated rule parsing, repeated provider syntax parsing and selector parsing | Exact-text rule cache, bounded 32-entry/2,000,000-source-character syntax cache, per-index selector cache and per-resolution declaration expansion reuse. Provider ordering and imports are rebuilt on every pass. Import contents are re-read, and unsupported expressions remain uncertain. |
| Template discovery | Parse candidate template XML twice | Parse once and use the same parsed tree for toolkit selection. Preview preparation works on copied path/text snapshots off the UI thread; cancellation is checked between files and CSS sources/rules. |
| Resource references | For each source, search for each known URI three times | Shared prefix trie for exact quoted and XML-delimited URIs. Preserve discovery order, exact delimiter matching, duplicate elimination and direct `resource://` references. |
| Repository explorer | Enumerate the repository again after discovering resources | Reuse the already discovered file inventory, retain folders-before-files ordering and skip generated/linked paths according to the index. |
| Recovery persistence | Serialize the complete recovery signature on every timer tick | Compare immutable draft records and the profile signature first. The persisted JSON schema, recovery text and explicit save workflow are unchanged. |
| Renderer catalog | Repeat GType property queries and metadata construction | Worker-local property map and catalog, invalidated at trusted registration. Native state values remain live. |
| CSS node inspection | Query the same parent/ancestor repeatedly across widgets | Single-frame node cache shared across the capture; sibling diagnostics and subsequent frames remain independent. |
| Preview canvas | Decode identical PNGs and sort all hit-test candidates | Reuse identical image content; atomically replace images only after successful decoding; linear smallest-area hit test with later-widget tie breaking. |
| UI scheduling | Repeated posted refreshes and stale preparation | Coalesced posted refresh with list/tree repaint batching; stale preparation cancellation; discard stale results before applying them. Renderer disposal cancels pending requests and resets the transport safely. |

The syntax cache is deliberately bounded by both entry count and input text length; total managed memory also includes syntax objects, current source and active cascade snapshots. It is not a disk-content cache: exact content is always checked before reuse. Neither CSS nor template cancellation interrupts an individual synchronous parse or a blocking filesystem read. Native capture already in progress is allowed to finish after an edit to avoid restarting a valid worker; its stale result is discarded. Disposal cancels in-flight and queued transport operations, which may terminate the worker.

## Verification and profiling

Run ordinary regressions first:

```powershell
powershell -ExecutionPolicy Bypass -File tools/build.ps1 -WorkspaceSmoke
```

Run opt-in core workloads on the target system after a Release build:

```powershell
dotnet run --project tests/GnomeDesigner.Tests -c Release --no-build -- --performance
```

The harness compares legacy-equivalent widget lookup, resource-reference matching and cold CSS index construction with the indexed/warm paths. It prints elapsed time and current-thread managed allocated bytes; a separate history workload reports retained text characters (not a heap-size estimate). The results of each compared workload must match. It is diagnostic, not a CI timing gate. Repeat on the same machine, warmed up and without other heavy processes; the microbenchmarks do not measure complete WinForms, WSL or GTK rendering latency.

The independent Python tests are deterministic work-count checks, not timing claims:

```bash
/usr/bin/python3 tests/test_renderer_performance.py
```

For the 60-child synthetic hierarchy in the test, shared CSS node queries fall from 180 to 62, with the same returned ancestry. Repeated GType property retrieval queries each type once per registration generation. These tests use API doubles; native GTK4 needs target verification.

## Remaining work

- Compile .NET 11 and run all C# and Windows smoke tests; run the benchmark harness on Windows and retain a baseline.
- Profile real Majoris repositories, large XML/CSS documents, native GTK4/libadwaita and Shell/VM frames. Verify renderer input latency, mixed-DPI painting, memory and long editing sessions.
- Repository discovery still executes synchronously; large individual source parses and native rendering can dominate latency. A future profiling pass should determine whether incremental repository indexes, virtualized explorer trees or a transport binary-frame path are warranted. Do not reduce rendering fidelity or property evidence to improve benchmark scores. The separately documented 0.29.0 history retention policy bounds memory, not benchmark results.
