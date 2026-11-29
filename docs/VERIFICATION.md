# Verification checklist — 0.29.0

## Verified in source packaging environment

See `STATIC-CHECKS.txt` for the actual checks. Independent tests and native GTK3 ABI fixtures passed as listed there. The packaging environment lacks .NET 11, PyGObject, GTK4 and the Majoris native libraries; the C# build, Windows UI, PyGObject protocol and actual Majoris native rendering are not qualified. An attempted ImageKit qualification produced explicit startup failures because PyGObject is absent. No Windows, GNOME Shell or provisioned VM session was available.

## 0.29.0 lifetime acceptance

- Run all 200 registered C# cases (seven new lifetime cases), including concurrent disposal, failed cleanup propagation, history eviction/oversized edits, generation publication, diagnostics and toolkit Strategy equivalence.
- Start native GTK preview; close during rendering, reconnect repeatedly, close with queued input, and switch projects after a render. Confirm the UI waits for its owned worker, no stale frame applies and private WSL/Xvfb/D-Bus processes terminate. Auxiliary operations and VM transactions must complete before closing or switching.
- Compile resources repeatedly, force a failed compilation, and compile while a gallery or comparison owns an earlier snapshot. Confirm previous successful bundles remain usable, retired directories disappear after consumers release them, and no source files or unrelated directories are removed.
- Start/stop/restart nested Shell repeatedly. Confirm the previous supervisor has completed before a new one starts, and closing awaits pending stops. Confirm native helper processes and temporary transport files disappear. Test forced-termination and locked-file failure diagnostics without claiming cleanup success.
- Make more than 1,000 edits and exercise a large replacement; verify retained undo/redo, eviction notice, unchanged saved-state and disk conflict behavior. Flood Output and Problems; verify the limits and full report export separately.
- Four new Python checks passed: two protocol closure cases using doubles and two real Linux private D-Bus/child process shutdown cases. See STATIC-CHECKS.txt. .NET 11 compilation, C# tests and Windows/WSL/GNOME Shell qualification were not run in the packaging environment.

## 0.28.0 desktop layout acceptance

- Nine new JavaScript tests exercise the versioned contract, temporary revisions, rollback, production startup and reference fixture using API doubles. One additional Python test covers scoped transport cleanup. All previously runnable suites passed; see STATIC-CHECKS.txt for totals. Four C# tests added (193 registered), not executed here.
- Use the cooperating fixture and all five category tabs, preview without saving, restore, save explicitly, restart and verify source values are loaded. Check external edits and invalid values. Verify no host desktop changes. Confirm native St allocations in GNOME Shell 48.
- Integrate the production extension with the runtime and its existing visual layout code as documented in DESKTOP-LAYOUT.md. Production source was unavailable and was not modified; native runtime qualification and Windows compilation remain outstanding.

## 0.27.0 document and configuration acceptance

- Run all 189 registered C# regression cases (eight new), then the Windows workspace smoke test. The new cases exercise lexical scalar/structural preservation, reference renaming and rejection, typed references, anchor geometry and profile isolation/round trips.
- Open the identity sample, review and rename the adjustment, number and label. Verify translated text, comments, quotes and reference updates; undo each rename. Reject duplicate IDs and stale/external file changes. Inspect external consumer warnings and confirm no code changes occur.
- In GTK4 render the existing constraint sample. Drag edges and centers, preserve gaps or align, replace a single existing equality, reject mixed axes and stale frames, and verify undo and native layout after rendering at both display scales.
- Save distinct preview profiles, export/import them into a trusted repository with matching paths, reject traversal and missing assets, and confirm native trust is not imported. Load native controls and Shell extensions in one project, switch to another, return and explicitly authorize or decline; verify no cross-project registration leakage. Check project restart and persistence.
- Native GTK3 representative rename fixture passed (object reference, binding, mnemonic and size-group semantics). No .NET or GTK4 execution was performed in the packaging environment.

