# Zetl User Guide

Everything Zetl and Kastn can do, in detail. For a quick introduction, start
with the [README](../README.md).

- [The basics](#the-basics)
- [Tap and hold](#tap-and-hold)
- [Projects, buckets, and slips](#projects-buckets-and-slips)
- [Capturing](#capturing)
- [Replay and pass-through](#replay-and-pass-through)
- [Compose](#compose)
- [Templates and creation types](#templates-and-creation-types)
- [The Board](#the-board)
- [Kastn](#kastn)
- [Undo](#undo)
- [Settings and themes](#settings-and-themes)
- [Storage and privacy](#storage-and-privacy)

## The Basics

Zetl turns familiar keyboard shortcuts into two gestures:

- **Tap** the shortcut and the application in front of you behaves normally.
- **Hold** it (about a third of a second) and Zetl opens a capture, project,
  Replay, or Compose action.

While you hold, a small **hold indicator** in the top right of the screen
fills and completes the moment the hold fires. By default it's the detailed
overlay, which also shows the keys and how long you've held them on every
press, so you can see where a tap ends and a hold begins. Switched to the ring
alone, it only appears once a press is clearly a hold, so ordinary copies and
pastes never show it. Either way it can't take focus from the app you're in.

The system has three parts:

- **Chordl** is the tap/hold keyboard layer underneath.
- **Zetl** is the resident tray app for fast capture, replay, and output.
- **Kastn** is the companion workbench for browsing, organizing, editing, and
  publishing what you captured.

The guiding split: **capture and move on in Zetl; sit down and work in Kastn.**

Zetl lives in the notification area (the system tray). Its tray menu provides:

- `Open Board` and `Open Shift Board`
- `New Project`
- `Take the Tour`, which opens by itself on first launch: it measures your taps
  and holds, then walks through a quick note, a capture, a cut taken back with
  `Esc`, the Board, Compose, and the indicator style
- `Measure My Taps and Holds`
- `Notification History` and `Clear Notification History`
- `Pass-through On/Off for Now`
- `Settings`
- `Open Kastn`
- `Quit`

Only one Zetl runs per sign-in. Opening Zetl again, from the Start menu or your
app menu, shows the same menu in a small window instead of starting a second
copy. That is also the way in on desktops that show no tray icons, such as
stock GNOME on Linux.

> Windows keeps keyboard shortcuts and synthetic input from crossing between
> normal and elevated apps. If shortcuts don't work in an app running as
> administrator, run Zetl as administrator too. Windows' secure desktop (the
> sign-in and UAC screens) can't be reached at all.

## Tap And Hold

Tap a shortcut for what it always does; hold it for the Zetl action.

| Shortcut | Tap | Hold |
| --- | --- | --- |
| `Ctrl+A` | Normal select-all | Select all and capture it |
| `Ctrl+B` | Normal `Ctrl+B` | Open the Board |
| `Ctrl+C` | Copy; captured too while a project is active | Review and save what you copied |
| `Ctrl+J` | Normal `Ctrl+J` | Toggle between the Journal and your last project |
| `Ctrl+P` | Normal `Ctrl+P` | Flip pass-through for now |
| `Ctrl+R` | Normal `Ctrl+R` | Toggle Replay mode |
| `Ctrl+T` | Normal `Ctrl+T` | Start a project from a template |
| `Ctrl+X` | Normal cut | Open a quick note |
| `Ctrl+V` | Normal paste, or the next Replay item | Open Compose |
| `Ctrl+Z` | Normal undo | Undo the latest Zetl action |

**Lanes.** Zetl has two lanes, Main and Shift. Add `Shift` to use the Shift lane: `Ctrl+Shift+C`,
`Ctrl+Shift+X`, `Ctrl+Shift+V`, and so on. Each lane has its own active
project, so you can keep a Replay or data-entry project on one lane while the
other captures ordinary notes, or stays inactive. Lane names are configurable
in Settings.

**Changing what a hold does.** Settings → **Hold Actions** lists every tap and
hold rule with a menu of the actions it can run, including *Normal key
behavior*. A rule for file lists (File Explorer, the desktop, Open/Save
dialogs), or for Zetl's and Kastn's own windows, wins there over the rule for
anywhere. Inside Zetl and Kastn, a tapped `Ctrl+V` is an ordinary paste (never
Replay or pass-through), and copies aren't auto-captured. Inside Zetl's popups (quick
notes, captures, Compose, the Board) every hold is the normal key, so popups
never open on top of each other. **Reset to defaults** puts
everything back.

**Hold indicator settings** are at the bottom of the Hold Actions page:

- **Indicator:** *Detailed* (the default) shows the ring with the key name, a
  millisecond timer that stops when the action fires, and the action's name,
  on taps as well as holds. *Ring only* shows just the ring, from halfway
  through the hold delay. *Off* hides it.
- **Indicator position:** top right by default; also where popups open, at the
  mouse pointer, centered, or another corner. The pointer position is read once
  per press, so this works over a full-screen video too.

The hold threshold defaults to `353 ms`; it and the repeat suppression delay
are in Settings → Chordl Settings. The keys Chordl watches are defined in
[`hotkeys.json`](../hotkeys.json).

## Projects, Buckets, And Slips

A **project** contains buckets. A **bucket** contains ordered **slips**, Zetl's
name for a single note.

A slip can hold text, a picture, or both, plus optional details:

- title and body text, or a caption
- source, such as `copy`, `cut`, `compile`, or `replay`
- when it was created and in which capture session
- which application and window it came from
- picture dimensions, content hash, and asset information

New projects start with `Capture` and `Quick Note` buckets (changeable in
Settings) plus a protected `Scratch` bucket.

### The Journal

Each lane has its own active project, or none. Held captures made with no
active project go to the rolling **Journal**, the always-present default home
(`Journal` and `Journal Shift`). The Journal sorts slips into day buckets named
for the weekday and date, such as `Mon 07-06`.

The whole period's days are created up front (Mon–Sun for a weekly Journal,
every day of the month for a monthly one), so you can drop a note into a
*future* day as a reminder that's waiting when the day arrives. Each day holds
a `Capture` child for copies and a `Quick Note` child for quick notes, created
the first time you use them that day. `DayStartHour` sets when a new day
begins, for late-night work.

Selecting a bucket of your own in the Journal (anything that isn't a day or a
day's `Capture` / `Quick Note`) keeps copies going there until you select a
day again.

### Activating a project

Filing to the Journal doesn't make it active. A project becomes active only
when you choose it:

- saving a capture dialog with **Activate** on (on by default for a held copy;
  on for a quick note only when its project is already active),
- activating it from the Board, or
- `Ctrl+J`.

Dismissing a dialog with `Esc` never changes the active project. The tray icon
is green while a project is active and grey when none is.

Finishing a project sets it aside and clears it from its lane. It isn't
deleted or locked and can be reactivated later.

**Deactivate a quiet project after** (hours, off by default) switches a project
off once it has gone that long without a capture, so a forgotten project never
traps your notes. Every capture, including tapped copies, counts as activity.

## Capturing

### Copy capture

Tap `Ctrl+C` to copy normally. While a project is active (and auto-capture is
on), what you copied is also added to the active bucket.

With no project active, **When no project is active** in Settings decides what
a tapped copy does:

- **Don't capture copies** (default): copy and paste behave exactly as without
  Zetl.
- **Capture copies to the Journal**: every copy is saved to today's Journal
  `Capture` bucket, without activating the Journal.

The grey tray icon's tooltip names the current choice.

**Private copies are never captured.** Password managers and some other apps
mark a copy as private using the same signals Windows' own clipboard history
respects (`ExcludeClipboardContentFromMonitorProcessing`, a zero
`CanIncludeInClipboardHistory`, or `Clipboard Viewer Ignore`). Zetl checks for
them before reading anything: a tapped copy is skipped silently, and holding
`Ctrl+C` on one shows a short notice instead of a capture.

Hold `Ctrl+C` to review and route the copy before saving it. If nothing new
was copied, the hold opens the Board instead.

In the capture dialog, choose **+ New project…**, name the project, and use
**New bucket** to create its destination before saving. **Inside** nests a new
bucket under the selected one. New-project buckets and their selection survive
switching to an existing project and back; they are created only when you save
the note into the new project. The same flow works for held `Ctrl+X` quick notes.

Zetl captures:

- plain text
- rich text, keeping the HTML alongside a plain-text fallback
- pictures on the clipboard
- links that point straight at an image, which Zetl downloads and saves as the
  picture
- a copied `data:image/...;base64,...` address (what a browser's "Copy image
  address" gives for an inline image), saved as the picture without going
  online; one that isn't a readable image stays text

Pictures are stored as PNG project assets; copying the same picture again
reuses the stored file.

Some apps put text and a picture on the clipboard together; copying
spreadsheet cells is the usual case. Zetl keeps both on one slip, which acts as
text so Compose, Replay, and views see the table, with the picture alongside.
Kastn can switch which one the slip prefers.

For text, Zetl privately keeps the clipboard's HTML when there is any.
LibreOffice Calc copies also keep Calc's own cell formats, so Replay can paste
cells back with their formatting intact. Editing the slip text drops these
stored formats so Replay never pastes stale formatting. Clean exports leave
them out; archive exports keep them.

Downloading a copied image link contacts that link's server. Downloads time out
after 10 seconds, are limited to 25 MB, and fall back to an ordinary text slip
if the image can't be fetched.

### Quick notes

Hold `Ctrl+X` to open a quick note. It starts with the cut text when there is
any, and empty otherwise.

Filed to the Journal, a quick note goes to today's `Quick Note` child. In a
project, it goes to the bucket you last used for quick notes there, starting
with `Scratch`. `Alt+B` creates a bucket inline, and `Ctrl+Enter` saves.

Dismissing a quick note made from a cut pastes the cut text back, so nothing is
lost. Quick notes leave the clipboard alone by default; Settings can change
that.

### Capture origin

Zetl can record where a capture began:

```text
Microsoft Edge · Zetl roadmap — Google Docs · 10:42 AM
```

The levels are `Off`, `Application only`, and `Application and window title`.
Executable paths are never stored. Capture origin is private: it isn't part of
the slip's text, and clean exports remove it.

## Replay And Pass-Through

### Replay mode

Replay pastes a bucket back in the order you captured it, for ordered data
entry:

1. Turn on Replay with a held `Ctrl+R`.
2. Copy the values into the bucket in the order you need them.
3. Tap `Ctrl+V` in the destination app, once per value.

For each paste, Zetl places the next slip on the clipboard, pastes it, and
moves it to a review bucket once the app you're pasting into has actually read
it. If the app never takes it (a busy app can drop a paste), the slip stays
first in line and Zetl says the paste didn't land; your next `Ctrl+V` tries it
again. Replay's items are kept out of Windows clipboard history. Your own clipboard is set aside when Replay
starts and comes back, every format of it (rich text, spreadsheet data, file
lists, pictures), when the queue runs out or you turn Replay off. Between
pastes the clipboard keeps the item just pasted, so an app that's slow to read
it never gets the wrong thing. If Replay ends some other way (you change the
bucket on the Board or switch projects), your next ordinary paste puts your
clipboard back first.

A few clipboards can't be backed up, such as a file copied in File Explorer;
Replay still pastes and tells you the old clipboard can't be restored. It
never blocks your paste. If you copy something new during Replay, your new
copy wins and isn't overwritten when Replay ends.

Pasting into a file list (File Explorer, the desktop, an Open/Save dialog)
always pastes your files normally; Replay and pass-through stay out of it.

Text slips paste with the richest formatting the target accepts: Calc's own
formats, then HTML, then plain text. Picture slips paste as pictures.

If Windows refuses a paste, the slip stays in the queue. When the queue is
empty, the bucket goes back to normal. Fast taps are handled one at a time per
lane, so no slip is pasted twice, and the two lanes' queues run independently.
A Replay queue picks up where it left off after Zetl restarts.

### Pass-through

While a project is collecting your copies, not every copy belongs to it. A link
you copy to send a friend, or a phone number you paste into a form, was only
passing through on its way somewhere else. With pass-through on, a copy you
paste straight away doesn't stay in your project, so Compose and Kastn only see
what you meant to keep.

- It only touches copies Zetl collected on its own. A held `Ctrl+C` capture or
  a quick note is something you chose to keep, and never passes through.
- It only looks at your latest copy. If you paste something you copied earlier,
  it stays.
- Nothing is deleted. The copy moves to the project's **Passed Through** bucket,
  and holding `Ctrl+Z` puts it back.

Pass-through is off by default; turn it on in Settings. Either way, a held
`Ctrl+P` flips it for now: on for a break to chat while you're working, or off
just before pasting a quote into a draft you want to keep. Hold `Ctrl+P` again
to go back to your setting, or just keep going: after 10 minutes without a copy
or a paste, or when you switch projects, it goes back on its own. Each lane
flips separately, and the tray icon turns orange while pass-through is on for
now.

## Compose

Hold `Ctrl+V` to open Compose. It starts on the active project, or, with none
active, on the project you last added to, skipping consumable projects (those
with a Replay bucket). The project list puts recent
projects first, and picking another changes neither lane.

Compose can:

- select whole buckets or individual slips
- use the whole project or just the current session
- output `Formatted` (with or without the project and bucket headings),
  `Plain`, or `TSV`
- copy the result, or paste it straight away
- paste the last copied item
- paste selected slips without headings
- save the result into a bucket in any project
- keep slips separate or flatten them into one slip
- finish the source project

`Ctrl+Enter` pastes the result straight into the app you held `Ctrl+V` in; a
setting in Settings → Zetl makes it only put the result on your clipboard, for
you to paste yourself.

A `TSV` is just the table: rows of cells, with a bucket's column headers (from
its starting text) once at the top, and no project or bucket names. It goes on
the clipboard as tab-separated text and as an HTML table, so Excel and
LibreOffice Calc paste it straight into cells instead of asking how to split it.

Where you save is independent of the source, and saving doesn't change the
active project or bucket.

Compose in Zetl is text-only and doesn't list picture slips. Kastn's text views
keep readable picture markers, and its Markdown, HTML, and PDF output can embed
the pictures.

## Templates And Creation Types

Zetl and Kastn share a template catalog in `%AppData%\Zetl\templates\`.
Templates define a project's buckets, behavior, Compose defaults, TSV
settings, and optional starter cards.

- **Capture templates** create projects to collect into.
- **Consumable templates** create ordered Replay queues.

When Kastn starts a consumable template, its Temporary setting becomes a
per-use default: the new project can be kept, or deleted automatically when it
leaves its lane.

When a consumable's queue runs out, its lane goes back to the project that was
active before it started, and a temporary one is deleted. Starting a consumable
doesn't change the project a held `Ctrl+J` returns to.

Hold `Ctrl+T` to open the template picker. It opens on the template you last
started, so `Enter` runs it again. Kastn creates, duplicates, and deletes
templates; Zetl uses the same catalog and can start a template in either lane.

A **creation type** pairs a template with a default output view, so a project
starts with both an input structure and an intended result.

## The Board

The Board is Zetl's quick project workspace. From it you can:

- create, rename, activate, finish, and delete projects
- create, nest, rename, and delete buckets
- change the active bucket
- set Standard, Replay, Compose, and TSV defaults
- create, edit, and delete slips
- view picture thumbnails, previews, and captions
- export a project
- open the selected project in Kastn

`Scratch` and `Deleted` are protected buckets. `Scratch` is the quick-note
fallback in projects; `Deleted` holds slips deleted in Kastn and stays out of
capture, Compose, Replay, and pass-through.

Board shortcuts:

- `Alt+A`: toggle whether the selected project is active
- `Enter`: save a bucket name
- `Ctrl+Enter`: save a changed slip and close the Board

A Board opened by shortcut hides when you click away; one opened from the tray
stays open.

## Kastn

Kastn is the workbench over the same projects. Zetl remains the only writer to
project storage; Kastn talks to it locally and checks revisions, so neither
silently overwrites the other's changes.

Kastn provides:

- project cards, lifecycle actions, and handoff back to Zetl
- live browsing while Zetl keeps capturing
- a bucket/slip tree with drag-and-drop organization
- **Board Mode**, a Kanban view with drag-and-drop and card editing
- **Linked Slips**: wiki-style links between slips (`Ctrl+Click` or `F12` to
  follow) with a backlinks index
- search, plus source, session, and date filters
- autosaving editing with clear conflict resolution
- optional slip titles, Markdown formatting, and font, size, and color
- picture previews, capture details, and attaching or removing a picture
- switching a text-and-picture slip's preferred side
- delete and restore
- templates, creation types, and per-project views
- Formatted, Plain, TSV, Markdown, HTML, and PDF output

Views are always generated from the current slips; an exported document never
becomes a second copy you have to keep in sync.

More: [product direction](kastn.md), [workbench behavior](kastn-workbench.md),
and the co-editing [contracts](kastn-contracts.md) and [IPC](kastn-ipc.md).

## Undo

Hold `Ctrl+Z` for the main lane or `Ctrl+Shift+Z` for the Shift lane. The undo
history keeps the latest 100 Zetl actions for the session and covers:

- copy capture
- held-copy and quick-note saves
- Compose saves into a bucket
- copies set aside by pass-through
- Replay pastes and their review copies

Project and bucket management isn't part of undo yet.

## Settings And Themes

Settings live in `%AppData%\Zetl\settings.json` and include:

- starting Zetl when you log in (kept in Windows' own startup list, so turning
  Zetl off in Task Manager's Startup apps shows here too)
- capture origin detail and toast duration
- automatic copy capture, and what copies do with no project active
- quick-note clipboard behavior
- popup position (top center by default, centered, a corner, or at the mouse
  pointer); with several monitors, popups open on the screen you're working on
- default project buckets, Compose format and Ctrl+Enter behavior, and TSV row length
- Journal interval, day start hour, and quiet-project deactivation
- Hold Actions: what each tap and hold does, and the hold indicator
- Chordl hold and repeat timings
- Kastn autosave, startup, close behavior, reading view, and template handoff

**Popup opacity** (60-100%) is on the Theme page. It's a single setting that
applies in every theme rather than part of any theme file.

The theme editor controls the shared Zetl and Kastn colors, typography,
spacing, padding, and corner radius. Themes have light and dark palettes and
can be duplicated, reset, imported, and exported. Custom themes live in
`%AppData%\Zetl\themes`; an invalid or missing theme falls back to a built-in
one.

## Storage And Privacy

Everything is stored locally as readable JSON:

```text
%AppData%\Zetl\
  workspace.json
  settings.json
  kastn-state.json
  kastn-draft.json       # only while an unsaved Kastn draft needs recovery
  projects\
    Project-name-3f2a91\
      project.json
      assets\
  templates\
  creation-types\
  themes\
  views\
```

`workspace.json` remembers each lane's active project, Journal, and last
project, so routing survives a restart. Each project has its own folder, and
saving a slip rewrites only that project. If a write fails, Zetl keeps the last
saved state rather than carrying the failed change forward.

Older installs with a single `state.json` are migrated on first launch, keeping
`state.json.bak`.

### Project export

The Board exports a project as a self-contained `.zetl.zip` (`manifest.json`,
`project.json`, and `assets/`), in one of two modes:

- **Clean copy for sharing** removes application, window-title, and
  downloaded-image link details.
- **Archive copy** keeps where everything came from, for private backup or
  moving machines.

Export works from a snapshot and never changes the live project. Importing a
project isn't available yet.

### Activity log

Every notification is also kept in a protected `Zetl Logs` project, grouped by
day. It's never made active, and old entries are trimmed so it can't grow
without limit. Notification History in the tray shows recent messages.
