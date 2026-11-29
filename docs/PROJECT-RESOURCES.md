# Project and resource management (0.17.0)

The designer continues to work directly with the repository's UI, CSS, XML and asset sources. No proprietary UI format, Meson execution, application build or production callback is required.

## Open and configure a repository

1. Choose **File > Open repository**. The project explorer and resource index inspect source directories while skipping common build directories and linked directories.
2. Open **Project > Resource inventory / dependencies** to search manifests, resource URIs, referenced assets, literal Meson hints, fonts, icon roots and diagnostics. Open the backing file or manifest from the selected row.
3. Open **Project > Preview profile / resource source directories** to select resource manifests, adjust their source directory search order, and opt in to saved-resource compilation, native font registration and icon search paths. The icon theme name is the theme directory name (e.g. `MajorisSample`). Native libraries are still separately authorized through the existing native control workflow.
4. Select **Project > Compile and register project resources** for a one-off generation. With automatic compilation enabled, saved repository changes trigger a fresh generation after the monitor interval. Existing good bundles remain registered if a later build fails.

Profiles are local to the workstation under `%LOCALAPPDATA%/GNOME-Designer/projects/<repository-hash>/profile.json`, not committed to the repository. Each profile retains the toolkit, WSL distribution, scheme, viewport, scale, text size, high contrast, repository-local stylesheet entry files, manually registered repository-local bundles, manifest source directories and asset preferences. Project switching requires resolving dirty documents. Only one running designer may own a given project's session. **File > Reopen last repository** restores access to the previous project; document restoration is opt-in.

## Resource manifests and dependencies

The resource inventory reads standard `<gresources>` documents and lists each URI, prefix/alias-derived name and resolved source. It recognizes `resource:///...` references and known literal resource paths in UI, CSS, Vala and JavaScript sources. Meson discovery identifies literal `.gresource.xml` references and straightforward literal `compile_resources(..., source_dir: ...)` calls. The designer does not evaluate arbitrary Meson variables, functions or generated resources; specify the saved resource directories manually when necessary. File references are lexical hints, not a complete application dependency graph.

Use **File > New GResource manifest** or **Resources > Edit GResource manifest** to add, update and remove entries visually. Double-click a row to populate its editable fields. Prefix, file, alias, compression and supported preprocessing flags are available. Apply updates as one undoable document change, then save. The raw XML remains editable. The visual editor preserves unrelated elements and attributes but does not guarantee byte-identical formatting.

## Safe native compilation

Install `libglib2.0-bin` and applicable preprocessing utilities (the installation script includes `libxml2-utils`). Compilation uses `glib-compile-resources` through the WSL process bridge. The helper validates repository-relative paths, denies path traversal and symbolic links, rejects missing or ambiguous files, and checks duplicate resource URIs across selected manifests. It compiles snapshots of saved UTF-8 manifests into a fresh local preview cache outside the repository, then publishes the generation only after all compiler jobs succeed. The GTK worker registers the generated bundles before constructing its builder document and unregisters them on the next render. No source file or build output is modified.

Enable automatic compilation only for trusted repositories. Resource preprocessors, fonts and native image decoders operate in WSL; the preview is process-isolated, not a security sandbox. A project whose source directory contains the local preview cache is rejected by the compiler. Unsaved manifest edits are not compiled, and assets referenced by manifests are read from disk; save source documents before validating their bundled representation. Generated resources and dynamic Meson source directories are not built automatically.

## Native asset selection

Use **Resources > Select native GTK icon** while a widget is selected. The isolated worker lists icon names from the effective GTK icon theme, including available symbolic names. Filter names and click **Native preview** to render a selected icon using GTK. Apply the name to a writable string property (normally `icon-name`). Use **Resources > Select project resource** for indexed resource URIs such as a GtkImage `resource` property. Both pickers check the native property catalog, source revision and binding state. Object-valued file properties remain outside this picker implementation.

Project font loading uses process-local Fontconfig application font registration, not host font installation. Icon loading prepends discovered directories containing themes and adds compiled resource icon prefixes; it does not alter the host theme. The project profile can disable these features. Native font and icon settings are also included in interactive preview comparisons. Standalone automated quality-suite manifests retain their explicit independent settings.

## External changes and recovery

The repository watcher refreshes the resource inventory and optionally rebuilds saved bundles. Open source snapshots are checked against their original disk bytes every three seconds. The output panel reports conflicts. **Project > Reload selected clean document** explicitly accepts the new disk content; dirty documents are never automatically reloaded or overwritten. Use Save As to preserve a conflicting draft.

Every three seconds, the current tab order, selected document and unsaved draft text are saved to a local atomic session record. Clean shutdown stores only saved document paths after the normal save/discard prompts. When reopening a project, approve session restoration to recover drafts. A draft whose original file is missing, unreadable or differs from the stored fingerprint is restored as a new unsaved document with a recovered filename, not as an overwrite of the changed source. Recovery is limited to projects and the last successful autosave; it is not a backup service. Drafts are stored as local plaintext. Preview caches from a crash may remain in the project's local data directory and can be removed with the designer closed.

## Fixture and qualification

Open `samples/project-resources` as a repository. Its literal Meson call points to two saved asset folders. Enable automatic compilation and icons with theme `MajorisSample`; open `data/window.ui`, which contains both a resource URI and a theme icon name. The fixture is a discovery sample, not a standalone Meson project. The native renderer and actual GLib compilation must still be qualified on Debian WSL, and the Windows application built with .NET 11.