## 0.26.0 theme package acceptance

- Nine new independent/native GTK3 tests passed; real sassc compiler test skipped because it is unavailable. GTK3 C ABI confirms private native theme selection, restoration on fresh widgets, and imported unsaved source color and provenance. Six C# tests added; total 181 registered, not executed here.
- Open `samples/theme-project` using File > Open repository. Configure the theme package, select its GTK3/GTK4 bases, open demo.ui, edit shared/colors.css without saving and verify both toolkits/variants. Use the package validation and compare GTK3/GTK4 commands. Open the Shell entry in an actual private GNOME Shell session; verify imported edits and undo. GDM remains explicit VM staging.
- Change the GTK4 preview.scss row to Overlay; modify _tokens.scss and verify native preview with sassc installed. Save neither file during the check. Confirm parser errors and missing/cyclic imports are reported. Verify the source files and host GTK settings are untouched. Test project switching and profile persistence. Use a complete actual Majoris theme for final qualification; the sample is deliberately minimal.
- Compile and run Windows tests, full PyGObject renderer suite and GTK4/libadwaita qualification before release. See THEME-PROJECT.md for known limitations.

## 0.25.0 performance acceptance

- The packaging environment passed 136 automated tests with three native GResource tests skipped. This includes three deterministic renderer metadata work-count tests using API doubles, and the existing native GTK3 ABI fixtures. See `STATIC-CHECKS.txt`.
- Eight new core regression cases cover compact history, byte-exact external changes, mutable XML index invalidation, CSS caches and import refresh, resource matching, cancellation and renderer disposal. All 175 registered C# cases remain unexecuted here because .NET 11 is absent.
- Run the opt-in workload harness after the Release build: `dotnet run --project tests/GnomeDesigner.Tests -c Release --no-build -- --performance`. Record elapsed time and allocations on Windows. It is not a CI timing gate. See `PERFORMANCE.md` for scope and caveats.
- Stress live source editing, renderer switching/closing, undo/redo, large resource repositories, repeated hover/focus and identical-frame redraws in native GTK3/GTK4. Confirm no stale frame applies and no input ordering or source fidelity regressions occur.

## Windows and WSL acceptance

1. Run `powershell -ExecutionPolicy Bypass -File tools/build.ps1`. Confirm all 200 registered core tests pass and the solution builds without errors.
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

## Additional 0.9.0 acceptance

- Build and run all 64 C# cases, including 13 new cases for grid placement/collision/track operations, bound layout metadata, fixed coordinates/complex transforms, named slots and relocation, stack/notebook pages, reparenting and stale revisions/toolkit inference. Run the optional Windows workspace smoke test as before.
- Run `xvfb-run -a /usr/bin/python3 tests/test_gtk3_layout_builder.py`. This representative native GtkBuilder fixture test passed in the packaging environment; it does not compile or run the C# editor. Run `tests/test_renderer.py` in Debian with GTK3/GTK4, libadwaita, PyGObject, Xvfb, xdotool and ImageMagick. Both native worker tests now render their respective sample and check fixed child geometry and mapped grid/notebook content.
- Open both sample fixtures with their matching toolkit. Drop onto a grid; click a vacant logical cell, change row and column spans, attempt an overlap, and confirm cancellation leaves source unchanged. Alt-drag an existing direct grid child and confirm the desired cell, including negative coordinates and values outside the bounded logical overview. Use numeric child fields for an intentional overlap. Insert/remove a row and column before, through and after spanning widgets; verify rejection when a one-track child would disappear and single-step undo/redo. Test malformed and bound layout fields.
- Drop into GTK3 Fixed/Layout and GTK4 Fixed; Alt-drag the direct child at multiple zooms and inspect X/Y. Confirm bottom-right resizing is a size request rather than a fixed allocation. Test integer translations, complex transforms, bound attributes, negative coordinates, margin/padding offsets, cancellation, stale frame and keyboard focus. Verify changing XML during render invalidates visual editing until the new frame arrives.
- Insert into supported header, action, overlay, center, paned, split, toolbar and row slots; relocate a selected child to a free slot, reject occupied slots, and test repeatable slots. Reparent to a grid/fixed/named container, verify IDs, signals and subtree data remain intact and incompatible layout data is not carried across parents. Check direct typed and property-backed forms separately. Verify incompatible navigation/preference types are rejected. Check Shift-targeted drops and horizontal/vertical sequence order.
- Add named stack pages and edit metadata through Outline; add notebook pages and change their tab labels. Reorder/delete an ordinary notebook page and confirm its paired tab follows. Check undo/redo, existing comments, templates, explicit GTK requirements, legacy `.glade` files and runtime GTK warnings. Exercise native preview interaction to switch pages. Use source mode for unsupported or dynamically constructed layouts.
- Inspect fixed placement and sequence guides on 100%, 150% and mixed-DPI monitors, RTL and nested containers. Verify source modifications remain unsaved until Save and are persisted/reopened correctly. No C# or Windows runtime qualification is claimed by the packaging checks.

