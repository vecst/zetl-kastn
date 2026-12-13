# Kastn layout discussion

Prepared December 12, 2026 from Lukas's attended Ubuntu/Mint feedback and the
current workbench. The first layout pass is available in the local build.

The project workspace now has one toolbar row, with font, size, bold, italic,
and color visible and other tools grouped under Paragraph, Style, and Insert.
File, Edit, View, and Help are in the far-right menu. The three panes fill the
space previously taken by the outer frame, and the font picker lists installed
families. Bold and Underline now render on selected words directly in either
editor. Double-click a text slip in the center to edit it in place. Both
editors share the draft, and the toolbar applies these commands to the last
editor selection.

Italic, strikethrough, inline code, links, font family, size, and color also
support a word selection. Paragraph and block commands still target the slip.
In the center list, Ctrl-click toggles slips and Shift-click selects a range
in the displayed order. Click a bucket heading to select it in the tree, or
double-click to edit its name in place. Enter, clicking outside the field, or
moving focus to another control saves the name and closes the field. Escape
cancels the edit.

## Your direction

- Kastn is the area most in need of a UI/UX overhaul.
- The top ribbon should resemble Word/LibreOffice, with all text editing tools
  moved into it and room for additional tools. Use a single compact row with
  menus; the LibreOffice screenshot is a reference, not a request to copy its
  two rows or full tool inventory.
- Keep the slip editor on the right. Moving its editing controls into the
  ribbon should make that pane feel less cluttered and free space for content.
- Group should work on the selected items. Groups containing slips should be
  placeable between ordinary slips; a special Group bucket is an acceptable
  option, with the ordering/container design still open.

The detailed grouping report remains in
[the roadmap](kastn-roadmap.md#grouping-feedback--december-11-2026).

### Compact ribbon and direct text formatting — December 13

- Move the current File, Edit, View, and Help menus into a hamburger menu on
  the far right, using the existing top area for ribbon icons. Lukas estimates
  nearly 50 pixels of available height; validate that against the screenshot
  and actual layout before sizing the controls.
- The supplied Paint comparison shows removal of the outer workspace frame
  and inset around the project header and three panes. The panes expand
  toward the window edges while retaining their individual surfaces and
  separators. This clarifies the earlier container-removal proposal.
- Support selecting only part of a slip's text and applying bold or underline
  directly. The editor should display the formatted words without exposing
  Markdown markers or requiring Markdown knowledge. This is a text editing
  behavior requirement as well as a toolbar relocation; the editing model and
  saved-format compatibility still need investigation.
- Populate the ribbon's font picker from fonts installed on the current
  system, including user-installed fonts, instead of the current fixed list
  of eight families. Keep a Default font option. This concerns slip/content
  font selection; no application-wide UI font change is requested.
- Preserve a saved font name when moving a project to a computer without it;
  identify the missing family and render with a fallback without silently
  changing the authored choice. System-family enumeration already exists in
  `Zetl.UI/ZetlFontFamilies.cs`. Arbitrary-family PDF embedding needs separate
  investigation because the current PDF resolver supports a limited family
  catalog and otherwise substitutes its fallback.

### Supplied sketch — December 13

Saved the annotated sketch and current-layout reference under
`artifacts/kastn-layout-20261213/` as `ribbon-layout-sketch.png` and
`current-layout-reference.png`.

- The sketch places editing icons in the top area above the project header;
  List/Board, search, Filters, and Close Project remain on the header row.
- The three-pane arrangement remains, with less surrounding padding/frame.
- Lukas explicitly confirms the old right-hand formatting tools are left in
  the crude sketch only for convenience: they move to the ribbon. Their former
  space becomes available to the right-hand slip editor.
- Treat the pasted toolbar as a visual placement reference. The exact command
  inventory still needs mapping to Kastn's supported editing behavior.
- Confirmed: ribbon formatting targets the last text selection in either the
  center editor or the right-hand slip editor. Clicking ribbon buttons or
  opening their menus must preserve that selection and its editing target.
- Confirmed: use one compact row with menus. The pasted toolbar came from
  LibreOffice Writer and illustrates placement; Kastn does not need all those
  tools or two rows.

## Workspace before the toolbar move

The [main window](../Kastn.App/MainWindow.axaml) defaults to 1380 x 820, with
a minimum of 1180 x 620. The project workspace has a 300-pixel tree, a flexible
central reader/Board, and a 360-pixel right Detail pane, separated by splitters.
The right pane switches between Editor and Details.

The editor shares its vertical space with font family/size/color, emphasis,
lists, block kinds, alignment, formatting advisories, bucket-style inheritance,
and picture actions. These controls wrap inside the narrow right pane, leaving
less space for the actual slip. Details also exposes capture provenance and
technical fields, which are useful but not needed for every edit.

Kastn already has separate project, template, view-authoring, and creation
screens. Decide the ribbon's scope across those screens rather than assuming
every tool should always appear.

## Starting layout to discuss

Keep the left navigation and central reader/Board as a starting point. The
confirmed direction is a Word/LibreOffice-style top ribbon for all text editing
tools, with the slip editor remaining on the right. Organization commands and
the precise ribbon groups remain to be discussed. Keep pane widths adjustable.

| Area | Discussion proposal |
| --- | --- |
| Top | One compact row of text editing tools and menus; File/Edit/View/Help in the far-right hamburger. Exact groups remain open. |
| Left | Project/bucket/slip navigation and organization. |
| Center | Document reading/preview or the existing Board view. |
| Right | Slip content first; open metadata/details when needed. |

First explore reusing the existing top area for a compact ribbon, following
the December 13 direction, rather than assuming another full row is needed.
Compare usable content space at the minimum window size as well as on the
large test display. Use Lukas's annotated screenshot as the reference for
container removal and show the same example project and selected slip.

## Decisions for the conversation

1. How should text editing tools be grouped within the ribbon?
2. Which commands deserve permanent visibility, and which belong in contextual
   groups for text, pictures, buckets, or multiple selected items?
3. How should menus/overflow adapt the single row at narrower window widths?
4. Where should Details/provenance live, and how should reading, editing, Board,
   and publishing switch without losing the user's place?

## Preserve while changing the layout

- Existing commands, keyboard navigation, autosave, conflict handling, and the
  ordered undo/redo history.
- Text selection/caret when using formatting tools, and a clear target for
  actions on one slip, multiple slips, or a bucket.
- Live capture/co-editing with Zetl, text/picture editing, and export behavior.
- Readable controls and usable editor space at 1180 x 620 and display scaling.

After those choices, sketch the workspace and map existing controls into it
before implementing the first UI slice. The grouping behavior and mixed
slip/group order should be discussed together with the interaction design.
