# SVG Designer — 0.13.0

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

This is an initial vector design environment, not a complete Inkscape replacement. Direct canvas editing uses explicit SVG geometry, not CSS-computed geometry. Hit testing does not resolve computed fill/stroke, clipping, masks, filters, visibility overrides or actual native paint extents; text, images, use elements and arbitrary nested viewports are not directly editable by geometry handles. Shape lengths in user units/px are supported; percentage and font-relative shape lengths are not. Absolute root units and common viewBox sizing are supported; responsive root viewport assumptions can differ from native rendering. Use the element tree and source editor for unsupported cases. Preview overlays approximate elliptical arc outlines, but the actual SVG arcs remain vector commands. Marker placement can change when adding path nodes. Freehand drawing, text editing, path simplification, curve tangent-lock modes, inherited/stroke gradient handles and full CSS-computed geometry are not included. Boolean operations and gradient editing are available within the scope described below.

The C# editor and its core tests require .NET 11. The package was not built or run on Windows here. See VERIFICATION.md and STATIC-CHECKS.txt.

## Advanced selection and arrangement (0.13.0)

In Select mode, Ctrl-click or Shift-click toggles individual shapes; drag from empty canvas to select shapes fully contained within the marquee. Hold Ctrl or Shift to add marquee hits to the existing selection. Clicking an existing selected shape without a modifier retains the selection for dragging. The document tree displays highlighted members and the primary element; choosing a tree element selects just that element. Arrange > Select all shapes selects explicit editable shapes, including those inside groups. Switching to another tool reduces a multi-selection to its primary member.

The collective selection outline has a bottom-right resize handle. Move, resize, rotate 90°, and delete apply to the whole selection as one undoable edit. Arrange has six alignment commands based on the selection's collective edges or center, plus horizontal/vertical distribution by centers or equal gaps. Distribution retains the first and last positions in the relevant sorted order and requires at least three shapes; equal gaps may be negative if the selection is already overlapping. Numeric Left, Top, Width and Height appear under Root geometry bounds for both single and multiple shape selections. Width and Height edits scale relative to the selection's top-left. Root bounds exclude strokes, markers, clipping and filters; quadratic/cubic extrema and elliptical arc extrema are evaluated after the explicit affine transform. Unsupported or singular parent transforms reject batch transformations before changing any operand. Geometry-based selection handles still use approximated outlines for arcs. Grouping, clipboard, ordering, path-node tools and duplication remain single-element commands.

## Boolean paths

Install Inkscape in the selected Debian WSL distribution (`sudo apt-get install inkscape` or rerun `tools/install-renderers.sh`). Open `samples/vector-advanced.svg`, select its two overlapping upper-left shapes, and choose Union, Subtract upper from lower, Intersection or Exclusion / XOR in the Boolean menu. The lower shape is the base regardless of click order. The two operands must be adjacent siblings, closed paths or closed geometric shapes, with explicit geometry. Geometry and local transforms are sent to the native Inkscape CLI in a temporary isolated SVG; the original document, CSS, resources and other objects are not passed to Inkscape. Inkscape can return Bézier curves rather than raster or polygon-only output. It may normalize arcs and curve segments according to its own path engine, and does not guarantee an identical mathematical representation.

The merge uses the lower operand's presentation attributes and ID, the returned path and transform, and the returned fill rule. Empty intersections/differences remove both operands. The operation uses filled geometry, not stroke outlines or paint compositing; source paint may be invisible or change after combining. The editor conservatively rejects non-adjacent or cross-parent operands, open subpaths, external or embedded stylesheet processing instructions, scripts, animations, CSS classes/inline styles on operands or ancestors, clips, masks, filters, markers, resource-backed operand paint and detected local operand ID references. This is not a general dependency analysis or a sanitizer. Inspect the result before saving, particularly if application stylesheets or external files reference the asset. A changed source revision cancels the merge; malformed results do not modify source. The WSL wrapper uses the existing bounded process transport; the native CLI is optional and a missing installation yields a diagnostic.

## Gradient handles

Select one shape and choose Gradient > New linear fill or New radial fill to create a uniquely named definition in the root defs. Choose Edit fill handles for an existing explicit `fill="url(#id)"` gradient. The canvas shows the gradient axis, endpoints and color stop handles. For radial gradients Start is the center, End controls the radius, and Focus edits the focal point. The dropdown above the properties selects the intended handle when several occupy the same location (such as a stop at 0 or 1 or a radial focus coinciding with the center). Drag a handle to change it, or use the selected stop's properties to edit offset, stop-color and stop-opacity. Gradient menu commands add a stop after the selected one, remove a stop (retaining at least two), or open the stop color picker. A numeric property for `gradientTransform`, `gradientUnits`, and other attributes is available by selecting the gradient definition in the tree.

Explicit objectBoundingBox and userSpaceOnUse gradients, numeric and percentage coordinates, and explicit gradient transforms are supported. For bounding-box gradients, exact local geometry bounds are used before mapping into root coordinates. Dragging a stop projects onto the axis and constrains its offset to adjacent stops; native rendering provides the actual styled result. The stop axis is a visual editing convention, not a full radial focal paint solver. Editing an existing definition affects all shapes referencing it. Creating a new fill uses a separate definition. Inherited gradients (`href`), CSS-assigned fills or CSS-defined gradients, stroke gradients, degenerate bounding boxes and advanced focal-radius manipulation are not handled by direct canvas editing; inspect their source instead. Gradient edits, including one drag gesture, are committed through the normal source history.

Use `samples/vector-advanced.svg` for manual testing of Boolean operations, linear and radial gradients, and alignment of transformed shapes. Run `python3 tests/test_svg_boolean.py` for native Boolean mask tests, then run the .NET 11 core harness and WinForms interaction checklist on Windows/WSL.

