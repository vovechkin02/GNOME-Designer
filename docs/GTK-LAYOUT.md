# GTK layout adapters (0.14.0)

GNOME-Designer edits GtkBuilder XML, not generated code. Native GTK remains responsible for allocation. A GTK3 document uses `<packing>`; GTK4 layout-child properties use `<layout>`; page objects and explicit container slots use the appropriate property or typed `<child>` representation. An explicit GTK requirement takes precedence over the selected preview toolkit. Without a requirement, the selected toolkit (or `.glade` legacy hint) selects the dialect.

## Workflow

1. Open `samples/layout-gtk3.ui` with GTK3 or `samples/layout-gtk4.ui` with GTK4/libadwaita. Connect the native renderer. Wait for a matching frame before making canvas edits.
2. Drag a toolbox item onto a grid or one of its direct children. The logical grid editor shows row/column indices, occupied cells and the proposed rectangle. Click a cell or enter signed coordinates and positive spans. The grid is a bounded logical overview around the initial placement, not a pixel-accurate representation of GTK track allocations. The numeric fields can select positions beyond the overview. Occupied spans prevent Apply. A drop first attempts a native geometry-based cell suggestion; otherwise it falls back to the hovered child or the next free row. Choose an unoccupied position.
3. Select an existing direct grid child and use **Layout > Edit selected grid cell / span**, or Alt-drag it in the canvas to open the same editor. Its own current footprint is excluded from collision checks. The PropertyGrid also exposes separate native child fields and permits explicit overlaps for advanced source layouts. A visual placement never silently replaces another child.
4. Select a grid or direct child and choose **Layout > Insert or remove grid track**. Insert shifts children at/after the index and expands spans crossing it. Remove shifts following children and shrinks crossing spans; removing a single-track occupant is rejected rather than deleting the widget. An operation changes all affected children in one undo revision. No separate persistent empty track object is created by GTK.
5. Drop onto GtkFixed (GTK3 or GTK4) or GtkLayout (GTK3) to initialize X/Y relative to the container's visible bounds. Alt-drag an existing direct fixed child to translate its source coordinates; a dashed outline previews the delta. Numeric X/Y edits are available in Container layout. GTK3 writes `x` and `y` packing properties. GTK4 writes a native `transform` such as `translate(32, 24)`. Existing compound rotations, matrices, fractional coordinates or bound transforms are deliberately not flattened. Native CSS padding, margins, transforms, clipping and scroll offsets can cause the initial drop to differ from the exact rendered origin; adjust using numeric coordinates. Use responsive layout containers for typical application designs.
6. Choose a named slot when inserting into an applicable container. Automatic selects the documented adapter default or available slot. To relocate a selected child within the same container, use **Layout > Move selected child to slot**. Single slots reject occupancy; repeating slots append. Reparenting to another supported container uses the same placement dialog and keeps the widget's ID and object contents. Layout metadata that belongs to the old parent is not transferred; bound, complex and special wrapper metadata is rejected instead of silently discarded. Hold Shift during a canvas toolbox drop to target the hovered nested container instead of its direct sequence/grid/fixed parent.
7. Insert children into GtkStack or AdwViewStack: page metadata is generated with a unique page name, title and child. In GTK4 select the page object in Outline to edit its metadata and remove/reorder the page. In GTK3 edit child packing fields. GtkNotebook creates an explicit associated tab label; edit that label through Outline. Ordinary notebook pages can be reordered or removed with their tab label in a single undo step. Cross-container notebook moves and nontrivial page wrappers remain source-only.

Undo/redo operates on source changes. Save explicitly. A stale source snapshot or stale native frame is not accepted for new visual edits. The single bottom-right selection handle edits size requests, not final allocated dimensions.

## Adapter inventory

