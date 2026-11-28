# Advanced accessibility and rendering qualification (0.16.0)

This is a design-time diagnostic workspace, not a certification tool. Production callbacks, business logic and actual screen-reader speech are not executed by these features. Existing `.ui` and CSS files are not modified by qualification.

## Install

Run the updated `tools/install-renderers.sh` in Debian 13 WSL. For existing installations the additional dependencies are:

```sh
sudo apt-get install dbus-x11 at-spi2-core gir1.2-atspi-2.0
# Optional, capture-only fractional Wayland backend:
sudo apt-get install sway grim
```

The normal GTK worker still uses Xvfb with native integer scaling. Its private session bus is started inside the isolated display and inherited by the AT-SPI service. Inherited AT-SPI bus addresses are removed, and the accessibility bridge is enabled. No host accessibility preferences are changed. The private bus supervisor keeps activated service messages on stderr, preserving the JSON protocol channel.

## Inspect native AT-SPI tree

Open a GTK3 or GTK4 interface and render it. Select **Visual QA > Inspect native AT-SPI tree**. The renderer launches a separate Python reader to query the live accessibility bus while the GTK main loop continues running. It selects the application by Linux process ID, reads its accessible hierarchy and exposes names, descriptions, roles, states, accessible IDs, relationships, action names and screen-space extents when available. It never invokes accessible actions or reads arbitrary text buffers. A tree is bounded to 500 nodes and depth 32, and the reader has a 15-second deadline. Errors, missing registrations and truncated results are distinguished from complete results. Double-click a node to select its source widget only if a unique native accessible ID matches the Builder identifier. GTK3 or internal GTK4 nodes may not expose a matching ID; no geometry/name guessing is performed. The normal PropertyGrid continues to label GTK4 source hints separately.

The tree is a point-in-time snapshot; refresh by running inspection again. Export JSON from the inspector. Screen coordinates are native AT-SPI evidence, not logical canvas coordinates, and the reader does not infer absolute accessibility geometry under Wayland. A complete tree here means that this bounded read completed without reported errors; it does not imply screen-reader conformance. Use a real assistive technology session for production testing.

## Focus indicator and contrast

Select **Visual QA > Measure next focus indicator**. The worker captures the current frame, sends a real Tab key through X11, waits 350 ms, captures again, and compares physical pixels within a four-logical-pixel inside/outside perimeter band around the new target. The target and logical viewport must remain unchanged in size and position. Transparent pixels, missing target geometry, unchanged focus and unsupported scale produce an unknown result rather than a pass. The report gives the number of sampled pixels, changed pixels, changed pixels with at least a 3:1 same-position contrast ratio, peak contrast and an approximate two-logical-pixel perimeter-area reference. A side-by-side comparison shows the unmodified native screenshots. The reference is an approximation, not a full implementation of WCAG focus appearance: content changes, caret, animations, neighboring indicators, compound controls, clipped rings and larger offsets may affect the result. A result meeting the numeric reference is not proof of compliance. See `samples/focus-indicator.ui` and `focus-indicator.css` for a deliberately strong focus reference.

Use **Visual QA > Sample rendered pixel contrast** to click foreground and background pixels on the actual PNG. The sampler reports the physical pixel coordinates, sRGB values and opaque-pair contrast ratio. Select 1:1 mode and scroll for exact sampling; the fit view maps back to original physical pixels. It does not sample interpolated display colors. Use representative solid text/interior and background pixels, not antialiased edges unless intentionally reviewing them. Nonopaque pairs are unresolved. Gradients, overlapping content, anti-aliasing, color management and HDR are not automatically segmented or assessed. Neither the focus nor pixel feature changes the document or automatically fixes its CSS.

## Fractional Wayland capture suite

Select **Visual QA > Qualify fractional Wayland scaling**; choose a saved GTK4 UI and any saved CSS files, then a destination. This opens a separate headless Sway compositor and fullscreen GTK4 preview for each scale. It does not replace the normal interactive X11 designer, does not run on the host compositor and has no pointer/keyboard forwarding. The logical viewport is fixed at 640×480 to make each output mode exact. At 125%, 150% and 175%, physical modes are 800×600, 960×720 and 1120×840. The runner checks the active output scale, physical mode, logical compositor rectangle, fullscreen window logical size, GDK's actual fractional `Surface.get_scale()` (GTK 4.12+ API; the toolkit/compositor must negotiate fractional scale), and PNG dimensions. Integer buffer scale is separately recorded. Grim captures the compositor output at the observed scale. Unsupported/rounded scale, startup failure or missing tools are explicit failures or unavailable results. No X11 resampling fallback is presented as native Wayland rendering. Logs and screenshots are saved in a new report folder, not a baseline directory. This is software-rendered qualification, not proof of Mutter/WSLg GPU, HDR, Windows mixed-DPI, or actual monitor quality.

Run directly as a normal WSL user (not root):

```sh
dbus-run-session -- /usr/bin/python3 tools/fractional_suite.py \
  samples/accessibility-gtk4.ui --style samples/accessibility.css \
  --output /tmp/fractional-review
```

Use a new/empty output folder. The runner requires a headless-capable Sway/wlroots build and the `grim` capture tool. WSL installations that cannot create a headless compositor should run the suite in a suitable Linux development VM. Complex UI files requiring custom native registrations or resources remain subject to the renderer's normal allowlist; this runner supports saved UI and CSS files, not the entire open project state.

## Automated gates

The existing screenshot suite recognizes `requireAtspi`, `requiredAtspiNames` (exact native names), and `requireFocusIndicator` (requires `focusSteps`). A complete nonempty AT-SPI tree is required for an AT-SPI gate, and every requested focus probe must measure a distinct target and meet the approximate area reference for a focus gate. The quality report includes evidence and failures. Failed or unavailable evidence never updates a baseline even if `--update` is supplied.

```sh
/usr/bin/python3 tools/visual_suite.py samples/advanced-quality-suite.json \
  --baselines /tmp/atspi-baselines --output /tmp/atspi-review --update
/usr/bin/python3 tools/visual_suite.py samples/focus-quality-suite.json \
  --baselines /tmp/focus-baselines --output /tmp/focus-review --update
```

Review all initial screenshots before accepting them as baselines. Run again without `--update` to compare. The strong-focus fixture and full GTK4 protocol remain target-environment acceptance tests.

## Evidence and limits

The packaging tests exercised the bounded tree model, exact pixel comparison using generated PNGs, rejection of missing native fractional evidence and quality gates. An independent native GTK3/libatspi C ABI test read the two expected accessible names from a separate process through the private accessibility bus. This does not validate the PyGObject protocol or GTK4 accessibility integration. The packaging environment lacks PyGObject, GTK4, Sway, grim, .NET 11 and a Windows session. Full target verification is required; see `VERIFICATION.md`.

API references: [AT-SPI accessible](https://docs.gtk.org/atspi2/class.Accessible.html), [GDK fractional surface scale](https://docs.gtk.org/gdk4/method.Surface.get_scale.html), [Sway output configuration](https://github.com/swaywm/sway/blob/master/sway/sway-output.5.scd), [WCAG focus appearance](https://www.w3.org/WAI/WCAG22/Understanding/focus-appearance.html).
