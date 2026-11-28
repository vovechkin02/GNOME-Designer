# Accessibility and display quality

GNOME-Designer initially added these facilities in 0.11.0. This document describes the base preview; see [advanced accessibility and rendering qualification](ADVANCED-QUALITY.md) for 0.16.0. The application extends the visual-only GTK designer. Settings and screenshots are for disposable preview workers, not the host desktop or the production application's accessibility backend.

## Visual workspace

1. Open `samples/accessibility-gtk3.ui` or `samples/accessibility-gtk4.ui` using the matching toolkit. Optionally load `samples/accessibility.css`. Render.
2. Select a widget. Under **Accessibility (source)**, edit the explicit accessible label, description, or a single **Labelled by** relation to an existing GtkLabel ID. Empty removes the selected literal property or relation. GTK3 uses the accessible internal AtkObject and GTK4 uses `<accessibility>` properties. Existing translations, comments, other relations and callbacks remain intact; bound and complex edits are refused. Save only when satisfied. The GTK4 catalog also exposes native widget properties such as accessible-role where supported.
3. **Accessibility (preview)** displays the native role, ATK name and description (GTK3) or GTK4 source/widget/tooltip hints, labeling relations, and focus flags. GTK4 hints are not a computed AT-SPI accessible name. Complex relations and application-populated accessibility attributes may require native inspection.
4. **Visual QA > Accessibility audit** opens a source/native review with individual widget findings. Double-click a widget row to select it in the current UI. Export JSON to retain findings, observed focus history and the capture profile. Unrendered widgets receive source-only name checks. A missing name hint or nonfocusable composite is a review item, not necessarily a violation.
5. **Visual QA > Focus next / Focus previous** forwards Tab or Shift+Tab to the native X11 preview. Toggle focus overlay to show the actual focus target mapped to its nearest source widget. **Focus trace** lists observed target transitions since the last full render. This is not a complete proof of keyboard reachability or trap absence. The overlay is not the theme's actual focus ring. Inspect the underlying native frame with the overlay off to assess visibility.
6. **Text contrast calculator** compares two selected opaque sRGB colors. It uses WCAG 2.2 AA (4.5:1 normal/3:1 large), AAA (7:1 normal/4.5:1 large) and a 3:1 non-text reference where applicable. Large text references 18pt regular or 14pt bold (24 or 18.67 logical px at 96 DPI). The contrast result is not rounded before comparison. Automatic text contrast reviews use native text foreground, direct GTK3 background color or a literal leading GTK4 modeled background declaration; all are labeled estimates, not pixel or whole-application conformance. Gradients, alpha, custom drawing, inherited backgrounds and shadows can invalidate a pair; unsupported pairs are unknown. Disabled controls are not automatically treated as failures. Pango ellipsis and label allocation checks are review hints, including intentional truncation.

## Display scaling

Use **Visual QA > Display / text scale and contrast**. Device scale 1× or 2× is applied before GTK initializes using `GDK_SCALE`. The 2× worker uses a larger 3840×2160 Xvfb surface. Text scaling 100–200% adjusts GTK's `gtk-xft-dpi` relative to worker startup. Point-based fonts respond; pixel CSS and custom-rendered text may not. GTK3 high contrast requests the HighContrast theme; GTK4 uses libadwaita's high-contrast debug override at worker startup. Custom CSS may override either. The status bar reports the actual device scale, logical dimensions, physical PNG size and actual high-contrast state; the JSON report includes base and current GTK DPI. If the window exceeds the capture surface, capture fails rather than silently cropping. Canvas zoom remains independent of device scale, and pointer events map from logical coordinates to physical X11 coordinates exactly once. GTK layout edits use logical dimensions.

**Compare display sizes / text scale** renders the same source and loaded styles in four independent workers: standard, 2× HiDPI, 200% text, compact high contrast/150% text. Each cell includes findings. The existing width/height controls, light/dark selector and RTL toggle remain independent. Native X11 integer scaling is not Wayland fractional scaling or Windows per-monitor DPI qualification. Host WinForms already opts into PerMonitorV2; actual mixed-DPI behavior requires Windows testing.

## Automated visual suite

Run in Debian after `tools/install-renderers.sh`:

```bash
/usr/bin/python3 tools/visual_suite.py samples/quality-suite.json --baselines /tmp/reviewed-quality --output /tmp/quality-review --update
/usr/bin/python3 tools/visual_suite.py samples/quality-suite.json --baselines /tmp/reviewed-quality --output /tmp/quality-check
```

Inspect the initial captures before accepting them as baselines. The manifest supports `scale`, `textScale`, `highContrast`, `requireViewport`, `requireMetadata`, `rejectEllipsized`, `requiredNameKeys`, `focusSteps`, and `expectedFocusKeys`. Widget keys correspond to GtkBuilder object/template traversal order, including non-widget objects. Required names may be native ATK or GTK4 source hints; an expected focus key means a target must have been visited, not an exact sequence. Reports include quality failures and traces. `--update` will not replace a baseline for a failed quality case. Baselines are intentionally not bundled; generate them on your qualified target environment.

## Qualification boundaries

GTK3 C ABI fixture tests independently confirm AtkObject markup, accessible names/descriptions, roles, keyboard focus traversal, logical-to-device dimensions and Pango DPI changes at 1× and 2×. They do not execute the Python renderer or C# frontend. The packaging environment lacks PyGObject, GTK4/libadwaita, xdotool, and .NET 11; run the native renderer and full Windows suite in the target environment. Version 0.16.0 adds an independent native AT-SPI reader, physical-pixel diagnostics and a capture-only fractional Wayland suite. Full Orca speech testing, dynamic application accessibility, automatic segmentation of rendered text/backgrounds, interactive fractional rendering, Shell/GDM accessibility and custom control runtime qualification remain future work. No accessibility certification is implied.

References: [GTK3 widget builder accessibility](https://docs.gtk.org/gtk3/class.Widget.html), [GTK4 widget builder accessibility](https://docs.gtk.org/gtk4/class.Widget.html), [GTK X11 scaling](https://docs.gtk.org/gtk4/x11.html), [W3C WCAG contrast minimum](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html), [WCAG 2.2](https://www.w3.org/TR/WCAG22/).