| Container | GTK3 | GTK4 / libadwaita |
|---|---|---|
| GtkGrid | left/top attach, width/height, logical grid and track editor | column/row, spans, logical grid and track editor |
| GtkFixed | X/Y packing and Alt-drag | plain integer GskTransform translation and Alt-drag |
| GtkLayout | X/Y packing and Alt-drag | Removed from GTK4 |
| GtkBox / GtkButtonBox | sequence order, expand/fill/padding/pack-type; ButtonBox secondary and non-homogeneous | GtkBox sequence order, widget alignment and expansion |
| GtkListBox / GtkFlowBox | sequence insertion; row/child adapters | sequence insertion; row/child adapters |
| GtkPaned | two child slots by order; resize/shrink packing | start/end property slots; widget-level resize/shrink properties |
| GtkCenterBox | not available | start/center/end properties |
| GtkHeaderBar / GtkActionBar | start/end packing, title/center child | typed start/end/title or center child |
| GtkWindow / GtkApplicationWindow | content and titlebar | content and titlebar |
| GtkOverlay | main/overlay child, pass-through | main/overlay child, measure/clip-overlay layout properties |
| GtkStack | unique named page and packing fields | explicit GtkStackPage metadata and child property |
| GtkNotebook | page/tab pair, tab packing | page/tab pair; complex GTK4 page metadata is source-only |
| AdwToolbarView | — | content/top/bottom |
| AdwOverlaySplitView / AdwNavigationSplitView | — | content/sidebar; NavigationSplitView requires AdwNavigationPage |
| AdwNavigationView / AdwNavigationPage | — | navigation pages and page child |
| AdwActionRow / EntryRow / ExpanderRow | — | supported prefix/suffix/row slots |
| AdwViewStack | — | explicit AdwViewStackPage metadata |
| AdwPreferencesPage / Group | — | group or preference child insertion |
| Single child containers | Window, ScrolledWindow, Frame, Button, Revealer, Viewport, AspectFrame, ListBoxRow, FlowBoxChild, Expander, Popover, SearchBar | same GTK containers where supported; AdwWindow, AdwApplicationWindow, AdwBin, Clamp, ClampScrollable, ToastOverlay, StatusPage |

The adapters intentionally do not assert that every child is valid for every GTK subclass. The native Builder validates target type compatibility. Complex packing, dynamic bindings, arbitrary breakpoint objects, AdwTabView, and unknown custom insertion rules require further adapters or XML editing. GTK3 end-packed boxes, RTL and wrapped flow-box insertion ordering should be verified with a native runtime; ordering guides are approximate. Page visibility follows native GTK selection; use interactive mode or Outline for inactive pages.

## Verification and references

- `xvfb-run -a /usr/bin/python3 tests/test_gtk3_layout_builder.py`: tests representative GTK3 markup using the real shared library without PyGObject.
- `dotnet run --project tests/GnomeDesigner.Tests`: 64 registered core cases including 13 new adapter cases. Requires .NET 11.
- `/usr/bin/python3 tests/test_renderer.py`: GTK3 and GTK4 native integration with geometry assertions for both sample fixtures. Requires renderer dependencies and Xvfb.
- See [VERIFICATION.md](VERIFICATION.md) for Windows interaction qualification.

