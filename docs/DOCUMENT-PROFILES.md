# GTK document editing and project preview profiles (0.27.0)

## Rename Builder identifiers

1. Open `samples/document-editing/identity-gtk3.ui` in a repository and select the adjustment or another explicitly named object in Outline.
2. Choose **Edit > Rename widget ID…**. Enter a new identifier and choose Review.
3. Review recognized XML-local references, ambiguous literal text, likely external source references, design-time sample warnings and the proposed XML. Apply only after checking application references.
4. The change is one document history entry; Save writes the source. Undo restores the original bytes of the source text. Collision, invalid identifier, stale document and changed disk source are rejected.

The editor recognizes direct Builder object properties (native metadata when available, otherwise a conservative toolkit property list), binding sources, lookup references, signal objects, constraint sources/targets, breakpoint targets, accessibility relationships, action widgets, and supported group membership references. It does not rename template class names. Translatable or mixed text is left for review. Other source files, dynamic references, CSS selectors and preview sample keys are not rewritten. A bounded literal scan of discovered files and drafts is advisory, not a compiler or reference graph.

The XML editor now attempts a verified lexical patch before using the existing XML serializer. Scalar edits and attribute value edits preserve surrounding quotes, entity spelling in unrelated text, comments and whitespace. Structural changes replace the smallest compatible subtree when possible. The resulting XML is reparsed and compared semantically to the intended document; unsupported changes fall back to serialization. Rename requires a verified patch. This is not a guarantee of byte-identical formatting inside a structurally modified subtree.

## Visual constraint anchors

Open `samples/template-project/constraints.ui` in GTK4 and render the host. Select the host or a direct child and choose **Layout > Visual constraint anchors**. Drag a child edge or center anchor to an anchor on another direct child or on the host (`super`). Matching axes only are accepted. Center handles are offset orthogonally for visibility. Keep the measured logical gap or choose zero-gap alignment, select strength, and review the proposed equality before applying. If a single equality already exists for the selected anchor, the editor asks before replacing it; multiple matching constraints require the equation editor. Undo restores the previous XML. Re-render to inspect the solver result.

The screenshot and logical geometry are taken from the same current preview frame. Stale frames, changed sources and unallocated/anonymous targets are rejected. Guides, baseline/size equations and inequalities remain available in the existing equation editor. The visual tool requires an existing GtkConstraintLayout host; it does not replace arbitrary widget layout managers or guarantee that the new equations are jointly satisfiable.

## Project-local preview settings

Open a repository and choose **Project > Named preview profiles / import / export**. Save current settings under a name, apply another profile, delete, or export/import JSON. A profile contains distribution, toolkit, scheme, dimensions, integer display scale, text scale, RTL, high contrast, manual stylesheet/resource bundle entries and font/icon options. Paths must be existing repository-relative files; linked paths, traversal and unsupported extensions are rejected. The theme project, manifest source directories, automatic compilation, per-document samples and trusted executable settings remain repository-level settings, not part of a portable visual preset. External/manual paths outside the repository are not included.

Native-control registrations, design adapters, native sample settings and trusted Shell extension directories now persist in the repository's local metadata. Switching projects clears all active registrations before restoring the new project's preferences. Saved native libraries/extensions require an explicit opt-in each time a project is opened; declining disables and clears those registrations for that project's saved configuration. Invalid/missing registrations are reported and not loaded. A private preview process is not a security sandbox. Only load trusted development builds. Portable preview profile imports do not carry native control or extension trust.

## Qualification and known limitations

The native GTK3 fixture validates representative renamed Builder relationships through the C ABI; it does not execute the C# editor. See STATIC-CHECKS.txt for the packaging results. The .NET 11 build, core tests and Windows dialogs, native GTK4 constraints and actual Majoris controls/Shell require target-environment testing. Arbitrary constraint-host creation, automatic code refactoring, fully lossless arbitrary XML restructuring, generated Meson discovery and unsaved GResource compilation remain outside this pass.
