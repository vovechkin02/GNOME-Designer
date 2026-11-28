# Verification checklist — 0.8.0

## Verified in source packaging environment

See `STATIC-CHECKS.txt` for the actual checks. Python, shell, JavaScript module, project/XML and JSON syntax checks passed, along with solution project-reference checks. The container does not have .NET 11 or PyGObject, so neither the C# build nor native GTK tests could run. No Windows or GNOME Shell session was available. The seven independent Shell supervisor/staging tests and two visual suite tests passed using ImageMagick and mocked native captures; these do not qualify actual GTK screenshot production.

## Windows and WSL acceptance

1. Run `powershell -ExecutionPolicy Bypass -File tools/build.ps1`. Confirm all 51 core tests pass and the solution builds without errors.
2. In Debian 13 WSL run `bash tools/install-renderers.sh` and `/usr/bin/python3 tests/test_renderer.py`. Confirm GTK3 and GTK4 capture, widget parent metadata, adapter substitution, disabled state, input, CSS ancestry, computed box metrics and native CSS tree dump.
3. Launch the app; open the sample gallery; connect GTK4. Follow the 0.8.0 docking acceptance below; verify persisted split proportions and floating bounds. Toggle split view.
4. Open an actual Majoris XML UI. Ctrl-click siblings, change a common margin, undo, wrap consecutive GtkBox children, drag a toolbox widget between siblings, and inspect the saved XML for preserved signals and resources. Test GtkPaned and GtkCenterBox in GTK4 and GtkPaned in GTK3.
5. Load a theme CSS; choose a rule, add a catalog property, use the color/font dialog, inspect candidate styles, and find token references. Verify native parsing diagnostics and compare preview with the GTK inspector. Save and compile an SCSS fixture. Test conservative numeric correction and undo.
6. Select GtkButton, GtkDropDown and GtkListView in the toolbox and use the state matrix and RTL. Compare toolkit/scheme variants using a widget available in both versions for toolkit comparison. Register a trusted compiled GResource and test a resource-backed image. Load `samples/design-adapters.json` using matching sample class names; confirm a substitution warning and preservation of original source.
7. Open an SVG, edit basic fill/stroke or geometry and verify the librsvg preview. Save a preview baseline, compare unchanged and changed frames, and review the accessibility warnings.
8. Follow the additional 0.4.0 Shell acceptance below in a compatible nested GNOME Shell 48 environment. Test GDM reference image viewing separately, then follow the 0.5.0 VM acceptance below.
9. Run `tools/publish.ps1` and optionally compile `packaging/GNOME-Designer.iss` with Inno Setup 6. Test installation on a clean Windows 11 machine; WSL/Debian dependencies remain a prerequisite.

Record Windows build output, native test results, target toolkit versions and observed rendering discrepancies. Do not mark features runtime-qualified based only on static checks.

## Additional 0.3.0 acceptance

- The original four-slot docking swap has been superseded by the 0.8.0 docking acceptance below.
- Edit a GTK3 GtkFixed child coordinate and GtkBox packing, and GTK4 overlay measurement and clipping. Test grid insertion after a spanning widget. Check that resizing and wrapping/unwrapping undo in one operation, and special wrapper contents are rejected.
- Inspect a nested widget with `window .group > button:hover` and conditional rules. Compare native CSS node diagnostics against GTK Inspector; verify computed padding and borders. Conditional and inherited candidates must not be interpreted as definitive cascade results.
- Install a trusted custom widget library with GI metadata; use its real namespace/version/class in a native manifest, connect, check toolbox and native properties, render and clear the manifest. Test the intended Majoris ImageKit and Media libraries separately; the sample manifest is illustrative.
- Run `/usr/bin/python3 tests/test_visual_suite.py`; then run the documented sample native screenshot suite with explicit baseline update, review images, repeat without update, and deliberately change a CSS value to verify failure and report output. Test the WinForms Visual QA commands as well.

## Additional 0.4.0 acceptance