## Additional 0.10.0 acceptance

- Run `xvfb-run -a /usr/bin/python3 tests/test_gtk3_css_cascade.py` (actual GTK3 ABI), `python3 tests/test_css_staging.py` and the core test harness. Verify equal-priority later provider wins, higher priority beats earlier/later specificity, and imported native provenance is returned on GTK3 with tracking enabled.
- Open `samples/cascade/preview.ui` and load base then override. Inspect the target button; confirm native color and modeled ranks reflect provider order. Move or change priority, rerender, and check the result against native values. Toggle variant filtering and verify excluded sheets do not appear.
- Verify imported locations, grouped selectors, selector tuple specificity, source order, structural selectors, shorthand/longhand precedence, ancestor inheritance and conditional/unsupported diagnostics. Verify source navigation and exact value edits, undo, external-change conflicts and imported unsaved-buffer rejection.
- Confirm native GTK3 source sections map to loaded entry and imported files and navigate to the correct line. Confirm GTK4 does not claim native provenance. Compare native diagnostic output with GTK Inspector. Run `tests/test_renderer.py` on the target runtime; the packaging environment lacks PyGObject and GTK4.
- Verify the WinForms inspector with large themes, high DPI, stale preview revisions, unsaved CSS, multiple imports, invalid stylesheets, native parse diagnostics and repeated render/selection changes. C# build and Windows UI runtime qualification are outstanding.

## Additional 0.11.0 acceptance

- Build the .NET 11 solution and run 81 registered C# cases, including seven new accessibility and quality cases. Verify GTK3/4 source property edits, single label relations, preserved translations/bindings/comments, stale rejection, undo, opaque color parsing, contrast thresholds, source/native findings and display metadata. No C# tests ran in the packaging environment.
- Run `python3 tests/test_preview_quality.py` (five cases) and the two GTK3 accessibility ABI runs in CI at 1× and 2×. These independently check quality gates, non-replacement of reviewed baselines, ATK names/descriptions/roles, focus, native logical and physical dimensions and text DPI. Run `tests/test_renderer.py` and the six-case `samples/quality-suite.json` against the actual installed PyGObject GTK3/4 worker; inspect its reports and captures.
- Follow ACCESSIBILITY-QUALITY.md. Edit a label and description, create/remove a relation, test a binding and multi-target relation, save and reopen, verify original source behavior and undo. Confirm GTK4 source hints are labeled, not native names. Test an unnamed icon button, intentionally ellipsized label, disabled control, focus delegation and hidden widget. Review contrast estimates with both native and unknown backgrounds; use manual color pairs for alpha/gradient cases.
- Test forward and backward focus in the canvas, overlay on/off, actual theme focus visibility and trace reset after full render. Test the audit double-click and report export. Verify stale previews cannot be used as current native evidence.
- Render at 1× and 2× with identical logical size. Confirm screenshot resolution doubles, selection/resize/move handles stay aligned, and pointer hit testing/keyboard forwarding are correct. Compare 100%, 150% and 200% text DPI, high contrast, light/dark, RTL and compact sizes; verify actual scale/DPI metadata, native text changes and size expansion diagnostics. Test scale toggling during document edits, existing Shell and VM canvases, and 100%, 150%, 200% Windows monitor scaling. Review the four-way comparison and run the six-case automated suite on Debian 13.

