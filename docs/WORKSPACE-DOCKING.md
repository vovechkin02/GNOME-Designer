# Workspace docking

GNOME-Designer 0.8.0 replaces the four fixed, swappable docking slots with a recursive layout of independent tools. No external docking library is required. The designer's application and preview documents remain in their existing central document surface; docking changes only the Windows tool workspace, never GTK XML, CSS, or repository files.

## Tools

Project, Toolbox, Outline, CSS rules, Tokens, Properties, Problems and Output are independent tools. The default grouping is Project/Toolbox at left, Outline/CSS rules/Tokens and Properties at right, and Problems/Output below the document area. Each group has a title bar and tab strip. The active tab determines which tool the title-bar options, auto-hide and hide buttons act on.

## Docking with the mouse

- Drag an individual tab to move that tool. Drag a group title to move every tab in the group in its existing order.
- Hover over a tab to insert before or after it; the insertion indicator shows the destination. Drop on the center of a tool group to merge tabs. Reordering within the same group uses the insertion indicator as well.
- Hover over a pane to display the docking compass. Left/right arrows split the target into columns; top/bottom arrows split it into rows. The center tile merges tabs. The highlighted outline previews the prospective docking region. Small panes use the nearest edge or center rather than showing a compass that will not fit.
- Drop near an outer edge of the main workspace to create a split spanning that edge of the workspace. Nested splits can be created beside other groups or the document surface, including within floating windows.
- Drag outside all workspace windows to create an owned floating window. Move and resize it using its title bar and borders. Drag its tabs or group titles back into the main workspace or another floating window. A floating window can contain multiple nested split groups.
- Press Escape or right-click during a drag to cancel. A drop on the middle of the document surface, an invalid self-split or non-target interior chrome leaves the layout unchanged. The document surface cannot be floated, hidden, auto-hidden or merged with tool tabs.

All eight tool controls and the document surface are retained across layout rebuilds; source text, control state and preview objects are not recreated. Empty groups are removed and their redundant parent splits collapse automatically. Docking gestures do not enter the GTK/XML document undo history.

## Docking commands

The ellipsis button in each group header, or a right-click on a tool tab, opens the tool's docking menu. The same commands are available in the auto-hide flyout. Use **Dock as tab in**, **Split beside**, **Dock at workspace edge**, **Float tool**, **Float entire group**, **Auto-hide on edge**, or **Hide tool**. These commands provide an alternative to dragging; selecting a target from a menu is useful for very small panes or overlapping windows. Closing a floating window returns its tools to the main workspace rather than destroying or hiding them.

## Auto-hide and hidden tools

The pin button parks the active tool on its current preferred workspace edge; the menu can choose any of the four edges explicitly. Auto-hide strips appear only when they contain tools. Hover for a short interval or click a strip entry to open a flyout; a click also focuses the tool. The flyout covers a portion of the document/tool workspace, without changing split ratios. It closes after the pointer and keyboard focus leave it, or when Escape is pressed. Click the pin in the flyout to dock it permanently. Opening a context menu or an owned modal dialog suppresses automatic dismissal.

The close (×) button hides the active tool without keeping a strip entry. **Workspace > Show tool** opens a hidden tool in a main-tree group, shows an auto-hidden tool in its flyout, or focuses an already docked/floating tool. **Workspace > Show and dock all tools** restores hidden, auto-hidden and floating tools. A surviving previous group is preferred; if it no longer exists, the tool is split beside the document on its remembered/preferred edge. Members returning to a vanished group are reunited where possible. This is a logical return location, not a reconstruction of deleted split ancestors.

## Persistence and recovery

The layout is stored in the existing per-user `%LOCALAPPDATA%\GNOME-Designer\workspace.json` when the main application closes successfully. The versioned layout includes the split tree and proportions, ordered tool tabs, selected tabs, floating split trees and screen bounds, auto-hidden/hidden entries, and return-group metadata. Floating bounds are clamped to a current monitor working area on restoration. The currently open flyout is transient and is not reopened automatically.

Existing four-slot positions and floating groups from 0.7.0 are migrated; old pixel-based splitter distances are not migrated because the tree now uses proportional splits. Invalid or unknown-version layouts fall back to the legacy/default arrangement. **Workspace > Reset dock layout** restores the default grouping, without resetting preview preferences or changing repository files. The legacy fields are cleared on the next successful save.

## Qualification

Run `tools/build.ps1` to compile the .NET 11 solution and run the platform-independent model tests. In an interactive Windows desktop session, additionally run:

```powershell
powershell -ExecutionPolicy Bypass -File tools/build.ps1 -WorkspaceSmoke
```

The smoke test checks live-control lifetime, floating split restoration, off-screen recovery, auto-hide flyout, hidden tool recovery, floating close, restore-all, reset and shutdown. It does not synthesize drag gestures. See the 0.8.0 section of [VERIFICATION.md](VERIFICATION.md) for the manual docking matrix.

This is a purpose-built WinForms docking manager, not Visual Studio's docking engine. Flyout dimensions are fixed DPI-scaled defaults; named layout profiles, drag-to-auto-hide strips and document-tab rearrangement are not implemented. The native drag/capture behavior, focus transitions, mixed-DPI monitor movement, keyboard splitter handling, screen-reader behavior and repaint performance still require actual Windows qualification. Existing GTK/WSL, Shell and VM preview functions remain unchanged but must be regression-tested in the new layout.
