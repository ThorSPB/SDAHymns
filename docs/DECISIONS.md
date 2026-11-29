# SDAHymns — design decisions log

Why the app is the way it is: the evidence, the decision, how it was verified. `CLAUDE.md` holds the
resulting *rules* and cites entries as **(Dn)**. This file is **not** auto-loaded — read an entry when a
rule cites it or before changing what it covers.

## Adding an entry

- Append at the END: `## D<next> — <title> (YYYY-MM-DD)`, then the evidence, the decision, the verification.
- `<next>` = highest number + 1: `grep -oE '^## D[0-9]+' docs/DECISIONS.md | tr -d '#D ' | sort -n | tail -1`.
- Never renumber or rewrite an entry; append `**Correction (YYYY-MM-DD):**` instead.
- In the same commit, add or update the one-line rule in `CLAUDE.md` with `(D<next>)`.

---

## D1 — Hymn decks are read in-process and verified against LibreOffice (2026-11-29)

The library is two formats behind one `.PPT` extension (crestine 737–920 are OOXML), so `DeckReader`
dispatches on magic bytes. A PowerPoint 97 slide's text lives in three places — placeholder blocks in
the document's SlideListWithText, a text box's own atoms, and WordArt shape properties — and must be read
from every shape in on-screen order. Reading one source dropped every stanza of 157 hymns in v0.8.0 (#25,
fixed in #28).

That bug survived a "cross-validation" because both readers compared were written with the same fallback.
The oracle is now LibreOffice (`scripts/verify-decks/`): an independent import, compared word-for-word with
what the app projects. All 1,256 decks agree as of #29.

## D2 — The default projection mirrors the PowerPoints; everything else is a preset or a setting (2026-11-29)

The operator: "the default will be something that is similar to what PowerPoints now render so the
transition between the old and new app is smooth"; new looks are presets people can pick, and every extra
feature is optional ("small details ... that you can use if you want to make it better fit how you wanna
use it, all optional").

Measured from all 1,256 decks (LibreOffice copies, `a:rPr`/`a:pPr`): font **Georgia** (32,617 runs; Times
New Roman next), **left**-aligned, stanza number **inline** at the start of the first line (3,734 of 3,735
stanzas), `Refren:` on its own line above the refrain, white on black (some smaller books black on white),
title slides gold `#FFDD4B` (all of crestine), numbers gold in crestine 737+, 40 pt on a 540 pt-high slide
(= 80 px at 1080; the auto-fit lands at 78 px for 4:3).

Default preset "PowerPoint": Georgia (Gelasio bundled as its metric-compatible fallback — Georgia can't be
redistributed), left-aligned, inline number, `Refren:` line, gold title and captions (the operator wants
gold as the default), no book name on the title slide, adjustable safe area. The centred, caption-above
look from the redesign is the "Modern" preset.

## D3 — The show ends like PowerPoint: an end slide, then the next press closes (2026-11-29)

After the last slide, Next shows a black end slide with a small line at the top ("Sfârșitul expunerii de
diapozitive. Apăsați orice tastă pentru a ieși."); the next Next/Enter/click closes the display window.
The operator: closing must never be confusing, so the projector doesn't get in the way of whatever is
shown next. Blank (B) is a deliberate, separate action: black, window and place kept.

## D4 — Romanian is the default UI language (2026-11-29)

The operators are Romanian church members; English stays available.