## Additional 0.12.0 acceptance

- Run `python3 tests/test_native_controls.py` (eight independent cases). Then run the .NET 11 build and core tests (84 registered) on Windows.
- Install matching ImageKit/Media GTK typelibs and the GtkBuilder-compatible Toolbar library per `NATIVE-MAJORIS-CONTROLS.md`. Review/compile the optional upstream patch; run Majoris Theme tests separately.
- Run the nine-case `tools/qualify_controls.py` suite with the real installed libraries, and separately with the actual Majoris light/dark CSS. Review every PNG and verify the report contains native property metadata, GTypes, positive allocations and correct scale. Do not infer native runtime qualification from mocked report tests.
- In Windows configure each profile individually, open its fixture, inspect native origin and values, edit visual properties, undo/save and reopen. For Toolbar insert/reorder/reparent controls and inspect source XML. Confirm clearing native registration removes its toolbox entries and missing libraries report errors without substitutes.
- Test normal, light/dark, RTL and high-DPI previews. ImageKit synthetic content should disappear when the opt-in sample mode is disabled on a normal document. Confirm idle Media does not attach a session or start playback.


## Additional 0.13.0 acceptance

- Install Inkscape and run `python3 tests/test_svg_boolean.py`. Verify six independent cases (input restrictions, four Boolean masks, transformed operands, curved results, holes, empty result). These do not test Windows transport. Run the 97-case .NET 11 core harness including thirteen new SVG cases.
- Open `samples/vector-advanced.svg`. Ctrl/Shift-click to toggle, drag empty space to marquee select, and verify selection count/tree highlight. Move and resize multiple shapes, rotate and delete, undo each edit once. Verify alignment and distribution with the transformed lower group, and numeric geometry bounds including negative positions.
- Select the two overlapping upper-left shapes and perform each Boolean operation, undoing between operations. Verify lower-object paint and unaffected XML, empty intersections, rejection of open paths and ID references, missing Inkscape diagnostics, and rejection of a result after modifying the source while a job runs.
- Edit both existing gradients, including transformed or non-zero-viewBox geometry. Select overlapping handles from the dropdown; drag endpoints, center, radius, focus and stops. Add/remove stops, change stop color and opacity, and undo. Verify shared definitions update all referencing shapes, newly created gradients have unique IDs, and degenerate or inherited gradients fail safely. Native librsvg is authoritative for paint.
- Verify gestures and property editing at 100% and 200% Windows DPI, canvas zoom levels and snap settings. Save and reopen the asset; confirm the source still contains vector geometry. The Windows build and these interactions remain unqualified in the packaging environment.

## Additional 0.14.0 acceptance