- Run `/usr/bin/python3 tests/test_shell_session.py` (seven independent tests; mocks do not qualify GNOME runtime). Open the sample Shell CSS and start the integrated session. Confirm the native capture, hierarchy, selection bounds and read-only measurements correspond to the actual nested window. Test at different Windows DPI/zoom settings.
- Change a panel color using Edit style, confirm the unsaved preview changes and the original file remains unchanged, then undo/redo and save. Test a relative SVG and imported CSS. Submit malformed CSS and verify errors and previous accepted overlay behavior where St rejects it. Disable Live CSS, edit, manually apply, and freeze/unfreeze the displayed frame.
- Test scene transitions from overview to applications, calendar and quick settings; confirm the requested scene is visible. Enable Interact, hover and click a panel item, scroll, and disable Interact. Test leaving the canvas during a press; confirm no stuck buttons. Verify stale frames are not interactive. Capture a PNG and confirm it contains the nested desktop, not the Windows host.
- Select a trusted built Majoris extension for GNOME Shell 48, restart, inspect its actors and style them. Check copied extension and settings remain private to the preview. Verify the regular desktop settings and source files are unchanged. Confirm missing extension dependencies produce diagnostics.
- Stop, close the bound document, Save As, close the nested window, and exit the Windows application. Confirm the supervisor terminates the nested process and removes its temporary profile. Simulate an interrupted host/heartbeat and verify timeout/cleanup. Test missing Shell, non-48 version, root and missing Wayland diagnostics. A true runtime test is required before shipping.

## Additional 0.5.0 acceptance

- Run `/usr/bin/python3 tests/test_vm_preview.py` in Debian with `libglib2.0-bin` and ImageMagick installed; confirm all 12 tests pass including the real GResource round trip. The packaging environment passed 11 tests, skipped the real resource test (tools absent), and passed the existing seven Shell and two visual suite tests.
- Provision a snapshot-backed disposable Majoris VM using `VM-PREVIEW.md`. Verify incorrect UUID, missing opt-in config and wrong theme target reject guest operations. Confirm the WSL host theme and source files remain unchanged.
- Connect through an authenticated libvirt connection. Confirm the capture matches VM display 0 and Status reports the expected guest target and session. Test live refresh, freeze via Live capture, manual capture, PNG export and lost connection diagnostics. Check Windows DPI scaling.
- Use the example overlay in append mode. Bind an unsaved CSS document, use Edit style, stage it, restart GDM with no unsaved guest work, and visually compare. Stage another revision and verify no accumulation. Test replace mode separately with a complete known-good stylesheet. Test a resource member, confirm unrelated assets survive, and verify the original bundle hash after restore. Test a plain CSS target if used by Majoris.
- Manually log into a disposable guest account after a fresh GDM restart, invoke Lock screen and Wake, compare the real unlock UI. Check wrong or absent active session diagnostics. Verify a running Shell may retain its old resource after restore; reload it.
- Verify explicit restore, Disconnect, and expiry after host termination. Test timeout, external change conflict, backup retention, interrupted upload cleanup, guest reboot after lease expiration and recovery from a deliberately malformed stylesheet using a snapshot. Do not mark the GDM workflow qualified without actual VM execution.

## Additional 0.6.0 acceptance

1. Build with .NET 11 and run the 31 core tests. The 10 new SVG cases cover path command normalization and errors, anchor edits, exact Bézier subdivision, elliptical arc subdivision, affine transforms, viewport mapping, shape conversion, path extension, and copy reference reconciliation.
2. Open `samples/vector-editor.svg` and Resources > Open SVG Designer. Verify native preview, tree selection, zoom/pan, snapping and approximate outlines over the transformed group. Disable WSL temporarily and confirm geometry-only fallback is labeled.
3. Draw each primitive and a mixed path; finish multipoint paths with Enter. Extend the path with line, cubic, quadratic and arc segments, then close/reopen. Switch to Nodes and drag each anchor/control; edit coordinates and arc flags/radii numerically. Split a curve and an arc; appearance should remain stable. Undo and redo after each gesture.
4. Draw inside a selected transformed group. Move and resize a shape, rotate around its geometry bounds, convert a rounded rectangle to a path, duplicate an ID-bearing group, inspect local references, reorder, group/ungroup a plain group, and test XML copy/paste. Confirm source-only changes remain unsaved until Save and undo preserves prior text exactly.
5. Test nonzero viewBox origin, letterboxing, `preserveAspectRatio="none"` and `slice`, negative coordinates, relative shorthand, multiple subpaths, physical viewport units and unusual sizes. Test relative raster asset staging and original source preservation. Native render is authoritative; record overlay mismatches with CSS geometry, nested viewports and masks as unsupported.
6. File > New SVG; save to a new file, reopen and export PNG. Verify zoomed view does not affect export dimensions, close the modal while rendering, and ensure temporary sibling files are removed on success/failure. Verify regular image/font preview is unchanged.
7. Run `/usr/bin/python3 tests/test_svg_preview.py` in Debian with librsvg2-bin. These native smoke tests do not exercise the C# renderer transport or WinForms interaction.

