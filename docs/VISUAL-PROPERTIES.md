# Visual property and CSS editors (0.19.0)

The editor remains a Windows development tool with native GTK rendering through Debian WSL. It edits visual source properties only; it does not generate application code or execute production event handlers. The original XML and CSS remain authoritative. Changes are staged in the editor and saved through the existing document workflow.

## GTK properties

Connect the renderer and select a widget in the canvas or Outline. The PropertyGrid uses the GObject catalog for native writable properties. Known Boolean values use a real Boolean descriptor and a checkbox drop-down; known representable numeric values use a decimal descriptor with a bounded numeric dialog, while values outside decimal representation retain string editing. Whole-number types are checked without conversion through `double` (including 64-bit unsigned values). Floating-point input is checked for finiteness and native range. Enumerations retain the native nicknames, flags use a checked list, and the catalog exposes construct-only and deprecated flags where provided by GObject. Unknown/numeric flags remain raw source values. Read-only, complex and bound values cannot be replaced through these editors.

Native string `icon-name`, `primary-icon-name` and `secondary-icon-name` fields open the searchable GTK icon browser with a native sample; `resource` opens the indexed project's resource picker. File/filename properties may store an explicitly confirmed source-relative Linux path. Its runtime interpretation depends on the application's working directory; compiled GResource paths are preferable. Object-valued resources and complex object graphs remain source-only. Native availability comes from the connected GType metadata; exact per-property introduction versions are not exposed by GParamSpec.

## CSS declaration editor

Open `samples/visual-properties.ui` (GTK4) and `samples/visual-properties.css`. Load the CSS as a preview provider. Select a rule in **CSS rules**, then a declaration in the PropertyGrid. Open its ellipsis editor or use **Theme > Visual declaration editor**. **Add CSS declaration** also launches the structured editor when it has a compatible starter value. Raw editing remains available for arbitrary source values.

The editor has typed fields and an isolated, on-demand native GTK sample. It includes:

- Linear, radial and repeating gradients: direction/shape, ordered color stops, positions, add/remove/reorder. The stop strip provides draggable percentage stops when all colors are literal and the positions are explicit, ordered percentages. Other stop units and aliases remain editable as text fields. Multi-layer images, complex gradient functions and computed geometry remain source-only. Native GTK draws the actual gradient; the local ramp is a simplified stop guide.
- Color: RGB selection and explicit alpha, preview against checkerboard, confirmation before replacing symbolic/computed colors. Named colors and aliases remain source values unless explicitly replaced. Editing a color may quantize its alpha to the picker precision; an unchanged picker result preserves the exact source.
- Shadows: ordered box/text/icon-shadow layers, offsets, blur, spread and inset where applicable, and colors. Native parser diagnostics determine exact toolkit support.
- Borders, outlines, padding and margins: four-sided controls, widths, styles and colors, elliptical horizontal/vertical corner radii, individual lengths and units.
- Typography: family lists, Windows font picker, size, weight, style, variant and letter spacing; the native sample resolves installed Linux/project fonts. Font shorthands and complex feature settings remain raw values.
- Transitions/animations: common shorthand groups and longhand lists, duration, delay, easing, direction, iteration count and fill mode; cubic Bézier curve visualization and numeric handles. GTK3 accepts negative delays and animation playback state as longhands, but rejects them in the tested shorthands. The structured shorthand editor uses the conservative common subset; edit `transition-delay`, `animation-delay` and `animation-play-state` separately.

Native preview renders an independent GtkButton with the current GTK preview providers and a highest-priority sample declaration. It is diagnostic, not a reproduction of every target widget's state/cascade. Preview errors are shown; applying source remains explicit. The source is not edited while the modal is open. Cancel does not write, unchanged fields retain original lexical text, and stale or externally changed source is rejected. A successful edit creates one document undo step. Raw complex CSS, comments within values, and unsupported variable expressions are not normalized by the structured parser.

## Keyframes and timeline

Open a GTK `.css` file and choose **Theme > Animation keyframes / timeline**. Select an existing uniquely named top-level `@keyframes` block or create one. The left list shows frame selectors and the center grid shows their declarations. The timeline selects a percentage from 0 to 100; enter a duration in milliseconds and choose **Render time** for a native paused-animation sample. The sample stages the selected keyframe block and applies a negative longhand delay to the sample widget. It is a requested native scrub position, not a general animation playback recorder; actual timing/GTK behavior must be verified on the target runtime.

Add frames at unused percentages, remove selected frames explicitly, or add/edit their declarations. Grouped selectors (`from`, `to`, or comma-separated percentages) can be inspected. Internal staging supports undo/redo and commits the whole session as one undoable source edit. Nested/duplicate/unsupported keyframe blocks and arbitrary CSS syntax are not rewritten automatically. The editor does not edit JavaScript animations or the production app's behavior.

## Toolkit-aware catalog

GTK3, GTK4/libadwaita and St/Shell property lists are separated and categorized. The lists include box-model longhands, background layers, typography, icon properties, borders, effects and animations, as applicable. The native parser remains authoritative for version-specific properties; a custom property can still be entered manually. St entries are curated candidates and extension-specific options, not a complete St property registry. The Shell and VM selector editors use the same structured value fields; their preview remains the existing Shell or guest workflow. GTK native sample rendering is not used to claim St compatibility. SCSS values are source-only unless compiled via the existing SCSS workflow.

Reference documentation: [GTK 3 CSS properties](https://docs.gtk.org/gtk3/css-properties.html), [GTK 4 CSS properties](https://docs.gtk.org/gtk4/css-properties.html), [GTK 3 to 4 migration](https://docs.gtk.org/gtk4/migrating-3to4.html), [St ThemeNode](https://gnome.pages.gitlab.gnome.org/gnome-shell/st/class.ThemeNode.html). Catalog entries are an authored engineering selection, not a copy of the reference tables.

## Qualification

Run `xvfb-run -a /usr/bin/python3 tests/test_gtk3_visual_properties.py` for native GTK3 parser checks. The C# test harness includes scalar and flag validation, catalog separation, structured value round trips, source-only rejection, animation authoring and stale-source rejection. The WinForms editor, actual PyGObject protocol and GTK4 require a target-environment build and execution. See `VERIFICATION.md` and `STATIC-CHECKS.txt`.