- Run all 105 core cases including eight new specialized layout cases; verify native unequal and RTL homogeneous span mapping, spacing-gap fallback, stale parent/position rejection, custom scalar property range/read-only/bound protections and atomic undo.
- Run `python3 tests/test_layout_metadata.py`, `python3 tests/test_native_controls.py`, and `xvfb-run -a python3 tests/test_gtk3_layout_builder.py`; the last checks actual GTK3 Builder, Frame/Expander labels, Notebook actions, Assistant page metadata and native unequal/RTL geometry. Run `tests/test_renderer.py` with both toolkits in Debian 13 to exercise actual grid evidence and RTL.
- In the two specialized sample UIs, add/move label/content and notebook action slots, reject occupied slots, try adding popovers and creating Assistant pages, test undo/save/reopen. Test Carousel and WrapBox order, BreakpointBin content with a preexisting breakpoint and Flap content/sidebar/separator. Test legacy HBox/VBox packing.
- Drop at an empty grid intersection and inside unequal cells at 100% and 200% native scale, then RTL and at different canvas zooms. Confirm initial suggestion and collision rejection, spacing gaps and non-fill fallback; Alt-drag spans without losing their original size.
- Register an installed trusted custom layout manager and widget through a GI manifest; use an existing explicit `<layout>` child, verify native manager type/child type and scalar fields, edit within/outside native ranges, try a bound field, change source during preview and confirm stale evidence cannot apply. Verify unsupported manager/property insertion remains XML-only. No actual GTK4 custom library was available in the packaging environment.

## Additional 0.15.0 acceptance

- Run all 113 core cases, including eight new advanced CSS cases; verify negation specificity, hidden siblings, border-image reset, elliptical radii, transitions, variable scope and cycles, named-color import order, and UTF-8 section navigation.
- Run `xvfb-run -a /usr/bin/python3 tests/test_css_nodes.py` and `xvfb-run -a /usr/bin/python3 tests/test_gtk3_css_cascade.py`.
- In GTK3 and GTK4, open the cascade sample and load `samples/cascade/advanced.css`. Inspect the native node tree; choose a visible internal label or slider, inspect its matched selector, return to widget mode, and confirm the native values tab still refers to the original widget. Unsupported dump formats must show a diagnostic and leave widget mode usable.
- In GTK 4.16+, load `advanced-gtk4.css` and compare resolved expressions with native computed values; compare ancestor alias capture, local overrides and fallback. Verify no GTK3/older GTK4 custom-property claims.
- Confirm native named colors and GTK3 exact same-line section navigation with multibyte characters. A changed or rewritten line must navigate only to the line start. Verify edited source remains undoable and stale source is rejected.


## Additional 0.16.0 acceptance

- Run all 116 core cases, including three new native accessibility protocol/pixel-mapping cases. Run `tests/test_advanced_quality.py` and `xvfb-run -a /usr/bin/python3 renderers/private_session.py /usr/bin/python3 tests/test_gtk3_atspi.py`.
- On Debian 13 install the updated dependencies; run `samples/advanced-quality-suite.json` using the visual suite. Confirm both actual names in each toolkit's AT-SPI report; missing/partial bus results must fail rather than using source hints. Try a missing-name requirement and confirm the baseline remains intact.
- Open each accessibility fixture, inspect the native AT-SPI tree and verify name, role, relations, states and actions without invoking actions. Double-click a uniquely mapped ID, confirm unmapped internal nodes do not select unrelated widgets; export JSON. Close and reopen workers and verify no host accessibility tree is returned.
- Load `samples/focus-indicator.ui` and `samples/focus-indicator.css`; measure focus twice. Compare actual before/after images and verify the perimeter evidence. Run `samples/focus-quality-suite.json` with explicit baseline update, then deliberately weaken the ring and confirm a quality failure protects the reviewed baseline. Inspect animation and geometry-change caveats.
- Use the rendered pixel contrast sampler with black/white and known colors; verify 21:1 for black/white, letterbox rejection, fit and physical 1:1 scrolling, and no ratio for nonopaque samples.
- Install optional Sway and grim. Run the fractional qualification suite as an ordinary WSL user against the saved GTK4 sample; verify 640×480 logical captures at 800×600, 960×720 and 1120×840 physical sizes and actual native scale evidence. If a protocol/backend is unsupported it must report unavailable or fail, never claim a native scale from a resampled X11 image. The Wayland backend was not available in the packaging environment.

## Additional 0.17.0 acceptance