## Additional 0.7.0 acceptance

- Run the 41 C# regression cases. The 10 new cases cover lexical masking and source offsets, variants and transitive dependencies, missing/ambiguous/cyclic references, cross-file rename and import resolution, namespace separation and collisions, unsupported syntax rejection, batch editing and alias creation, color/contrast, stale document snapshots, scope discovery and external disk conflicts.
- Open the sample token repository and follow THEME-TOKENS.md. Assign Shared/Light/Dark files, inspect aliases and dependents, compare contrast, rename a token, synchronize its counterpart, undo/redo and review each affected file. Verify cancel leaves the files unchanged and Apply opens dirty documents without saving. Save and reopen only after reviewing all sources.
- Test malformed CSS, missing imports, quoted token-like text, Sass namespaces/interpolation and name collisions. Verify unsafe renames are rejected and unsupported expressions remain unresolved.
- Load the intended GTK entry stylesheets and enable preview variant filtering. Verify the light/dark native previews and comparison use the expected provider lists, including unsaved direct CSS. Save imported files and compile SCSS as required. Test GTK3 and GTK4 separately; no native runtime claim until verified.

## Additional 0.8.0 acceptance

- Compile and run the 51 core regression cases. The 10 new docking cases test default grouping, ordered tab insertion/merge, nested splits and pruning, document protection, floating split trees and restoration, auto-hide/hidden state, persistence, corruption rejection, legacy migration and 500 seeded transitions. Run the optional `tools/build.ps1 -WorkspaceSmoke` in an interactive Windows desktop session.
- Drag Toolbox before/after Project; move it into the Outline group, then move the entire group. Check the tab insertion marker, compass, outline and correct selected tab. Split beside Properties on all four sides; split beside the central document and at each outer workspace edge. Check empty groups collapse. Try dropping on the document center and splitting a singleton against itself: no change. Cancel a drag using Escape, right-click and loss of capture.
- Float one tab and an entire group; dock a third tool into the floating window, split it, reorder it, and dock it back to the main window. Close a floating window and verify its tools return. Test overlapping floating windows, dragging across Windows monitors and dropping outside all windows. Confirm docking does not interfere with existing GTK toolbox-to-preview and outline drag operations.
- Auto-hide each tool at each edge, check strip labels, hover delay, click and keyboard focus, flyout dismissal, pin and context menus; test PropertyGrid modal editors from a flyout. Hide tools and restore via Workspace > Show tool. Restore all, reset, and verify source text, unsaved changes, selection, scroll state and preview remain intact. Check split source/preview while moving tools.
- Resize splitters using mouse and keyboard and resize the main window. Restart with nested splits, floating windows, different selected tabs, hidden and auto-hidden tools. Verify proportions, tab order and monitor bounds. Remove a monitor and test off-screen recovery. Test 100%, 150% and mixed monitor DPI. Try invalid or unsupported-version layout JSON and a legacy 0.7.0 settings file (back up user settings before doing so). Verify reset does not alter non-layout preferences.
- Close the application with an unsaved document, cancel close and confirm floating windows and controls still work; then save/discard and close. Verify the layout survives restart and the renderer/session cleanup still runs. Test GTK, Shell and VM previews while changing layout. Record native WinForms failures, focus issues, visual guide placement and mixed-DPI discrepancies before calling the feature qualified.
