# Majoris design system enforcement (0.20.0)

GNOME-Designer remains a visual-only tool. The audit operates on GTK Builder XML and theme source, not application behavior. It does not execute project build scripts, modify system settings, or save corrections automatically.

## Configure the policy

Open **Theme > Design system settings**. The dialog edits an independent copy; Cancel discards it. Choose whether to save a repository-specific policy (stored in the local DesignerProject profile) or the workspace default. Saving the workspace default from an open repository clears that repository's override. Existing workspace rules from earlier releases remain compatible. The local configuration does not alter the source repository.

| Rule ID | Default policy and evidence |
| --- | --- |
| `spacing` | 0, 2, 4, 8, 16, 32, 64, 128 logical pixels; explicit XML margin/spacing and CSS margin/padding/spacing values. Typography letter spacing is separate. |
| `radius` | 8px or square (0); explicit CSS border radii. |
| `duration` | 0, 128, 256ms; literal CSS duration longhands in milliseconds or seconds. |
| `primary` | #6366F1; literal definitions of configured primary token names. |
| `font` | Plus Jakarta Sans; explicit primary font-family and native Pango font descriptions. |
| `titlebar` | 30px; explicit titlebar requests or conflicting CSS height constraints, and native logical height. |
| `headerbar` | 47px maximum; explicit headerbar requests and CSS constraints, and native logical height. |
| `controls` | Right-aligned window controls; explicit GTK decoration-layout, WindowControls side, and native WindowControls allocation when parent geometry is available. |
| `dock-size` | Uniform square named dock icon allocations and explicit CSS dimensions. Optional exact logical size (0 means uniformity only). |
| `menu-spacing` | Optional literal context-menu item padding target, plus generic spacing checks. Cross-source differences are reported by `consistency`. |
| `menu-icons` | Explicit image widgets/icon properties or GMenu icon attributes within clearly identified context menus; never automatically removed. |
| `consistency` | Compare explicit comparable CSS declarations across repository files in the same configured appearance variant. |
| `scan` | Unreadable, malformed or unsupported input diagnostics. |

The geometry tolerance defaults to one logical pixel. The dock size is intentionally not fixed to 48 or 96 by default: configure a target where the intended logical size is known. Context-menu padding has no invented default; configure it or use cross-source comparisons. Named chrome/dock/context components are recognized by explicit type, IDs, CSS node names and common Majoris class names, not by arbitrary application JavaScript.

Set each rule to **Off**, **Info**, **Warning** or **Error**. Exceptions require a rule ID, path wildcard, target wildcard and a nonempty reason. Paths are repository-relative when a project is open; `/` and `\` are equivalent and matching is case-insensitive. `*` matches any text including directory separators; `?` matches one character. Example: rule `font`, path `terminal/*.css`, target `*`, reason `Terminal uses a monospace font`. Suppressed findings remain available in the audit and JSON report but cannot be corrected. Disable a comparison rule separately if a component intentionally varies across applications.

## Repository audit and corrections

1. Open `samples/design-system` as a repository, or a real Majoris project. Open any UI/CSS file. Current-document findings appear in Problems while editing.
2. Use **Theme > Validate open documents** or **Validate repository** for a read-only summary. Repository discovery uses `.ui`, `.glade`, `.css`, `.scss` under the repository, skipping hidden/build directories and linked files. Existing open drafts take precedence over saved source. Files with ambiguous duplicate open paths are excluded with a diagnostic.
3. Open **Theme > Design audit / repository corrections**. Filter by rule, severity, path or target, and optionally show suppressed/off findings. Source navigation opens the reviewed document and selects its source range. Export JSON for review or version-independent issue tracking.
4. Check the individual literal fixes to apply, or select all visible fixes. **Review changes** displays before/after source for each affected file. **Apply selected fixes** confirms the batch, checks original in-memory text and saved-file fingerprints, and opens changed documents as unsaved edits. Each affected document has one undo step; there is no cross-document undo stack. Save each reviewed file explicitly or use Save all. Cancel never writes source files.
5. **Theme > Review current document corrections** uses the same staged workflow for only the current document.

Automatic fixes are restricted to simple CSS pixel spacing shorthands, single literal radii, a single literal duration, recognized primary hex token values and plain XML integer spacing properties. Original XML comments, attributes, whitespace, bindings and CSS surrounding text are preserved. No correction is offered for SCSS, complex/nested or unsupported CSS, multi-value duration lists, computed expressions, references, geometry, fonts, icon removal, window decoration arrangement or cross-file differences. Checks may still report a review finding on a complex source expression. Nearest allowed scale value wins; ties choose the smaller value. The audit never guesses which application's style should be the authoritative design. Multi-file preflight is performed before staging; external edits after staging are also protected by SourceDocument's existing save checks.

Comparison uses the existing Theme Token Workspace's Shared/Light/Dark assignments. Only unconditional, non-state, ungrouped literal declarations of recognized component roles are compared. Different variants are not compared with one another. Unassigned files are Shared. A cross-source finding is evidence of differing declarations, not of different computed native styles; review toolkit/provider and component context. CSS in Sass source is only partially understood. Generated/project-specific layout code, unknown role names and dynamically built menus remain outside static analysis.

## Native compliance

Render a source UI at standard text scale; choose **Theme > Inspect native design compliance**. This checks current logical GTK allocations for recognized chrome, and native Pango font descriptions (not a font availability guarantee). At large text scale, the chrome size checks are skipped to avoid suggesting changes that defeat accessibility. GTK minimum/request constraints are never equated with actual widget height. For window controls, allocation is a review hint, not a complete reconstruction of decoration buttons.

In a running, unfrozen integrated Shell preview, the same command checks visible, mapped, explicitly named dock actors. Actor allocation may include wrapper padding; compare actual icon textures manually when necessary. It does not edit Shell JavaScript, inspect arbitrary GDM actors, or assert universal visual compliance. A lack of findings is not a complete validation.

## Verification boundaries

The C# core and WinForms UI require the .NET 11 SDK and Windows qualification. The native GTK3 fixture tests only verify real Builder, headerbar allocation and representative corrected CSS, not the C# engine. See [VERIFICATION.md](VERIFICATION.md).