- Open `samples/project-resources` as a repository and verify the literal Meson source directories, manifest alias paths, source UI and references.
- Enable automatic bundle compilation, native font and icon loading; select `MajorisSample` as the icon theme and open `data/window.ui`. Verify both icons render and the resource picker and native icon picker edit the selected scalar property.
- Edit manifest entries, undo/redo, save and verify automatic generation replacement. Break a dependency and confirm the previous valid bundle remains active.
- Close and reopen the repository, check saved profile and tab order; recover a draft after terminating the process without saving. Change the source externally and confirm the recovered conflicting draft opens as a separate unsaved file.
- Run `python3 tests/test_project_resources.py` in WSL; confirm the native GLib bundle round-trip is not skipped. Run the .NET 11 core harness and the WinForms smoke test before claiming full runtime qualification.


## Additional 0.18.0 acceptance

- Run `/usr/bin/python3 tests/test_design_templates.py` and `xvfb-run -a /usr/bin/python3 tests/test_gtk3_design_templates.py`. The nine independent cases cover nesting, repeated IDs, companion object references, native precedence, conflicts/cycles, direct and lookup bindings, unsafe values and XML guards. The real GTK3 C-ABI fixture confirms independent adjustments and bound label text after expansion.
- Build with .NET 11 and run all 127 registered C# cases; the five new cases cover sample data, discovery using unsaved source, breakpoint and constraint transactions, and stale-source protection.
- Open `samples/template-project` as a repository. Open `window.ui` under GTK4; use View > Inspect template definitions. Confirm both instances and their nested badges render without application code, and that selecting the first/second source instance does not select the wrong object. Toggle expansion off; verify a diagnostic, then restore. Edit a template draft and confirm both instances update without saving. Open `status-card.ui` directly to edit the original internal widgets.
- Use View > Design-time sample values on `status-card.ui`, add `entry.text`, enable binding simulation, and verify `summary` reflects the sample. Delete the override and disable simulation; verify the original XML is unchanged. Restart and confirm repository-specific samples restore. Test unsupported custom expressions with explicit target overrides.
- Select `popover` in the outline of `window.ui`; use Show selected popup / dialog, clear, and test Interact. Select standalone `dialog` and verify the host/close lifecycle. Separate popup bounds may be absent or clipped, so visually inspect the full capture.
- Open `responsive.ui`, select the window and use Layout > Responsive preview size. Compare 400-ish and 800 logical pixels; confirm the label/orientation changes and `current-breakpoint` observed property where exposed. Edit the condition and setter, confirm the source changes and undo restores it. Run `tests/test_renderer.py` for native GTK3 and GTK4 template/binding/popup cases and the GTK4 breakpoint case.
- Open `constraints.ui` as a source editor fixture, select the manager, add/edit/remove equations and verify existing guides/other entries survive. A compatible widget host is necessary for native constraint layout; test against the real target's compatible container and record GTK diagnostics. The example GtkBox host is not runtime-qualified. Do not infer solver correctness from the editor tests.
- Confirm `.ui` sources are only saved on explicit Save. Test stale revisions, unresolved template classes, duplicate definitions, recursive expansion, unsupported object properties and native registry precedence. Confirm native worker restarts after errors where required.


## Additional 0.19.0 acceptance

