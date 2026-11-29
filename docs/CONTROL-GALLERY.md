# Comprehensive control gallery

Open **View > Control gallery** to browse native widgets without changing the currently edited document. The original **Widget factory sample**, toolbox previews, existing state matrix and toolkit comparison remain available.

## Browse and preview

1. Choose GTK3 or GTK4. The gallery obtains a fresh native widget catalog from a separate WSL preview worker. Only discovered concrete native widget types appear.
2. Search by type, title, category, description or CSS class. Filter by category and optionally hide bare types. The packaged `samples/gallery/catalog.json` contains 105 toolkit-specific curated entries (43 GTK3 and 62 GTK4, including libadwaita and optional trusted Majoris types). A bare native type has no authored sample structure and may need constructor arguments, child widgets or application context. Construction errors are reported, never replaced with a fake sample.
3. Select a fixture, style and state, then choose **Render**. **Compare states** and **Compare styles** render the available variants one at a time in a single comparison page. Additional simple CSS classes (space-separated, without dots) can be applied to the sample widget for project-specific styling. Classes are suggested candidates, not a claim that every theme provides a style for them.
4. Choose light/dark, native 1x/2x scaling, 100/150/200% text DPI, high contrast, RTL and logical viewport dimensions. Native state flags approximate interaction styling; focused state is not a keyboard traversal test. The interactive mode forwards ordinary mouse and keyboard input through the existing renderer. It is disabled for bare types.
5. Inspect generated XML and diagnostics, or export the selected single-frame PNG. Runtime-generated model items and response buttons are not included in the generated XML; they are supplied by the gallery worker. The project source is not changed.

## Representative data

The data editor supplies text, description, placeholder, a numeric value from 0 to 100 and model items (one per line, at most 24 items with up to 512 characters per item). It supports default English, long text, German, Arabic (which enables RTL), Japanese and empty samples. User-provided text is assigned through XML APIs, not interpolated as markup. Model items populate disposable list, grid, column, tree, combo, text and dialog examples. Empty models remain empty. **Remember sample data** saves an explicit copy in the current repository's local designer profile (or global workspace preferences if no repository is open). This does not add settings files to the repository. These are representative strings, not actual application translation catalogs or locale switching.

## Styles and assets

The gallery snapshots the main designer's active GTK stylesheet list, including directly loaded unsaved CSS, provider ordering, variant assignments, compiled resources, font paths, icon paths and registered native controls when opened. Close and reopen it to refresh changes made in the main workspace. Existing imported-file and Sass preview restrictions still apply. GTK3 and GTK4 theme providers may differ; diagnostics report native parse errors.

The native Majoris ImageKit, Media and Toolbar fixtures are displayed only if their trusted libraries are explicitly registered and available. They use the existing synthetic native data mechanisms; no production playback, image decoding or services are started by the gallery itself.

## Menus and dialogs

GtkMenuButton uses a real GMenu model and local, inert `Gio.SimpleActionGroup` with two enabled actions and a disabled action. **Open menu** requests the native popup. GtkDialog receives native response buttons; standalone GtkPopover and AdwAlertDialog use the existing disposable popup host. Native popup surfaces can extend beyond the captured parent window, so the screenshot may clip them. Use a larger viewport where necessary. Native dialog closing or tool-specific interaction may require rendering again. No real application actions or callbacks are connected.

## Verification

The GTK3 ABI fixture test loads all 43 GTK3 definitions and all 69 declared fixture/style combinations using actual GtkBuilder under Xvfb. Six independent Python tests verify bounded sample data, model configuration and inert menu actions. Five new C# tests cover the packaged catalog, safe XML generation, native discovery filtering, presets, model limits and persistence; these are registered but not run in the packaging environment. The target `tests/test_gallery_renderer.py` exercises representative GTK3 and GTK4 samples using the actual worker and is wired into CI. PyGObject, GTK4, installed Majoris libraries and .NET 11 were not available for execution here. The gallery does not claim exhaustive class/state support for every installed GType, or complete popup/window-manager, screen-reader or fractional interactive rendering qualification.
