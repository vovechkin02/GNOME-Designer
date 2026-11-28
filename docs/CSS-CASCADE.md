# CSS cascade and source provenance (0.10.0)

## Workflow

1. Connect to a GTK3 or GTK4 preview, open a UI document, and load entry stylesheets using **Theme > Load preview stylesheet**. Do not load an imported file separately unless you deliberately want it registered as a second provider.
2. Open **Theme > Preview provider order / priority** to move entry styles earlier/later or set priority. Default is 800 (user). Other common GTK priorities: fallback 1, theme 200, settings 400, application 600. Priority settings persist in local workspace settings; loaded provider order is session-local. Variant filtering and Shell stylesheet exclusion still apply.
3. Render, select a widget, and choose **Theme > Inspect selected widget cascade**. A current native preview is required.
4. Filter the **Modeled cascade** table by property, selector, source or value. View shadowed ancestor rows with the checkbox. Select a declaration to inspect original expression, provider, import chain and conditional context.
5. **Go to source** selects its exact value range. **Edit declaration** edits the original declaration, including the complete shorthand if applicable, with one document undo step. Save explicitly. Stale source revisions and external disk changes are rejected. Imported files use the on-disk snapshot consumed by GTK; save changes to imported files before previewing them through their parent entry sheet.
6. Inspect **Native values / provenance** for actual GtkStyleContext metrics and GTK3 source sections, where returned. The native node tree is shown as an opaque diagnostic dump. Native GTK3 rows can navigate to the corresponding source line only when it uniquely maps to an indexed file. Temporary root paths are mapped back to their original sources, but rewritten URLs and UTF-8 byte offsets make exact native column navigation unreliable.
7. Review **Diagnostics** for unsupported selectors, imports, parse errors and model boundaries.

## Cascade model

The model ranks explicitly loaded providers by priority, then registration order, then lexicographic selector specificity (IDs, classes/pseudo-classes, types), then rule and declaration order. A grouped selector contributes the greatest matching specificity per declaration. For inherited properties the nearest applicable ancestor wins; direct values take precedence over inherited ones. `inherit`, `initial`, and `unset` retain their source expressions, with explicit inheritance reported separately. The model does not resolve complex computed expressions into native values.

Supported selector forms include type, universal, ID, class, basic GTK state pseudo-classes, descendant/child, adjacent/general sibling, first/last/only-child and nth-child/nth-last-child (integer, even/odd and an+b). Structural selectors are evaluated against reported widget-tree position, not GTK's private CSS node ordering. Unsupported syntax and unavailable state/sibling metadata must not silently masquerade as definite winners. Conditional rules are uncertain; animations/keyframes are not ranked as declarations. Common numeric padding/margin/border-width/radius shorthands expand to their longhands, while complex shorthand effects remain uncertain. `!important` is not treated as browser-style precedence.

Top-level local CSS imports are traversed in source order within the entry provider, preserving source locations and import ancestry. Missing, external, unsupported or cyclic imports produce diagnostics. Imported files are read from disk (not from unsaved source buffers); native GTK still performs its own import processing. Resource URIs, ambiguous/unmapped absolute imports, dynamic Sass imports and deeply nested sources are not resolved. Source changes after rendering require a new preview.

## Native evidence and limitations

GTK3 exposes `GtkStyleContext.get_section` for supported computed longhands when CSS source tracking is retained. The GTK3 preview worker enables `GTK_CSS_DEBUG=1` before initialization. If an installed GTK build still returns no section, the native list says it is not exposed. GTK4 does not provide an equivalent public per-property source query; native metrics and diagnostic node output remain available. Neither the modeled rank nor a matching value proves a native source location. Built-in theme providers, application-local providers, internal CSS nodes, native invalid values, custom widgets, incomplete selectors, animations and variable resolution may affect the actual native cascade. The inspector does not claim full GNOME Shell/St, GDM, SVG or Sass cascade resolution.

Upstream references: [GTK3 CSS selectors](https://docs.gtk.org/gtk3/css-overview.html), [GTK4 CSS selectors](https://docs.gtk.org/gtk4/css-overview.html), [GTK4 CSS properties](https://docs.gtk.org/gtk4/css-properties.html), [GTK3 section API](https://docs.gtk.org/gtk3/method.StyleContext.get_section.html), [GTK4 provider priority](https://docs.gtk.org/gtk4/class.StyleContext.html).

## Samples and tests

Load `samples/cascade/base.css` followed by `samples/cascade/override.css` and open `samples/cascade/preview.ui`. Compare equal priority vs different priorities and open the imported `shared.css` declaration. Test a stale source and undo/redo. Run `xvfb-run -a /usr/bin/python3 tests/test_gtk3_css_cascade.py` and `/usr/bin/python3 tests/test_css_staging.py` for native ABI and source staging checks. Run the C# core harness and the PyGObject native renderer suite in the target environment; these were not executable in the packaging environment.