- Build with .NET 11 and run all 139 registered core cases, including 12 new cases for scalar/flag types, catalogs, structured value parsing, keyframe transactions and stale offsets. Run the Windows smoke test with `tools/build.ps1 -WorkspaceSmoke`. Native GTK3 parser fixtures pass separately; they do not execute C#.
- Connect GTK3 and GTK4; select writable Boolean, integer, floating, enum, deprecated and flag properties; verify actual property types, checkbox, spinner limits, exact 64-bit value validation, cancellation and undo. Verify complex/bound values stay read-only. Test GTK icon browser and a project resource through the property ellipsis, including unavailable WSL and resource errors.
- Open the sample UI/CSS. Edit a gradient, move stops, add a stop, use an alpha color, cancel a symbolic-color replacement, edit radial shape, insert/reorder shadow layers, change padding, border styles, radii and font. Verify native sample warnings, apply one change, undo/redo and reopen the source. Confirm opening and accepting unchanged existing values does not reformat them. Check longhand delay/play state and conservative shorthand restrictions. Test source-only variable and function cases and duplicate declarations.
- Open the keyframe workspace, select an existing block, add a frame at 25%, edit opacity, remove the frame, use local undo/redo and cancel. Repeat and apply; one global undo should restore the original stylesheet. Render 0%, 50%, 100% in GTK3/GTK4 and compare actual screenshots with expected keyframe values. Inspect native parsing errors; paused sample accuracy and WinForms interaction are still unqualified.
- Use St/Shell and GDM/VM style editors with a compatible visual field, then apply through their existing native preview workflows. Confirm catalog switching and that GtkButton samples are not shown as evidence for St. For SCSS use the existing separate compilation path.

## Additional 0.20.0 acceptance

- Build and run all 149 registered core cases (10 new design-audit cases). Run the Windows workspace smoke test. The new cases cover policy defaults and persistence, severity and exceptions, chrome source constraints, context menu and dock rules, literal source preservation, variant isolation, native GTK and Shell evidence, repository discovery, batch staging, stale/invalid sources.
- Open `samples/design-system`. Audit repository and inspect intentionally inconsistent primary tokens, font, spacing, radius, duration, headerbar request, window control layout, icon attribute and dock dimensions. Check that no automatic fixes are offered for geometry, controls or icon removal. Review different context-menu padding and button values between app-a and app-b. Assign separate variants and verify comparison isolation.
- Configure severity and a reasoned exception, cancel changes and verify original settings remain; apply and verify the policy survives restart and switching repositories. Test invalid scales, malformed color and invalid exception fields. Check that workspace defaults remain separate from a project override.
- Select fixes in multiple files, review before/after, change a file externally, and verify the entire selected batch is blocked before source edits. Rescan and stage; verify each source is dirty, on-disk bytes unchanged, individual undo works, saved files retain comments and bindings, and external save conflicts are refused. Test malformed XML, Sass, expressions and linked/build-output exclusions. Verify JSON report and navigation to reviewed locations.
- Open app-a/window.ui in GTK3 and load app-a/style.css. Render at standard text scale; inspect native design compliance and verify logical headerbar evidence. Increase text scale and verify chrome geometry findings are skipped. Verify the selected native preview remains current. Use the integrated Shell preview with trusted Majoris dock extensions to check visible named dock actors; confirm no claim about unmapped actors or texture dimensions.
- Run `xvfb-run -a /usr/bin/python3 tests/test_gtk3_design_policy.py`. The two fixture tests passed in the packaging environment (real GtkBuilder and allocation evidence, representative corrected CSS parser acceptance); neither compiles nor executes the .NET rule engine. No target Windows, GTK4/PyGObject or GNOME Shell runtime verification is claimed.

## Additional 0.21.0 acceptance

- Build and run all 154 core tests on Windows. Run `python3 tests/test_gallery_samples.py`, `xvfb-run -a /usr/bin/python3 tests/test_gtk3_gallery.py`, and `python3 tests/test_gallery_renderer.py` on Debian with both native toolkits. The last command is a target-runtime test and was not run during packaging.
- Open View > Control gallery with an existing GTK CSS source, including an unsaved edit. Search for `button flat`, filter categories, switch toolkit, and verify available curated/bare entries and actual native CSS classes. Check that unsupported or unavailable types are not silently substituted. Render a button and its states, compare CSS classes, and add a custom project class.
- Set long text, German, Arabic RTL, Japanese and empty presets. Edit model items and numeric values. Remember sample data, reopen the repository, and check persistence and absence of source changes. Render with light/dark, 1x/2x, high contrast, text DPI and narrow viewports.
- Preview the native dialog, popover and menu model, including disabled menu items; inspect any capture clipping. Enable Interact and exercise native controls; render again after closing a dialog. Check source export, PNG export, diagnostics, cancellation during render, repeated toolkit changes and closing the gallery. Verify the primary designer preview remains unchanged.
- Load trusted Majoris profiles and verify their gallery entries only appear when native registration succeeds. Run the existing native qualification suite separately.