API references used for markup conventions: [GTK4 Builder](https://docs.gtk.org/gtk4/class.Builder.html), [GTK3 to GTK4 migration](https://docs.gtk.org/gtk4/migrating-3to4.html), [GTK4 Grid](https://docs.gtk.org/gtk4/class.Grid.html), [FixedLayoutChild transform](https://docs.gtk.org/gtk4/property.FixedLayoutChild.transform.html), [GTK4 Stack](https://docs.gtk.org/gtk4/class.Stack.html), [GTK4 Notebook](https://docs.gtk.org/gtk4/class.Notebook.html), [libadwaita ToolbarView](https://gnome.pages.gitlab.gnome.org/libadwaita/doc/1.6/class.ToolbarView.html), [NavigationSplitView](https://gnome.pages.gitlab.gnome.org/libadwaita/doc/main/class.NavigationSplitView.html).

## Specialized adapters and native geometry (0.14.0)

| Adapter | GTK3 | GTK4/libadwaita |
|---|---|---|
| Frame / Expander | Separate typed `label` and ordinary content children | `label-widget` and `child` object properties |
| MenuButton | Source-only | Popover or PopoverMenu in `popover`; custom content in `child`; existing text/icon/menu model cannot be silently replaced |
| Notebook | Page/tab pairs plus independent action-start/end slots | Same, plus scalar metadata for existing explicit GtkNotebookPage objects |
| Assistant | Ordered pages, title/page-type/complete packing fields | Explicit GtkAssistantPage objects, scalar metadata and child property (deprecated in GTK4) |
| GtkHBox / GtkVBox | Sequence and packing fields | GTK3-only |
| AdwFlap | — | Content, flap and separator object properties (legacy compatibility) |
| AdwCarousel / AdwWrapBox | — | Ordered child insertion (WrapBox requires Adw 1.7+) |
| AdwBreakpointBin | — | Single visual child; existing breakpoint declarations retained |
| GtkTreeExpander | — | Single `child` property; model and row bindings remain source-only |

For Notebook action widgets, use Layout > Move selected child to slot to move between free start/end slots. Pages and action widgets cannot be converted into one another. Assistant creation does not mark a page complete automatically. Page metadata remains declarative; no application flow handlers are generated. Existing source may use deprecated widgets; the designer preserves that toolkit choice.

### Native grid suggestions

The worker reads the real attachment coordinates/spans (`gtk_grid_query_child` in GTK4; child packing in GTK3), native fill alignment, zero-margin evidence, direction and spacing. The model only uses matching, directly parented source children. Single-track full-fill child allocations provide per-axis interval evidence. Homogeneous spanning allocations may be subdivided by native spacing; unequal spans are not guessed. RTL reverses the visual order of horizontal spans. An empty cell can be suggested when its row and column are evidenced by different children. Gaps, unresolved tracks, conflicting allocation evidence and non-fill children fall back to the existing logical editor. This is a placement suggestion, not a claim that GTK exposes complete track allocation APIs. The dialog retains collision protection and requires explicit confirmation. Alt-drag preserves the selected child's span. All coordinates use logical preview units, not raw screenshot pixels.

### Native layout-child inspection

An installed trusted GTK4 widget can use its own `GtkLayoutManager` and `GtkLayoutChild` implementations. Register concrete custom manager classes through **Resources > Load trusted native controls / layout managers** using the existing GI manifest schema. A trusted layout-manager object is accepted only as a widget's `layout-manager` property; built-in concrete managers are also recognized. Arbitrary nonvisual objects remain rejected. Only an existing mapped, direct, non-substituted widget child with explicit `<layout>` properties is queried, to avoid creating layout-child objects speculatively for managers without child metadata. The PropertyGrid **Native child layout** section identifies actual manager and layout-child GTypes, observed values, editable scalar fields and ranges. Edits write plain `<layout><property ...>` values, validate ranges and choices, and reject stale, bound, complex or read-only fields. Native widget properties remain a separate category. Unrecognized custom Buildable insertion, constraints, object-valued properties, unrendered children and custom transforms remain source-only. Trust is equivalent to the existing native-control loader, not a security sandbox.

See `samples/special-layout-gtk3.ui` and `samples/special-layout-gtk4.ui`. The GTK3 fixture was validated against native GTK3 Builder and actual unequal/RTL widget allocations. GTK4/PyGObject and the C# runtime require target-machine qualification. API references: [GtkLayoutManager](https://docs.gtk.org/gtk4/class.LayoutManager.html), [GtkGrid](https://docs.gtk.org/gtk4/class.Grid.html), [GTK3 Assistant](https://docs.gtk.org/gtk3/class.Assistant.html), [GTK4 Assistant](https://docs.gtk.org/gtk4/class.Assistant.html), [GTK4 Notebook](https://docs.gtk.org/gtk4/class.Notebook.html), [AdwFlap](https://gnome.pages.gitlab.gnome.org/libadwaita/doc/1.7/class.Flap.html).
