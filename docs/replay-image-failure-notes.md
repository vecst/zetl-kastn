# Replay image failures and optional skipping

Recorded from Lukas's Mint testing on December 12, 2026. **Notes only; deferred
at the user's request.** No Replay behavior, settings, or saved slips changed.

## Reported behavior

Lukas captured an image for testing, then switched to testing Replay without
changing buckets. While working through pastes from that same bucket, the image
produced an error. The error wording did not explain the situation well enough.
The initial report alone did not establish which step failed. Subsequent log
inspection below narrows this to a sent paste whose content was not read by the
text destination, followed by a successful read in Drawing.

### Successful workaround

Lukas subsequently opened **Drawing**, pasted the image there successfully,
then returned to **Notepad** and continued Replay. This is attended evidence
that the image can be replayed to a suitable graphics destination and that the
mixed queue can continue across destination applications. It supports retaining
image Replay. Subsequent log inspection corroborates destination compatibility
and establishes the exact message; there has been no new injected reproduction.

Preserve this workflow in any future error-handling change: a user should be
able to direct an image to a graphics app, then continue text slips in a text
app. Optional skipping must not replace or obstruct this successful path.

### Diagnostic inspection

With Lukas's permission, inspected Mint's diagnostics and the Replay staging/
consumption path. The text editor is **Xed** (`/usr/bin/xed`), called Notepad in
the attended report; Drawing is `/usr/bin/drawing`.

The same queued item, short ID `e3d84112`, records six attempts between
20:41:10 and 20:44:56 with `sent=True`, `read=False`, and approximately 1.5-second
read timeouts. The corresponding toast is:

> Paste didn't land; Capture item kept. Press Ctrl+V to try again.

At 20:47:21 the same item records `sent=True`, `read=True` after 4 ms and is
archived to Capture Review. This matches Lukas's successful paste in Drawing.
The following slips are read successfully, and Replay completes at 20:47:48;
another text Replay run completes at 20:48:22.

`ZetlShortcutCoordinator` stages the item, sends paste, waits for its clipboard
content to be read, and retains an unread item instead of consuming it. The
observed sequence supports Lukas's explanation that the text destination could
not use the image; it is not a missing image asset or a rejected paste injection.
An unread-content timeout does not itself prove a destination explicitly
reported an unsupported format. Future wording should convey this distinction
without claiming to detect more than Zetl observes.

Potential wording for this case: **"This image wasn't pasted. It's still queued;
try an app that accepts images."** Wording remains a discussion item, not a UI
change.

There are also separate clipboard-backup warnings (`1 of 2 formats` could not
be obtained) before some retries and successful pastes. Those explain the
previous-clipboard restoration warning and should be investigated separately;
they do not establish that the queued image itself was corrupt or unsupported
by Replay.

## Product direction

Keep image support in Replay. Mixed text and image slips are useful, including
workflows inside graphics applications. Removing image Replay support is not
the requested solution.

Improve the failure message so it identifies the image paste that failed,
explains the slip's status, and makes the available next action understandable.
Do not report a skipped or failed image as successfully pasted or consumed.

## Optional setting to discuss

Lukas proposed an optional fallback when an image paste fails:

- Continue to the next eligible text slip.
- Mark the failed image as unused/skipped for the current Replay session, so
  subsequent pastes do not repeatedly attempt it during that session.
- Retain the image for a later suitable workflow/session; this is not deletion
  or removal of image support, and must not masquerade as successful use.

This is a proposed setting, not an agreed default or implementation. Before
designing it, discuss what defines/resets a Replay session and how skips relate
to lanes/buckets, and establish which paste failures Zetl can actually detect.
A destination silently ignoring image clipboard data may differ from an
explicit clipboard/injection error; do not assume all failures are observable.