## Additional 0.22.0 acceptance

- Build .NET 11 and run all 158 core tests (4 new Shell adapter cases). Run `python3 tests/test_shell_session.py` and `node --test tests/test_shell_adapters.mjs`. The six Node cases execute fixed protocol logic and the GJS controller with API doubles; they do not execute GJS or Mutter.
- Follow [Shell adapters](SHELL-ADAPTERS.md) with the native sample extension and then the real Majoris development extension. Check selector mapping, hidden or ambiguous actors, source editing, atomic undo, local profile persistence, layout reset, launcher and notification scenes, and actual native visual changes.
- Verify keyboard text and navigation in a native search entry, focus loss, freeze, and nested-session stop. Check that normal Windows editing is unaffected when Interact is off. Compare base replacement and overlay mode with a complete real theme, invalid CSS, extension sheets and Shell-owned reloads. Confirm stop restores the disposable session or terminates it, with host configuration unchanged.
- Actual .NET 11, WinForms, GNOME Shell 48 and PyGObject runtime qualification is still outstanding.


## Additional 0.23.0 acceptance

- [ ] Follow [VM-APPEARANCE.md](VM-APPEARANCE.md): install updated helper and optional inspector only in a disposable guest; explicitly enable desired capabilities.
- [ ] Inspect GDM, user and unlock-dialog actors, verify dimensions, frozen selection, manual tree navigation and undoable CSS editing. Verify stale metadata and unmatched geometry are refused.
- [ ] Confirm actual absolute tablet clicks, wheel and navigation keys; use hypervisor console for credentials.
- [ ] Verify non-mutating CSS preflight, approved image member addition/replacement, unrelated-resource preservation, omission on subsequent revisions and byte-identical restoration. Test invalid asset paths, external edits and rollback.
- [ ] Create a clean managed internal snapshot; reject active transactions, revert with explicit confirmation, validate guest identity and delete a leaf. Confirm unsupported storage, children and foreign snapshots cannot be mutated.
- [ ] Run the 161 registered C# core cases and Windows smoke tests. New Python protocol and transaction cases were exercised with mocks/compiler doubles; native VM, GNOME Shell 48, GLib resource tools and .NET 11 execution remain unverified.

## Additional 0.24.0 acceptance

- Run `python3 tools/check_architecture.py` and `python3 tests/test_renderer_protocol.py`. The architecture guard is structural; the eight new Python tests use doubles and validate command routing, timing callbacks, error/EOF handling, catalog registration and native-style service interfaces, not real native rendering.
- Build and execute all 167 registered core C# cases and the Windows workspace smoke tests. The six new core cases exercise the JSON-line session with in-memory streams, WSL argument creation, cancellation/disposal/recovery, document memento semantics and atomic replacements.
- Connect to both GTK3 and GTK4, load the gallery, render a document, inspect internal CSS nodes and provenance, forward input, perform focus probes and inspect AT-SPI. Check that a native error permits a subsequent request and a failed/canceled connection is replaced without reusing a stale response. Reconnect, change toolkit, close the workspace and verify worker cleanup.
- Open, edit, undo/redo and save encoded source documents. Verify no-op saves, external edits, reload, per-project preferences, workspace restoration and crash recovery. Confirm generated file and directory paths remain unchanged, including WSL paths with spaces.
- No successful .NET 11 compile or full PyGObject/GNOME Shell/VM qualification is claimed for this packaging run. Existing independent native fixtures were rerun; they do not validate the extracted GI services end to end.
