# SVG Designer — 0.6.0

GNOME-Designer includes a source-backed visual vector editor for GTK and GNOME icon assets. It edits the actual SVG XML, not a converted project format. A separate modal editor shares the current `SourceDocument` and its undo history; it uses native librsvg for styled raster previews and Windows graphics only for selection outlines, handles, and an explicitly geometry-only fallback.

## Open or create an asset

- File > New SVG starts with a 128 × 128 user-unit icon canvas. Save prompts for a location.
- Open an existing SVG, then Resources > Open SVG Designer; alternatively double-click its native asset preview. `samples/vector-editor.svg` includes a gradient, transformed group, smooth cubic and arc examples.
- The left tree includes the root, shapes, groups, definitions, and other SVG elements. The center canvas displays a native preview. The right property grid edits the selected element, plus the currently selected normalized path segment.
- Save writes the source SVG using existing conflict-aware saving; closing the modal leaves unsaved edits in the document tab. Main-window undo/redo also operates on those edits.

## Drawing and editing

| Tool | Interaction |
|---|---|
| Select | Click a visible supported shape; drag to move it. Drag its lower-right box handle to scale the geometry in root axes. |
| Nodes | Select a path, drag square endpoint handles or circular Bézier handles. The segment list allows selection even where handles overlap. Numeric coordinates are editable in the property grid. |
| Rectangle, Ellipse, Circle, Line | Drag between points. The circle uses its initial point as the center and the drag distance as its radius. |
| Polygon, Polyline, Path | Click successive vertices; Enter or Finish points commits the shape. Escape cancels the gesture. Polygon closes automatically; Path creates an open line path. |
| Cubic, Quadratic, Arc | Drag start to end to create a single segment with initial control points or arc radii. Use Nodes or numeric properties to refine it. |
| Extend line/cubic/quadratic/arc | Select an open path, choose the extension tool, then click each new endpoint. |
| To path | Convert a shape to SVG path geometry, preserving presentation attributes and IDs. CSS element-name selectors or markers may change visual behavior when the element type changes. |
| Split segment | Choose the segment in the list or click its endpoint; split at the midpoint. De Casteljau subdivision preserves quadratic/cubic geometry, and arc subdivision preserves the corrected ellipse. Splitting a close segment keeps closure. |
| Delete node | Remove the selected non-M/non-Z segment. This deliberately changes the adjoining geometry; subpath boundaries cannot be removed with this command. |
| Close/Open path | Close or reopen the last subpath. |

Use the numeric segment properties for endpoints, Bézier controls, elliptical radii, axis rotation, large-arc and sweep flags. Relative, shorthand and repeated commands are expanded to absolute SVG path segments when a path edit is committed; untouched path strings remain unchanged. Moving a cubic endpoint moves its incoming control and the following outgoing control. A quadratic control is shared by both ends of its segment; it can be edited independently.

Drawing uses root coordinates, or the selected group's local coordinates. XML `matrix`, `translate`, `scale`, `rotate`, `skewX`, and `skewY` transform lists are supported, including inherited group transforms. Transform-based move, resize and rotate write an equivalent matrix to the selected element; rotation uses its geometry bounding-box center. Singular transforms cannot be inverted. Select a group in the tree before drawing inside it.

Zoom is independent of the source and export. Middle-drag pans; Fit resets pan and zoom. Snap uses the selected root-coordinate increment (1, 2, 4, 8, 16), not physical display pixels. The editor uses the root viewBox and preserveAspectRatio to map raster coordinates. The viewBox property is editable in the grid. Draw inside the visible canvas; off-canvas geometry can also be edited through properties.

## Structure and appearance

- Edit common SVG attributes including fill, stroke, width, opacity, geometry, transform, clipping/masking references, CSS class and inline style. Literal color pickers are available for fill and stroke. Existing gradient, pattern, mask, filter, image, text and CSS resources are rendered by librsvg and preserved unless explicitly edited or deleted.
- Group wraps the selected single element in a new group. Ungroup is restricted to attribute-free groups to avoid silently dropping their transforms, paint or references. Raise/Lower changes the selected element's sibling order. These operations may affect CSS structural selectors.
- Duplicate and XML copy/paste create unique IDs for copied static subtrees and update local `href`, `url(#id)` and ARIA references; references to resources outside that subtree are preserved. Embedded stylesheets, scripts and animation nodes are rejected for duplication. External ID selectors are not automatically cloned or rewritten; cross-document references may need manual reconciliation.
- Delete removes the selected non-root element; dependent references are not automatically removed. Avoid deleting referenced definitions. Editing an ID manually does not automatically update references.
- Ctrl+S saves; Ctrl+Z/Y undo/redo, Ctrl+C/V copy/paste and Delete work from the tree or canvas. Property editing retains its normal text editing behavior.

## Native preview and PNG export

The Windows editor invokes `rsvg-convert` in the configured WSL distribution. `tools/install-renderers.sh` installs it. Temporary UTF-8 SVG copies are staged in the source directory so relative references resolve from that directory; the original file is untouched until Save. The directory must be writable. Preview frames are bounded to a 1024-pixel longest side, coalesced after edits, and stale results are discarded. PNG export uses the nominal viewport size with a 4096-pixel longest-side cap. Ordinary asset preview still supports native aspect-ratio fitting.

When the native renderer fails, only explicit editable vector outlines are shown, not simulated GTK or SVG appearance. Work with trusted assets; this editor is not a sanitizer or a security sandbox. XML DTD/external entity resolution is prohibited. librsvg's own resource loading rules still apply.

## Known limits and qualification

This is an initial vector design environment, not a complete Inkscape replacement. Direct canvas editing uses explicit SVG geometry, not CSS-computed geometry. Hit testing does not resolve computed fill/stroke, clipping, masks, filters, visibility overrides or actual native paint extents; text, images, use elements and arbitrary nested viewports are not directly editable by geometry handles. Shape lengths in user units/px are supported; percentage and font-relative shape lengths are not. Absolute root units and common viewBox sizing are supported; responsive root viewport assumptions can differ from native rendering. Use the element tree and source editor for unsupported cases. Preview overlays approximate elliptical arc outlines, but the actual SVG arcs remain vector commands. Marker placement can change when adding path nodes. Boolean operations, multi-object selection, freehand drawing, gradient handles, text editing, path simplification and curve tangent-lock modes are not included.

The C# editor and the 31 core tests (including 10 new SVG tests) require .NET 11. The package was not built or run on Windows here. Two native librsvg smoke tests passed through the installed shared library; the `rsvg-convert` CLI and WSL transport were not exercised. See VERIFICATION.md and STATIC-CHECKS.txt.
