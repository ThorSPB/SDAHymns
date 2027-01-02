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

## D5 — Search forgives everything a person would forgive, and ranks exact forms first (2026-11-30)

The operator: case and Romanian diacritics must never matter ("the old app cares about both and it's very
stupid"), the search should be "as smart as possible", but an exactly typed form (capitals, ș/ț) may rank
first. The previous search already folded case and diacritics but matched titles only, needed the exact
word order and spelling, and ranked nothing but an exact number.

Search matches titles and lyrics, folding case, diacritics (both ş/ș spellings), punctuation and word order,
and tolerates a typo in longer words. Results come in two sections, titles first, then lyrics with the
matching line. Within a section: exact form > starts with > all words in order > all words > typo-tolerant.

## D6 — Text size always fits; per hymn or per slide; an optional ceiling (2026-11-30)

The operator: the size is "dynamic, never higher than what would make it not fit"; two modes, the biggest
size that fits every slide of the hymn (default — sizes jumping between slides look worse) or the biggest
per slide; plus an optional user ceiling ("dynamic but never bigger than X"). Default: per hymn, no ceiling
beyond fitting (`MaxFontSize` 0 = none). Supersedes the fixed caps in D2's preset.

## D7 — The queue is explicit and runs as one show (2026-11-30)

Enter always shows the typed hymn now; adding to the queue is a separate action (+ / Ctrl+Enter, or from a
search result). An open hymn never sends a new one to the queue by default.

With hymns queued, the last slide is followed by the end slide as usual, but it names what comes next; the
next press shows that hymn's title slide (when auto-advance is on — otherwise the press closes, as D3). Back
walks back across hymns, as far as the show goes; the remote can jump to any queued hymn in any order. The
history is dropped when the display closes.

Queues are kept automatically, named by date, in a history; renaming one moves it into the user's saved
queues, apart from the automatic ones.

## D8 — Customise everything, but layer it (2026-11-30)

The operator wants as much customisation as possible ("that's one of the things that makes an app good")
while the default stays "simple, modern and straightforward" for people who just want it to work. Settings
are layered: a small set of everyday choices up front, everything else in an advanced area. Per-book chip
colours stay as designed; making them customisable is a later option.

## D9 — The design system is generated from the design repo, never copied by hand (2026-11-30)

The redesign lives in `~/projects/sdahymns-penpot` (Penpot file, `SPEC.md`, `tokens.json`, `strings.json`,
`penpot/icons.json`). `tools/design-sync/sync.py` turns those into `Styles/Tokens.axaml`,
`Styles/TextStyles.axaml`, `Styles/Icons.axaml` and `Localization/Strings*.resx`; strings the design does not
carry live in `tools/design-sync/app-strings.json`. Hand-copied hex values and labels drift within a week;
a generator keeps one source. Icons are Lucide strokes drawn by `Controls/Icon` (Avalonia's PathIcon fills).

Verification: the headless renderer (`tools/SDAHymns.Render remote`) draws the remote in the design's states;
compared side by side with `exports/remote-*.png` (sizes 320×578 / 410 / 372 / 52 match).
Found while doing it: joining several `<path>` elements into one geometry made a later element's leading
relative `m` start where the previous one ended (×, ↵, ⌫ drew broken); the generator now treats each
element's first `m` as absolute.

## D10 — One show: one presentation, one display window, shared by every window (2026-11-30)

`MainWindowViewModel` (the presentation) and `IDisplayHost` are singletons: the remote, the main window and
the display window drive and render the same show. Before, the remote and the main window each made their own
presentation and display window, so the main window opened from the remote showed something else.

Blank (B) keeps the display window and paints it black; a slide press on a blanked screen brings the slide
back without moving (a press must never skip a slide the congregation has not seen). Esc closes the display.
Data services and `HymnsContext` are transient, so two windows never share a busy EF Core context; the remote
also runs its own lookups one at a time (typing "24" fast starts two).

## D11 — The user's database lives in their data folder; updates merge the shipped hymns in (2026-11-30)

`Resources/hymns.db` sits in the app folder, which every update replaces: settings, favourites, profiles and
kept queues were lost on each release. Now the app runs on `%AppData%\SDAHymns\hymns.db` (the local data
folder elsewhere; `SDAHYMNS_DATA` overrides). The first start copies the shipped file there. Later starts back
it up (`hymns.db.bak`), apply new migrations (schema, built-in profiles), and, when the shipped file's SHA-256
differs from the one last merged, replace books, titles and verses, matched by book and number. The user's
hymn rows keep their ids, so queues, recordings and statistics keep pointing at them; favourites and history
columns are never copied. Columns are read from the schema, so a new column travels without a code change.
If preparing the user's copy fails, the app starts on the shipped file. Showing hymns matters more than
keeping settings.

Verification: `UserDatabaseTests`. An update with a corrected title, a corrected verse, a new hymn and
reshuffled ids keeps the favourite, the access count, the queue's hymn id and the remote's settings. An
unchanged shipped file merges nothing.


## D12 — The main window previews; only Afișează pe ecran projects; updates install when the app closes (2026-11-30)

The main window is rebuilt on the design (SPEC §7): books, collections and RECENTE on the left, the book's
hymns or sectioned search results in the middle, a stage on the right. Selecting a hymn (or Ctrl 1–5)
previews it, on the slide a lyrics hit matched; the projector changes only on *Afișează pe ecran* / Enter,
which puts the hymn up on the previewed slide. When the staged hymn is the live one the stage shows the
live show, red-framed, and its controls drive it. `SlideView` renders an `ISlideSource`: the live show or a
`SlidePreview`, so previews and thumbnails never touch the show; both walk `SlidePlan`'s stops.

Settings come in two levels (D8): Esențiale (screen style, text size per hymn / per slide with an optional
ceiling, projector screen and format, remote size and card, language) and, behind *Setări avansate*, the
queue page and the existing profile editor, shortcuts and audio windows (not redrawn yet).

Updates: before, the update banner lived only in the old main window, so remote-only users never updated.
Now a new version downloads in the background, installs when the app exits (Velopack
`WaitExitThenApplyUpdates`, silent, no restart) and the remote and the main window offer *Repornește* now.
Nothing restarts the app during a service.

## D13 — The operator's first-use round: defaults, steadiness, motion, every window on the design (2026-12-01)

After using v0.14 the operator asked for, among others:
- **Remote**: it opens in the bottom-right corner, right above the taskbar, **locked** there (a pin in its
  header toggles the lock), **not on top** by default. Old preferences are upgraded once
  (`RemoteWidgetSettings.Upgrade`, `PrefsVersion` 2). The size never changes for everyday actions: the queue
  takes the number pad's place at the pad's height and scrolls. Without the pad, the queue opens downwards
  or to the left — both kept behind a debug switch in the ⋯ menu until he picks one. Menus are drawers that
  slide open under the header or the field (`Controls/Drawer`), so nothing floats over the remote or jumps
  when an option changes the layout. The book chip shows the book's icon (church, tent, compass, sparkles,
  flame); without the pad only the icon. Digits are 24 px.
- **Projection**: on the title slide only the number is in the title colour (gold), the title in the text
  colour. Every lyrics slide of a hymn is drawn in one box (the widest and tallest of its screens) placed
  once, so the text's left and top never move between slides; only the right and bottom edges do.
- **Queue**: *Continuă cu următorul imn* is **off** by default (`QueueGoesOn`, a new key so v0.13's saved
  `true` doesn't carry over). A queue empties itself when the display closes with nothing left waiting; it
  stays in ISTORIC, which now keeps every queue.
- **Main window**: draggable, its own centred rounded window buttons, settings as a gear at the right, back
  and forward (mouse side buttons, Alt ←/→), the sidebar folds to an icon rail and the list folds away,
  kept queues (ISTORIC / SALVATE: load, append, rename = save, delete), drag-to-reorder.
- **Settings**: no "advanced" switch (always listed); the projector is a map of the screens; several
  screens can be chosen and the show is mirrored on each, plus an optional windowed projector for OBS.
  The language switches live (`{l:Str}` is a binding).
- "Diapozitiv" is not a word he uses: the UI says *slide*.
- Motion: button colours ease, presses give, toggles slide, drawers and panels animate, pages fade in.

Verification: tests for the remote's preferences upgrade, the queue emptying, the main window's navigation
(302 total); headless renders of every state (remote drawers both ways, queue in the pad's place, the rail,
the folded list, the screen map) and the slide edges measured on hymn 463 (left 149–152 px on every slide).

## D14 — One shortcut table for both windows; timings recorded per screen (2026-12-01)

Keys were hard-coded in the remote and the main window, so the shortcuts page edited a table nothing read.
Now `IHotKeyManager` holds the design's actions (SPEC §9), each with the windows it acts in
(`ShortcutTable`, scope Remote / App / Both), and both windows ask `ShortcutKeys.Action(...)`. Fixed,
not editable: typing digits and letters into the remote's field, Esc clearing it, Ctrl 1–5, and the
remote-clicker aliases ↓ ↑ Backspace. Bare digits are refused as shortcuts (they type the hymn number).

Record timings saves one timing per screen, keyed by the screen's first section ("0" = the title,
"k" = the screen holding section k − 1), so the same recording drives any profile's slides; the live
show maps a key back with `RecordTimingsViewModel.StopFor`. The old key was the stanza number, which
could not address refrains or continuations.

Also: every settings page and dialog is now on the design (profiles editor with a live preview of the
draft and *Testează pe ecran* — the unsaved draft on the projector until stopped —, shortcuts, audio,
F1, record timings); the old windows are gone. `DuplicateProfileAsync` now copies every field (copies of
Clasic lost the gold numbers and got a 10 s end-slide auto-close). `tools/SDAHymns.Render pages` draws them.

## D15 — The remote never resizes while it moves; motion is checked on a real desktop (2026-12-01)

The operator, after v0.15: the remote's size changed with everyday actions and the "side" queue
stuttered; hover went through two states; the queue's drag-and-drop was "atrocious"; the remote's and the
main window's queues disagreed. He asked to think before picking the cheapest option.

**Evidence.** The remote was run on ThorSPB's desktop under a script (`tools/real-run`) and recorded at
60 fps. Frame by frame: every window resize showed the old picture at the new window position for one
frame (the remote jumped by the size change for 16 ms at the start of each grow and the end of each
shrink); the "grow" animations rendered no intermediate frames because the target size was measured from
stale layout caches (the window grew only after the animation, squeezing it); a 1-px resize followed every
settle (rounding); hover passed through a light grey because a transition from `Transparent`
(#00FFFFFF) to the hover grey blends straight (non-premultiplied) channels; the menu with the keypad and
the card was taller than a 1080p screen at 125 %.

**Decisions.**
- The remote's window is fixed in size (as big as the remote with its side panel and the menu can get),
  transparent, and shows and takes clicks only in its region (the frames + shadow), set with
  `SetWindowRgn`; it never resizes while anything moves. The region grows at the start of a motion and
  fits again when it settles (`WindowBounds`, `RemoteWidget` "the envelope").
- The height depends only on the keypad and the card (SPEC §6 rule 1, round 4): no queue strip (a queue
  opener in the header), the card 156 px in every state, the queue in the keypad's place or a side panel,
  the book picker an overlay, search in place or in the side panel. Only the ⋯ menu may grow it, and it
  becomes a sheet over the body when the grown remote would not fit the screen.
- Brush transitions blend premultiplied colours (`SmoothBrushTransition`): one movement to one target.
- Queue rows reorder live (`ReorderDrag`): the whole row, the hand cursor, the row follows the pointer,
  the others slide aside, it settles into its gap; Alt+↑/↓, Delete, Enter on a focused row. A row steps
  aside when the dragged one covers half of it (the platform convention; the spec said centre-to-centre,
  which waits for a full overlap).
- One queue switch: `ShowQueue.AutoContinue` is the only state; the remote, the main window and Setări
  raise it, the remote remembers it. One app per user (a named mutex per data folder): a second start
  brings the running one forward instead of starting a second app with its own queue.
- The display window: left click = next, right click = previous, only when it is the active window
  (a click that activates it does only that).
- An exception in a click or an animation is written to `errors.log` in the data folder and the app
  keeps running; closing the projector mid-service is worse than a half-done click.
- Anything that moves is verified with `tools/real-run` (recording + per-frame edges, frame times,
  region hit tests), not only with headless renders.

**Verification.** `tools/real-run/scripts/{drawers,round4,reorder,hover}.txt` on ThorSPB (1920×1080,
125 %): no one-frame jumps in any track; the remote's height constant through queueing, showing, closing
and the book overlay in each option (726 / 516 / 468 / 258 px); clicks outside the frame reach the
windows beneath; reorder orders and Esc as expected; hover colours monotonic. Tests: 350 pass.

## D16 — The remote is always there; windows close by themselves; the queue goes on only from its own hymns (2026-12-04)

The operator, on v0.16: starting the app from his desktop shortcut opened the main window but not the
remote (after an update restart it did); the main window had no way to open the remote, yet closing the
remote closed the main window too. And a hymn typed and shown by itself went on into the queue at its end
when Continuă was on.

**Evidence.** His desktop shortcut (made a year ago) runs `SDAHymns.Desktop.exe --advanced`; the Start-menu
shortcut and Velopack's restart run it without arguments. `--advanced` opened only the main window, and
the remote's × called Quit (everything, the projector included).

**Decisions.**
- Every start opens the remote; `--advanced` also opens the main window, in front. A second start brings
  the running app forward the same way.
- Each window closes by itself: the remote's × with the main window open only hides it (the main window's
  title-bar button and Ctrl M bring it back); closing the main window leaves the remote. The app ends when
  neither is left (`App.QuitIfNothingOpen`, ShutdownMode explicit); ⋯ › Ieșire and Ctrl Q end it at once.
- Continuă cu următorul imn goes on only from a hymn that is in the queue (ACUM): a hymn typed and shown
  by itself ends like PowerPoint; the card then offers ▶ Pornește for the queue (`ShowQueue.PlayingQueue`).
- Also: the keypad and the queue in its slot fade through (the one leaving fades out first, so the queue
  never shows between the keys); a drawer that changes while hidden takes its place at once, and Setări
  sets the keypad before un-collapsing the bar (bar → compact no longer shows the keypad closing); an off
  toggle draws its icon struck through (`Icon.Struck`, Lucide's "-off" look).

**Verification.** `tools/real-run/scripts/windows-and-motion.txt`: × hides the remote with the main window
open, the main window brings it back, closing the main window leaves it; bar → compact is one step (no
intermediate edge positions); the slot's frames show no overlap. Test
`A_hymn_shown_by_itself_ends_like_PowerPoint_even_with_auto_continue_on`; 351 pass.

## D17 — Updates are announced by the Pi, shown in the header, and installed before start when found (2026-12-04)

The operator: the update notice appeared only after the download, hidden behind a dot on ⋯; he wants it
in the header and sooner, wants a start with an update waiting to go straight to an "updating" screen,
and asked whether the Pi could signal running apps rather than the apps checking on a timer (he avoids
crons where an event can do it). Also: collapsing to the bar and back snapped.

**Decisions.**
- A beacon on the Pi (`tools/update-beacon`, `thorsp.net/sdahymns/updates/`) holds the newest version and
  pushes each new one over Server-Sent Events; the release workflow's last job notifies it once the Windows
  feed is uploaded (a Pi outage never fails a release). Running apps keep the stream open and, on a newer
  version, ask Velopack (GitHub) for it and download in the background. No polling timer; a dropped stream
  reconnects with a growing pause.
- At start the app asks the beacon (`/latest`, at most 1.2 s): with a newer version it shows the update
  window instead of the remote (download progress, then restart into it), with "Pornește fără actualizare"
  so a service is never held up; otherwise the remote opens at once and the usual background check runs.
- The update shows in the remote's header and the main window's title bar as soon as it is found: a pill
  with the download's progress, then "Repornește" (a click while downloading restarts when it is ready).
  The ⋯ dot is gone; the menu row stays.
- Collapsing to the bar and back is one `Morph`: the height eases straight between the two (240 ms) while
  one fades out and then the other in. (Two overlapping drawers dipped 5 px below the bar for a frame.)

**Verification.** Beacon: a notify reaches an open stream through nginx at once; `/notify` without the
token is refused (401). Collapse: `tools/real-run/scripts/collapse.txt` from all three sizes, 8–13 steps
each, no one-frame excursions. The update path end to end (installed build → next release → header pill
and startup window) is checked on ThorSPB with the release after this one.

**Correction (2026-12-04, the design's round 5).** The interim pill became the design's chip (SPEC §6
*Updates*): in the remote it takes the app name's place (ring + "0.18.1 · 42 %", then Repornește, then "Se
repornește…"), or is a 28-px icon by the pin while the live line or the start button hold that place; the
main window shows the same chip after the tabs. Repornește with the projector open asks first (a flyout:
Mai târziu / Repornește). Its popup never gets the keyboard, so while it is open the windows read Esc,
Enter and Space as "later" and nothing else (Esc closes the display, Enter shows a hymn, Space moves the
slide); any other key closes it and acts as usual, like a click elsewhere. Restarting happens only from
the startup window or after that click, never by itself later: a start-up check that finds nothing, a
failed download and "Pornește fără actualizare" all drop the intent (`UpdateNoticeTests`). A
failed background download shows nothing in the header, only a ⋯ row with "Încearcă din nou". The startup
window sits in the remote's place and frame (320 × 172): downloading with "Pornește fără actualizare",
installing (shown 0.7 s before Velopack takes over, so the window does not just vanish), or failed (the
current version starts by itself after 5 s). Verified on ThorSPB with `tools/real-run/scripts/update*.txt`,
the stages driven by the dev-only `update` driver step.

## D18 — A downloaded update is handed to Velopack only as the app exits (2026-12-04)

**Incident.** The installed 0.18.0 on ThorSPB heard 0.18.1 from the beacon (17:12:58), downloaded it by
17:13:07, and was killed at 17:14:08. `UpdateNotice` called `ApplyOnExit` (Velopack
`WaitExitThenApplyUpdates`) as soon as the download finished. Velopack Updater 1.2.161 `apply --waitPid`
waits only 60 s for the app to exit, then kills it and installs. Evidence:
`%LOCALAPPDATA%\velopack\velopack_SDAHymns.log` ("Waiting 60000ms for process handle to exit" →
"Killing process: …\SDAHymns.Desktop.exe (3212)"). Update.exe logs there, not in the app's `velopack.log`.
Every version since D12 did this; with the beacon (D17) a release made during a service would have closed
the remote a minute later.

**Decision.**
- The download is kept, and Velopack's updater is started from the lifetime's `Exit`
  (`UpdateNotice.InstallOnExit`), right before the process ends. It is not started a second time after a
  restart has already handed the update over. If it fails, the failure is logged and Velopack applies the
  download at the next start.
- Until a fixed version is everywhere, nothing is released while a service may be running. The church PC
  was put on the newest version directly.

**Verification.** `UpdateNoticeTests`:
- no updater at download time;
- exactly one at exit;
- none after a restart;
- a failure is logged, not thrown.

The tests no longer write to the real user's `errors.log`; `UpdateNotice.LogError` is injectable. On an
installed build, the check is that a running app hears a release, downloads it, is still running two minutes
later, and installs on close.

## D19 — Every projector screen gets the slide in its own shape (2026-12-04)

**Problem.** At church the operator found the text too small, with too much empty space at the edges,
on both screens. The church PC projects to two screens at once: a 1600×1200 (4:3) projector and a
3840×2160 (16:9) LG TV. The saved format was a forced 4:3 (⋯ › Format), and one 1440×1080 slide was
scaled into every window, so the TV showed it pillarboxed: ¾ of its width, with black bars of ⅛ each side.

**Decision.**
- Each projector window lays the slide out for its own screen:
  - the canvas stays 1080 high and is as wide as the window's shape (1080 × w/h, kept between 1:1 and 2.5:1);
  - the text fits to that canvas;
  - a full-screen window is laid out only once it is full screen.
- "Automat" means this, and it is the default.
- Forced 16:9 or 4:3 applies to every screen. It is only for a projector that reports the wrong shape.
- ⋯ › Format offers Auto | 16:9 | 4:3.
- Preferences version 4 sets every saved format back to Automat once.
- The main window's previews keep the first projector's shape.

**What it does not change.** The text size of a stanza with many lines is set by the height. Hymn 386's
eight-line stanzas fit at 89 px on a 4:3 canvas and at 92 px on a 16:9 one. That is already larger than
the decks' 80 px. Larger text there needs tighter line spacing, smaller top and bottom margins, or fewer
lines per slide. Those are profile choices, and the operator decides them.

**Verification.**
- `ProjectorCanvasTests`.
- The version 3 → 4 upgrade test.
- `tools/real-run/scripts/per-screen.txt` on ThorSPB: hymn 386 on the full-screen 16:9 display and a 4:3 projector window at once. They were laid out at 1920 and 1440 wide, with no bars in either. Forced 4:3 relaid the 16:9 screen at 1440, and Auto relaid it at 1920 again.

## D20 — A screen check on the projectors; choosing screens applies live (2026-12-04)

**Context.** After the evening service, the operator and I measured the church screens. The operator
asked for a mode that shows exactly where the picture, the borders and the text are on the projector, plus
colours and lines to check it with. He also asked that choosing the screens in Setări apply at once.
Hymn 386 stanza 1 (eight lines), measured from screenshots of the church screens:
- the 1600×1200 projector: text at 10–84 % × 12–88 %;
- the 4K TV: 19–76 % × 11–89 %, filling the height (D19's limit).

**Decision.**
- ⋯ › Verifică ecranele turns the check on for every projector window. Over the slide it draws, in the
  slide's own pixels:
  - the picture's edge (purple);
  - the safe area (blue, dashed);
  - the text's box (yellow);
  - a label with the screen (px, scaling), the picture (size, Auto or forced), the margins, and the
    text's size, lines and share of the picture. The label sits in the corner that covers the least
    text.
- With no hymn on show it draws a test card instead:
  - a 10 % grid and corner marks;
  - a circle, which stays round only if the projector keeps the shape;
  - colour bars in the slide's colours;
  - an 11-step grey ramp.
- Turning the check on opens the projectors when they are closed. Turning it off closes them again if
  the check opened them.
- Choosing screens, or the windowed projector, while the show is open applies at once. Windows open on
  newly chosen screens first, then close on the others, and the slide stays where it is. With no screen
  chosen, the same fallback screen as at opening is used.

**Verification.**
- `ScreenCheckTests` cover the label.
- `tools/real-run/scripts/screen-check.txt` on ThorSPB:
  - the test card, then the check over hymn 386: "Text 92 px · 8 rânduri · ocupă 63 % × 82 %";
  - the windowed projector opened and closed live, while the full-screen display stayed.

## D21 — Text size "Echilibrat" (a little larger where a slide has room); a history of what was projected (2026-12-04)

**Evidence.** Tonight's hymns, rendered at the church's two shapes with the PowerPoint look:
- **Per imn:** every slide got the hymn's size.
- **386 on the 16:9 TV:** the 8-line stanzas held the 4-line refrains at 92 px, although the refrains fit
  132 px. The operator: "plenty of space left and right but it didn't grow larger".
- **4:3:** 248 and 643 are limited by their longest lines (96 % of the safe width at 68 and 70 px).
  Per-slide gains there were small (up to 78 and 81 px).
- **No history:** the app kept no record of what was projected. `UsageStatistics` existed but nothing
  wrote to it.

**Decision.**
- A third text-size mode, Echilibrat, next to Per imn and Per slide. Each slide gets the hymn's size, or
  up to 25 % more when it has room (`TextSize.BalancedGrowth`), never more than it fits. Rendered:
  - 386 TV refrains 92 → 115 px;
  - 643 TV stanzas 99 → 113 px;
  - 248 TV 96 → 98–109 px.
- The preference is `TextSizeMode`, falling back to the old `TextSizePerSlide`. Per imn stays the
  default until the operator chooses.
- The screen check's yellow box is the text's ink, not the hymn's shared box. It redraws on every
  layout of the slide.
- Every hymn shown on the projectors gets a `UsageStatistics` row when it comes up, and its duration
  when it goes (`UsageLog`).
- The render tool takes `--size-mode hymn|balanced|slide` and `--check`, and prints each slide's size
  and fill.

**Verification.**
- `UsageLogTests`.
- The renders above.
- `tools/real-run/scripts/usage-log.txt` on ThorSPB: rows 386 / 3 s and 248 / 2 s.

## D22 — A developer update channel for the machines things are tested on (2026-12-04)

**Context.** The operator liked how updates now arrive: announced by the Pi, downloaded in seconds,
restart from the header. He asked for "a developer build that we have special releases for", with the
church PC and every machine I test on on it.

**Decision.**
- **Dev builds.** `gh workflow run release.yml --ref <branch> -f bump_type=dev` builds
  `X.Y.(Z+1)-dev.<run number>` from any branch:
  - Windows only;
  - published as a GitHub pre-release;
  - packed with Velopack `--channel dev` (`releases.dev.json`, `RELEASES-dev`,
    `SDAHymns-<v>-dev-full.nupkg`, `SDAHymns-Windows-Setup-dev.exe`).
- **Stable releases** are packed into the dev channel as well, so a dev machine also gets every stable
  release. The next stable version is computed from stable tags only (`--exclude '*-*'`).
- **The app.**
  - It follows the channel its install was packed for.
  - A dev app reads GitHub pre-releases; a stable app never sees them.
  - Setări › Despre › Canal de actualizări (Stabil | Dezvoltare) switches channel and keeps the choice
    in the preferences (`UpdateChannel`).
  - Back to Stable installs the latest stable release, even when it is older.
  - The version line says "· dezvoltare".
- **The beacon.**
  - `?channel=dev` streams and `/latest?channel=dev` give the newer of the latest dev build and the
    latest stable release.
  - A dev build is announced to dev apps only; a stable release to every app.
  - Apps from before 0.22 send no channel, so they are stable.
  - Versions compare as SemVer (0.21.1-dev.9 < 0.21.1-dev.10 < 0.21.1).
- **Joining.** A machine joins by installing `SDAHymns-Windows-Setup-dev.exe` once, or from the setting.
  `SDAHYMNS_UPDATE_SOURCE` (a folder of packed releases) points the app at a local feed for tests.

**Verification.**
- The beacon on a scratch socket: a dev notify reached only the dev stream; a stable notify reached
  both; `/latest` answered per channel.
- Dev build v0.21.1-dev.44 is a pre-release with only dev-channel files. The live beacon kept stable at
  0.21.0 and announced dev.44 to no app.
- ThorSPB installed dev.44 (`sq.version` channel dev). Its check read only `releases.dev.json`.
- Dev build v0.21.1-dev.45: the beacon announced it to 1 app (ThorSPB). The app found it 2 s later,
  downloaded it in 6 s, and started no updater (D18).
- `UpdateBeaconTests` and `UpdateNoticeTests` cover the channel.

## D23 — A look saved in the editor reaches the show at once; colour picks stick (2026-12-05)

**Reports.**
- At church on Saturday the operator set his own look's margins to 0 and the stanza number above the
  title. Hymn 247 looked the same as with the PowerPoint look: "it's like the setting didn't get saved
  at all".
- The evening before, picking a colour in the look editor didn't change it, yet the look was marked
  unsaved.

**Evidence.**
- The church's database had the copy active (`ActiveDisplayProfileId` = 10) with margins 0. Rendered
  from that database, 247 is 76 px with it and 63 px with PowerPoint. So the save reached the database
  but not the running show.
- Reproduced on ThorSPB with that database (`tools/real-run/scripts/profile-edit.txt`, `KEEP_DATA=1`):
  after Salvează the editor had the new values and the show's active look still had the old ones.
- The show (`MainWindowViewModel`, a singleton) holds one `DisplayProfileService`, and so one
  `HymnsContext`, for its whole life. Its tracked queries hand back the instances first read, even after
  the editor's own context saved new values. Only a restart showed them. Personalizează copied the same
  stale values.
- Colours (`colour-edit.txt`, the real mouse on a palette swatch): the field stayed #000000 while the
  look was marked unsaved. The hex box re-applied the colour it was opened with when the swatch click
  took its focus.

**Decision.**
- `DisplayProfileService` reads never track: `AsNoTracking`. Only an update or a delete loads the row it
  writes.
- `ColorField`: a swatch click also writes the hex box, and the box applies only text typed since the
  flyout opened.
- The render tool takes `--db` (a user's database copy) and prints the active look. `real-run` takes
  `KEEP_DATA=1`. Driver steps: `profile`, `profile-set`, `profile-cmd`, `profile-state`, `app-color`,
  `app-color-swatch`.

**Verification.**
- `DisplayProfileFreshnessTests`.
- `profile-edit.txt`: after Salvează the show has margins 144/0 and the number above the title, at once.
- `colour-edit.txt`: #0B1A33, then #5458E8 stick in the field and the draft. After Salvează the show has
  background #5458E8.

## D24 — The default look has no margins (2026-12-05)

**Decision (the operator, after seeing his margins-0 copy on the church screens).** The PowerPoint look's safe
area is 0 % on all four sides: the text uses the whole picture by default, and people add margins in a
look of their own. Looks people already made keep their margins.

**How.**
- The seed for profile 7 is changed, and migration `DefaultLookFillsTheScreen` updates it in every
  user's database at start (`UserDatabase.Prepare`). `Resources/hymns.db` is migrated too.
- The render tool's `--db` now goes through the same start, so a render of a user's database shows
  what the updated app projects.

**Verification.** The church's database, rendered through the app's own start: PowerPoint is 0/0/0/0
and hymn 247 is 76 px, where it was 63 px with the old margins.

## D25 — Performance audit: a press costs the same on every hymn and window; closed windows let go (2026-12-05)

**Evidence.** The operator: "sometimes there's a delay when i click next … maybe it varies". Measured on
ThorSPB's desktop with `tools/perf`: Release publish, real PageDown presses, every run guarded against
builds beside it. The full report, with every table, is `docs/perf/2026-12-05-audit.md`.
- **Echilibrat** re-measured every slide against every other on each press, four times a press, once per
  projector window. An 18-slide hymn took 248 ms a press with one window and 417 ms with two; every press
  was over 100 ms. The church runs it on three projectors.
- **The remote's strip** was rebuilt on every press. That allocated 5–50 MB a press, with GC pauses of
  6–56 ms per press, and made the p95 outliers.
- **Closed projector windows** (one per hymn: each hymn ends by closing it) and closed main windows stayed
  subscribed to the show. They re-laid out every slide on every press and were never freed. After ten
  hymns a press restyled 48 slide views and its median rose from 30 to 50 ms. Each opening of the main
  window kept ~35 MB.
- **The remote's search results** built all ~100 rows per keystroke: 0.7–1.2 s, and a 590 MB peak.
- **A clicker press while the remote's field has the keyboard** does nothing (0 of 6 moved the slide).
  The main session fixes it on its own branch.

**Decision.**
- SlideView measures a hymn's fits once per refit; a slide change looks its fit up and restyles once.
- A slide view follows the show only while it is on the visual tree. SettingsView and the look editor's
  page let go of their models when they leave it.
- The strip replaces only the segments whose state changed. A replaced segment is a new button, so it
  changes at once as before; a segment that only resized keeps its button and takes the new width.
  Updating state in place would add the buttons' 120 ms fade (60-fps recordings), a motion the operator
  did not ask for.
- The remote's results are virtualized.
- `Screens` and `Slides` are built once per hymn and look. The screen check's timer starts stopped.
- The Windows release is published with ReadyToRun: the remote opens in 2.5 s instead of 4.4–5.1 s, and
  the exe grows from 124 to 188 MB.

**Not done (proposals in the report).**
- RedirectionSurface composition: idle CPU about half, but +12 ms a press. Next-slide latency comes first.
- Trimming: Avalonia's XAML and the MVVM toolkit rely on reflection; it needs its own testing.
- Every shipped look already has no slide transition.

**Verification.**
- Before and after, built from the PR's first and last commits, on a machine with no build running:
  - key → frame is 13–17 ms median and ≤ 41 ms p95, on every hymn, mode and window count;
  - no press over 100 ms; GC 1.6–2.7 ms paused per press;
  - after ten hymns, 1 restyle a press;
  - the GC heap after three main-window openings is 55 MB, was 122 MB;
  - search results on screen in 0.22–0.32 s;
  - the remote on screen 2.5 s after start with ReadyToRun.
- The strip recorded at 60 fps before and after: the same one-frame colour changes.
- Tests pass, including `A_press_updates_the_strip_in_place`.

## D26 — The operator's 2026-12-05 batch: input at the caret, clicker keys, main-window fixes, Auto's shape (2026-12-05)

**Requests (the operator, after two hymns at church on 0.21.x).**
- The remote's digits ignored the caret and a selection, and the field's ring blinked on every keypad press.
- A hymn shown with an empty queue should join it, so one added while it plays follows it.
- In the main window: arrow keys should move slides; the remote button should toggle the remote; the live
  thumbnail should open its hymn in the preview; the red frame's corners were cut; the preview should have the
  screen's shape; a book clicked with the list folded should show its hymns.
- Undo / redo in the look editor.
- "Niciodată mai mare de" on at 86 px by default.
- The startup update window should say it is looking, not sit at 0 %.
- On a 16:9 screen, Automat made the text bigger than forced 16:9.

**Decision.**
- Digits (keypad and keyboard) go in at the caret and replace a selection.
- A keypad press never leaves the field. Avalonia gives the keyboard to the nearest focusable ancestor
  (the remote's frame) when a press reaches a key, and the field's selection was cleared on the way.
  `RemoteWidget.OnKeypadPress` (tunnel) notes the field's state; `OnKeypadPressed` (bubble, after focus has
  moved) hands it back inside the same press, before a frame is drawn.
- Page Down / Page Up (a clicker) drive the slides even while the field has the keyboard.
- Main window:
  - Page Down / Page Up always drive the slides, and ← → do while the search is empty;
  - the remote button toggles the remote and is lit while it is shown;
  - the live chip opens the hymn in the preview at the slide on screen;
  - the red frame is drawn over the picture, not clipped with it;
  - the preview frame has the projector's shape (`AspectBox`);
  - choosing a book unfolds the hymn list.
- `ShowQueue.ShowAsync`: a hymn shown with nothing Queued/Next joins the queue.
- Look editor: Ctrl Z / Ctrl Y / Ctrl Shift Z, per look, typing coalesced (700 ms); Revert can be undone.
- Prefs v5 turns the ceiling on at 86 px once, over whatever was there.
- The update window shows a moving bar and "Se pregătește descărcarea…" until the size is known.
- Automat's shape with one screen:
  - Cause: `DisplayHost.FourByThree` looked only for a chosen or non-primary screen; with a single screen
    it found none and returned null. The main window's shared 4:3 flag then kept its default (true), so
    its preview laid the slide out 4:3 on a 16:9 screen, and the lyrics got bigger than with 16:9 forced.
  - Fix: `FourByThree` uses `TargetScreens` (chosen, else second, else the only screen); the flag starts at
    16:9; Settings' `Projector` falls back to the only screen.

**Verification (real desktop, ThorSPB, `tools/real-run`).**
- `keypad-selection.txt`: '123' selected, keypad 4 → '4'. The recording shows the ring lit in every frame
  across the press.
- `verify-batch.txt`:
  - Home + 9 → '9123'; keypad ⌫ → '';
  - '5' in the field, then Page Down twice → slides 0 → 1 → 2 of 471;
  - the main window's remote button hides and shows the remote;
  - the live chip stages 471 in the preview at slide 2.
- `aspect-text.txt`: with one 16:9 screen, the canvas is 1920 × 1080 in Automat and in 16:9.
- Tests: queue joining, prefs v5, undo / redo, book unfolds the list.

## D27 — Every press is timed on the machine it is used on (2026-12-05)

**Request (the operator).** He still felt a delay going to the next slide at church. He was not using
Echilibrat, so the audit's main finding (D25) was not his case. Next time it happens, the app should have
measured it.

**Decision.** `Services/PressLog` is always on and writes `presses.log` beside the user's database. It
rolls at 2 MB into `presses.1.log`. Read it with `tools/installed/press-report.py --host winbox`.
- Each key or click that changed the show gets one line, and so does a slide key that changed nothing
  while a show was open. A line holds: the key, the window and focused control, the hymn, the slide
  before and after, what the press did, and these times, each from the moment Windows had the press:
  - `wait`: until the app saw it (`GetMessageTime`, so ±16 ms);
  - `run`: the app's handlers;
  - `frame`: until the frame that draws the change;
  - `shown`: until that frame was done.

  It also records the garbage collections and their pause during the press, and the working set.
- While a show is open, it also logs:
  - `stall`: input waited over 150 ms (a post at input priority, four times a second, from a timer
    thread);
  - `background` / `foreground`: none of the app's windows had the keyboard, so a clicker's keys went to
    the program it names.
- At the show's open: its screens, look, text size and aspect. At its close: a summary.
- A press is followed through `TopLevel` class handlers: the tunnel start for the "before" state, the
  bubble end for `run`, then `RequestAnimationFrame` until a frame sees the change.
- A new press closes any earlier one that has changed nothing by then as "nothing", so a later change is
  never credited to it.
- Keys that type into a field (digits, letters) are not logged unless they changed the show.
- It costs a few timestamps a press and a line written off the UI thread. The first failure goes to
  errors.log and turns the log off.

**Not measured:** the clicker's radio before Windows has the key, and everything after the frame (the
graphics driver, a splitter, the projector's own processing). If the log shows a small total and the
delay is still felt, the time is there.

**Verification.** `tools/real-run/scripts/press-log.txt` on ThorSPB, read with the report:
- 386 opened by Enter in 504 ms (the projector window's creation);
- presses moving the show: median 12 ms, p95 33 ms (the first Page Down after opening 33 ms, one with a
  20 ms gen-1 GC 32 ms);
- clicks on the projector 12 ms;
- an End in the field logged as "changed nothing";
- digits and B typed into the field not logged.

The first run credited typed keys with the next press's change; superseding fixed it. Tests: line format,
percentiles, which keys count as typing.

## D28 — Title slides break by a rule (2026-12-05)

**Request (the operator).** Titles should go on several lines by a rule, not wherever the width runs out.

**Decision.** `Rendering/TitleLayout` follows the design's `titleLayout` (SPEC §8):
- A title stays on one line while it fits at 96 px.
- Otherwise it takes two lines, or three when that is at least 15 % bigger and the title has five or more
  words.
- Breaks are scored: punctuation, before a dash / "(" / a joining word / a pronoun of God; never after the
  number, inside "( )", or leaving a lone short word.
- All lines share one size, drawn up to the app's 120 px; the TextBlock no longer wraps by itself.

Two departures from the design, both written back into its SPEC and slide.js:
- Evenness weighs 0.4, not 0.1: with 0.1, the real fonts broke "316. Când val / de durere mă poartă spre cer".
- Breaks are scored against 96 px even though the app draws up to 120 px. Scored against 120, a bigger
  two-line layout beat the natural break ("49. Slavă și glorie lui / Dumnezeu! (canon)").

**Verification.** Renders of 24, 49, 75, 316, 333, 386, 487 and 605 at 1920 × 1080 and 1600 × 1200 match
the design's breaks. Tests cover the design's examples.

## D29 — The sidebar folds in one motion (2026-12-05)

**Request (the operator).** The category icons "teleported" when the sidebar folded.

**Decision.**
- The width animates 232 → 56 in 200 ms, cubic-bezier(0.2, 0, 0, 1).
- Every icon's centre is at x 28 in both states, with one padding.
- Section titles sit in a 30-px row that becomes a divider.
- Labels fade (out over the first 90 ms, in over the last 90 ms) instead of vanishing.

**Verification.** A full-screen recording (`FULL=1 tools/real-run/run.sh scripts/sidebar.txt`): the icon's
left edge is on the same pixel in every frame, and the edge moves 290 → 70 px in about 12 frames.

## D30 — Hovering a slide in the remote's strip previews it (2026-12-05)

**Decision (design round 6).** The card's slide row shows the hovered slide's tag and first line; the next
row says "Clic: îl pune pe ecran". The rows crossfade in 120 ms in place, and nothing moves. The live segment
previews nothing, and a click ends the preview.

## D31 — Istoric: the hymns put on screen, by service (2026-12-05)

**Decision.**
- `Services/PlayHistory` reads the usage log (D21). A gap of 90 minutes starts a new service; the newest
  service comes first, its hymns in sung order. A year is kept.
- The same hymn shown again straight after is one row with the total time. On the church's database, 247
  was put up seven times in 20 minutes when the display was closed and reopened.
- Main window: COLECȚII › Istoric (Ctrl H).
  - Each service has a day, a time span and a count.
  - Each row has time, number, title and how long it stayed; the hymn on screen shows ÎN DIRECT.
  - Hovering a row shows ▶ and +; the service's ⋯ queues it or copies it.
  - The search field filters the history.
- Remote: ⋯ › Istoric opens in the keypad's place, as the queue does.

**Verification.** The church's database on ThorSPB's desktop, in both windows.

## D32 — The queue's changes can be undone (2026-12-05)

**Decision.**
- `ShowQueue` keeps the list before each change (50 steps; a new change drops what was undone).
- A removal, a move or a clear says so: the main window shows a calm toast for 8 s with "Anulează · Ctrl Z";
  the remote shows an undo line as the queue's last row. There are no confirmation dialogs.
- Ctrl Z / Ctrl Y act outside text fields.
- The look editor's undo / redo (D26) got its buttons at the footer's left.
- Undo in Setări (the design's third history) is not built yet.

**Verification.** `undo.txt` on the desktop: a clear in the remote and in the main window, each undone. Tests
cover removal, move, clear and redo.

## D33 — The compact remote: the old Imnuri AZS face (2026-12-05)

**Request (the operator).** A compact remote modelled on Imnuri Creștine, with everything it had plus what
the app does better. Its two fields are part of the queue: "it should be first and the last basically, others
added would fall in between".

**Decision.**
- Setări › Telecomanda › Mărime: Normală · Compactă · Bară. A ⋯ tile switches between them too.
- The compact remote is 196 wide:
  - two slots, DESCHIDERE and ÎNCHIDERE: the queue's first hymn, and its last, pinned
    (`ShowQueue.ClosingPinned`; hymns added any other way go before it; kept in the prefs);
  - each slot's title under it;
  - the live line, with × to close the display;
  - ‹ · Ecran negru · ›;
  - a keypad that types into the slot used last, with Reset (undoable);
  - one ▶ button per slot (PE ECRAN while it is on);
  - letters typed in a slot list the titles in the keys' place (↑ ↓ Enter, or a click, puts one in the slot);
  - the queue and the history open in the keys' place;
  - its ⋯ menu leaves out the keypad and card tiles and the shortcut hints, and adds Coada (N).
- A typed number goes into the queue 600 ms after the last key; a number that is no hymn leaves the queue
  alone and shows "—".
- Not built (the design's optional extras, off by default): hiding to the tray on close, and showing both
  hymns as one show.

**Verification (ThorSPB desktop).**
- `compact.txt`: 24 typed into Deschidere, Tab, 471 into Închidere → the queue is 24 471. ▶ shows each,
  "canta" ↓ Enter puts 768 into a slot, and Reset empties both.
- `compact-menu.txt`, with the driver's new `shot` step (the window rendered to PNG): the ⋯ menu and the
  book picker at 196 wide.
- Tests: the slot rules, insertion between the slots, undo keeping the pin.
- The "normal remote" seen behind the compact one in the recordings is ThorSPB's installed copy of the app,
  which has been running since 2026-12-04.

## D34 — The queue and the history open beside the remote (2026-12-06)

**Feedback (the operator, on 0.23.0).** The compact remote must not open the queue inside itself. The
keypad's place is too small for the queue and the history in the normal remote too; he wants them beside
the remote, as without the keypad, or left to the user.

**Decision.**
- `PanelsBeside`: the queue and the history open in the side panel:
  - always in the compact remote;
  - always without the keypad;
  - otherwise as Setări › Telecomanda › Coada și istoricul says: Lângă (the default, for everyone) or În
    locul tastaturii.
- The opener's arrow follows where they open.
- The compact remote keeps only the title search in its keys' place.

Also fixed from the same feedback:
- **Compact book picker:** its tiles are 30 × 30, so no two hit areas overlap.
- **Compact book chip:** a click on it while the picker was open closed the picker on the press and opened
  it again on the click. The outside-press handler now spares it, as it does the normal chip.
- **Hover preview (D30):** the preview follows the pointer over the whole strip and takes the nearest
  segment. Moving along the strip used to pass the 1-3 px gaps, count as leaving, and flash the live
  slide.

**Verification.** `round6b.txt` on ThorSPB's desktop:
- with the pointer in a gap, the preview stays on a slide;
- the queue opens beside the remote in both sizes;
- the chip opens the picker, then closes it.

## D35 — Mărimea telecomenzii: the remote scaled evenly (2026-12-06)

**Request (the operator).** Maybe a smaller standard remote, but with nothing changed: "something that
literally just scales up or down what is in the remote", with a few options to compare.

**Decision.**
- Setări › Telecomanda › Mărimea telecomenzii: 100 · 90 · 80 · 70 %.
- A `LayoutTransformControl` scales the remote and its side panel; nothing inside them changes.
- The window code (envelope, region, menu fit, drag) multiplies the frame's own sizes by the scale.

**Verification.** `round6b.txt`: the normal and the compact remote rendered at 80 % (`shot`), and on screen
in their corner.

## D36 — After three weeks of services: the decks' own mistakes, a setting that did not stay (2026-12-25)

**What happened.** During prayer week hymn 434 was projected as 1 · 2 · R · 3 · R · 4 · R (10 and 11 December):
no refrain after the first stanza, and a stanza too many. Its PowerPoint has the slide with "1." twice, the
first copy without its refrain. Our numbering took the copy for stanza 2 and pushed the rest up.

**Decision.** `HymnStructureParser` puts a deck's own mistakes right with rules that cover every deck, not
with edits to a hymn. All 1,254 hymns were gone through for each; 324 changed:
- **The same stanza on two slides in a row is shown once** (434 is the only one). Two different stanzas with one
  number both stay (366).
- **The 2013 decks (737–920):** the footer ("737/920", "IMNURI CREȘTINE 2013") was projected as lyrics on 184
  hymns. "R." is a refrain and "1 ." is a number; 53 of these hymns had the refrain run into the stanza.
- **The first stanza's "1."** was missing on about 130 hymns, mostly Licurici and Exploratori: PowerPoint draws
  it as an automatic number, which is not in the slide's text.
- **A refrain the deck shows after some stanzas only** is added after the others (Companioni 51; Tineret 6, 12,
  14, 54), when the hymn has one refrain and it follows the first stanza. 910 has two different refrains and
  Exploratori 48 opens with its own: both stay as the deck has them.
- **A label at the end of a line, "Refren final:"** (Tineret 5 and 34; 713); **a deck holding its hymn twice**
  (Tineret 2); **slides of stanzas 2 and 1 swapped** (721).
- Left as the decks have them, for a person to judge: Companioni 63 (stanzas 3 and 4 identical), Licurici 81
  (stanzas 1 and 2 identical), Tineret 21 (a closing "Amin" counted as stanza 4).

**"Niciodată mai mare de 86" switched itself off.** The settings page loads with the main window. With Echilibrat
saved, setting the size mode while loading ran `ApplyTextSize` before the saved ceiling had been read, and saved
"off". With Per imn it stayed on, but any limit other than 86 went back to 86. The church's `presses.log` shows
Echilibrat at every show from 6 to 19 December and the limit going off and on; Per imn since 19 December, and the
limit staying, a restart included. Applying does nothing while the page loads. Preferences version 6 puts the
ceiling back on once for everyone, and makes 90 % the remote's size for whoever still had 100 %.

**Compact remote.** Setări › Un singur câmp: one plain field instead of Deschidere / Închidere; what is typed is
shown and never enters the queue. The compact / normal tile left the remote's ⋯ menu; the choice is in Setări.

**Verification.**
- `verify_decks.py` against LibreOffice on the changed decks: no differences. The numbers worked out for the
  unnumbered first stanzas agree with PowerPoint's automatic numbers on all 131 decks. 721 only changes order: the same words.
- `Resources/hymns.db` equals the golden files for all 1,254 hymns. Merged into a copy of the church's database it
  delivers every verse; the history, looks and settings there are unchanged. 434 is the only changed hymn that
  had been projected at church.
- Speed at church, from its `presses.log` (D27): 172 slide changes, median 16 ms, 95 % under 33 ms. The slowest
  (229 ms) waited for the show to open.

## D37 — Alt+Tab shows the remote and the main window, not the projector (2026-12-25)

**Request (the operator).** Alt+Tab should offer only the remote and the main window, whichever is open; with
either in front, the arrows and the rest must move the slides; maybe a setting to keep one projector there; the
remote's tile should show the remote at its real size (it was small and odd).

**Decision.**
- **The projector windows leave Alt+Tab and the taskbar** through their owner: an empty, visible tool window
  (`WindowBounds.LeaveAltTab`). Alt+Tab stands an owned window for its owner and skips tool windows. Avalonia's own
  hidden owner is not enough: Alt+Tab passes over hidden owners.
- **Not the tool-window style on the projector itself**, the usual way: OBS's Window Capture leaves those windows
  out, and the church has a source on this one. Its title, "SDA Hymns - Display", stays for the same reason.
- Setări › Ecran › Proiectorul în Alt+Tab keeps the first projector there (off by default).
- **The remote's tile** is a picture the app draws (DWM's iconic thumbnail, `AltTabPicture`): the remote, with its
  side panel while that is open. Its window is as big as the remote can get and mostly empty (D15), so Windows' own
  picture was a small remote in a large blank. The app hands a new picture over once the remote has stood still for
  0.4 s after a change. Drawing it when Windows asks, the documented way, left the tile black about one time in three.
- **Keys:** with a show open and the field empty, Space and the arrows move the slides; in the main window's search
  field too. On 9 December Space did nothing right after coming back to the remote: the keyboard was in its field.
- **Not done: taking the arrows and Space when another program is in front.** A global hook could, but it cannot
  tell when that program needs them (a video, a browser, PowerPoint).

**Verification (ThorSPB desktop, Windows 11).**
- `alt-tab.txt`: the projector is not in Alt+Tab, and is with the setting on; Space, → and ← move the slides from the
  remote and from the main window, with the search field or the list clicked last.
- `alt-tab-tiles.txt`: the tile drawn in 19 of 19 openings, in the states where it had been black 4 times out of 12.
  A picture takes 5 to 17 ms.
- OBS 33.0.3 beside the app, `obs-capture.txt`: it lists the projector window both ways, and Window Capture with the
  "Windows 10" method and title matching shows the lyrics with the projector out of Alt+Tab. The "Automatic" method
  gets a black picture from this app with or without the change, and a source without title matching finds the
  window only until it is closed: Avalonia gives each window a new class name.

## D38 — Our own installer and update window, Velopack out of sight (2026-12-25)

**Request (the operator).** The update's own window is nice; what Velopack shows for the first install and while it
installs an update is ugly and cannot be changed, and it does not let one choose where the app goes ("it'd default to
the user folder or appdata and i wasnt a fan of that"). Keep Velopack for what it is good at.

**What Velopack does (tried on ThorSPB with a throwaway app, Velopack 0.0.1298, vpk 1.2.161).**
- `--silent` shows no window at all, for an install and for an update. The dialog during an update came from
  `ApplyUpdatesAndRestart`, which has no silent form; `WaitExitThenApplyUpdates(silent, restart)` does the same work.
- `--installto` accepts any folder, and updates go on working there.
- **Into a folder that holds anything, it deletes everything in it without a word.** Test files were lost that way.
- Installed elsewhere a second time, it leaves the first copy behind.
- Over an installed copy it renames the app's folder first, which needs rights over the folder that one is in: in
  Program Files it fails.

**Decision.**
- **Updating** (`UpdateCover`): while the app is replaced, a copy of its exe in the temp folder shows the same update
  window in the same place, until the new version's remote is on screen. Two named events tie them together; a version
  that knows nothing of the cover is noticed by its window. The copy is made while the update downloads. Without a
  cover (no copy, blocked, too slow) the update goes on silently.
- **Installing** (`src/SDAHymns.Setup`), in English with no switch (the operator's choice after trying it): one page
  (where, a desktop shortcut, one button), then the bar, then Open. The button is Install, Update, Move or, over the
  same version or what is left of a broken copy, Repair; a broken copy is offered by itself.
  Velopack's setup is carried at the end of the file (`SetupPayload`), so there is one file and no internet needed.
- **Where:** Program Files at first, `SDAHymns` in whatever folder is picked otherwise; an installed copy's own place
  when there is one. In Program Files, Windows asks for an administrator once: that makes the folder and gives this
  user rights in it, so updates never ask. Refused: "Just for me" installs in the user's own folder.
- **Folders are guarded by `InstallFolder`**: always a folder of the app's own, refused when it holds anything that is
  not the app's, checked again right before Velopack is started.
- **The old copy is set aside, not removed** (`AppSwap`), whether it is replaced in place or the app moves; if
  anything fails it goes back. Each part of it is whole somewhere at every moment, and a journal says what is under
  way: an installation cut short (power, a kill) is undone when the installer is next opened. Files in use are waited
  for up to 8 s: Windows' virus scan holds fresh ones.
- An app with an update waiting hands it to Velopack's updater as it closes: the installer waits for that to finish.
- Velopack no longer applies a left-over download by itself at start (`SetAutoApplyOnStartup(false)`): it did so behind
  its dialog. The check at start finds it, already downloaded.
- Windows' folder window comes up white and empty and fills in over 0.4 s: it is kept cloaked until then
  (`FolderDialog`).
- `--silent [--installto FOLDER]` does the same without a window, for scripts (`tools/installed/install-dev.ps1`).
- The release makes the installers with `tools/setup/make-setup.ps1` and tries them with `try-setup.ps1` (window, install,
  install over itself, a folder with files refused, uninstall) before anything is uploaded. CI does the same on every
  pull request.

**Not done.** Replacing Velopack: its packages, swap and restart are the part that must not break. Signing: Windows still
warns about an unknown publisher on a first install. macOS keeps Velopack's own installer. Removing the app from
Windows' settings still shows Velopack's dialog.

**The first update to a version with this still shows the old dialog**: the version already installed runs it.

**Verification (ThorSPB desktop, versions packed with `tools/setup/pack-local.ps1`).**
- Moved a copy from AppData to a picked folder and to Program Files: 5 to 9 s, both shortcuts follow, nothing left.
- An update from click to the new remote: 11 s, one of our windows on screen all along, no other one.
- A file held open: refused, the old copy whole, trying again works. The permission question unanswered: "Just for
  me" installs in AppData. An app with an update waiting: replaced after its updater. Both setups killed half way:
  opening the installer again put the old version back.
- Not seen for real: pressing "Da" at Windows' permission question, which only a person can. What it starts
  (`--prepare`) was run as administrator by itself; it refuses Program Files itself and folders with files in them.
- After the operator's try on his PC: the folder window complete in its first frame (60 fps, twice); Repair over a
  copy with a missing library and a ruined hymns file, and over one with `current` gone: whole again, the app opens.
- `InstallTests`: a power cut, a full drive and held files, with the temp folder on the same drive and on another.

## D39 — Repair, in the installer and in the app (2026-12-25)

**Request (the operator, after trying D38).** The installer sees that a folder already holds the app: offer to repair it
there; maybe something in the app too, "some sort of repair system if needed".

**Decision.**
- **Installer:** Repair over the same version or what is left of a broken copy (D38).
- **Setări › Despre › Repară** (installed copies only) puts this version's files in once more, from the package Velopack
  keeps beside them, so without internet, silently and under the update's cover ("Imnuri Creștine se repară"). It leaves a
  mark in the data folder, and the start that follows checks the database thoroughly and puts every hymn in again.
  History, queue, favourites and settings stay. It asks once more in place, since the app and the display close.
- **A damaged database repairs itself at start.** Until now it was copied over its own backup first, and the app then
  ran on the shipped file, forgetting everything at each update. Now it is checked before the copy (`quick_check`); a
  damaged one is set aside (`hymns.damaged-<date>.db`, the last three are kept) and the last start's copy takes its
  place, or the shipped hymns when that is damaged too. `errors.log` says so.
- A database that is only busy is never taken for a damaged one.

**Verification (ThorSPB desktop, an installed copy).** `Resources/hymns.db` ruined, Repară pressed: 12 s to the remote,
the file whole, the mark gone. 200 KB of the user's database overwritten with noise: the app opened as usual on the last
start's copy. `UserDatabaseTests`: damaged pages, junk, an empty file, both copies damaged, a busy database, a repair.

## D40 — The projector's helper window took the keyboard (2026-12-26)

**What happened.** With 0.25.0 at church, after every hymn opened no key and no clicker press did anything until the
remote was clicked. Its `presses.log`: "background foreground=?" some 0.3 s after each of the hymns opened that day, and
"foreground" 4 to 29 s later. The empty tool window that keeps the projector out of Alt+Tab (D37) was created visible,
and Windows activates a window created that way, whatever its no-activate style says.

**Decision.** It is created hidden and disabled, and shown without activating it.

**Why it was missed.** Every recording of D37 brought the remote to the front by itself before pressing a key.
`just-opened.txt` presses right after a hymn opens, with nothing activated by the script, and again after closing it; it
fails on 0.25.0 and gives the same results as with the projector kept in Alt+Tab.

**Also.** The same log had 31 "closed" lines for every show. The helper window was destroyed from inside the projector's
`Closed`: destroying an owner destroys what it owns, so the projector was closed again inside its own closing, until
Windows' nesting limit. It is destroyed afterwards now; `just-opened.txt` must leave one "closed" line per show.

## D41 — An update announced before GitHub lists its files (2026-12-26)

**What happened.** The church app heard 0.25.1-dev.63 from the beacon at 16:57:49 and asked GitHub at once. Its
`velopack.log`: "No assets found in GitHub Release". It took that for "no update" and would not have asked again before
the next announcement or a restart; a second announcement by hand, four minutes later, was enough.

**Decision.**
- The beacon repeats each announcement after 1 and 5 minutes unless a newer one has come, which helps every version
  already installed. An app that has the version ignores the repeat.
- The app, told of a version it cannot find yet, asks again by itself after 30 s, 2 min and 5 min.

## D42 — Pornește odată cu Windows (2026-12-26)

**Request (the operator).** Starting with Windows, and its equivalent on the other systems, somewhere in the settings.

**Decision.**
- Setări › Esențiale › Aplicația, off by default (D2). The remote opens as at any start; nothing else changes.
- The answer lives where the system keeps it, never in the app's settings, so it cannot disagree with the system's own
  list (`StartWithComputer`):
  - Windows: the user's `Run` list. Switched off in Task Manager, the entry stays and is marked (`StartupApproved`):
    the switch shows off, and switching it on clears the mark.
  - macOS: a launch agent in `~/Library/LaunchAgents` that opens the bundle.
  - Linux: an entry in `~/.config/autostart`; for an AppImage, the image itself.
- An installed app puts its own place in the entry at each start, and the installer does when it moves the app. A copy
  run from a build never does. Uninstalling on Windows removes the entry.

**Verification.** ThorSPB, an installed copy: the switch clicked, Task Manager's mark set, clicked again, the app moved by
the installer, uninstalled; the list was right after each. Then a real restart and sign-in (the first after
Windows was reinstalled over itself): the app opened by itself, two minutes after the desktop, with the rest of the list. `StartWithComputerTests` cover the three systems' files. macOS
and Linux were not tried on a real machine.

**Also.** A database another program holds is waited for 5 s at start, not 30. The settings' help lines limited in width
were centred under their titles; they start at the left.

## D43 — The projected screen stays on top (2027-01-02)

**What happened (the operator, at church).** With a hymn open, using OBS put OBS's own projector over ours, on the
church hall's TV only. `presses.log` and OBS's log agree on the moment: each time he had just switched OBS's Program
scene. He closed the hymn and opened it again, several times.

**Decision.**
- Setări › Ecran › "Ecranul proiectat rămâne deasupra", **on by default** at his request: the full-screen projectors are
  always-on-top windows while a show is open.
- Never where the remote or the main window is (a laptop alone, the remote dragged onto that screen): it could not be
  reached any more. Looked at again when one of them moves or is activated.
- On or off, at every slide, blank and opening, a projector another program hides is brought forward, without taking the
  keyboard (`WindowOrder`). Hidden = another program's window over at least half of it. Another always-on-top window
  that comes over ours is beaten at the next slide, not fought over all the time.
- On the remote's own screen it goes right under the remote.
- Windows ignored "always on top" once, for the projector right under the window that had the keyboard: after it is set,
  the order is looked at again.
- `presses.log`: `covered` says which program hid which screen; `background` says what lies over each projector as
  another program takes the keyboard.

**Not explained: why the TV only.** With OBS 33.1.0 and screens like the church's (3840×2160 at 300 %, 1600×1200), a click
in OBS, a transition and Multiview left the order of the windows alone. What did put OBS's projectors over ours: one of
them activated or opened after the hymn, and a hymn opened while another program had the keyboard (both screens then).
If it happens again and `background` says `none` for that screen, the windows are in the right order and the picture is
wrong: the graphics driver (that PC draws the TV with a GTX 1080 and display overlays on), not this app's order.

**Verification (ThorSPB, its screen and two virtual ones; the driver removed afterwards).**
- On: OBS's main window, either projector brought forward, a new projector opened on the TV: the hymn stays in front on
  both. OBS's projector itself set always on top: in front until the next slide.
- Off: OBS's projectors cover both screens; the next slide brings both back, the keyboard stays in OBS.
- A hymn opened while OBS has the keyboard: in front with the option on and off (before: behind).
- One screen: the remote, clicked, is over the hymn; with OBS over both, the next slide gives remote, hymn, OBS.
- 0.03 ms a slide.

*Correction (2027-01-02, evening): the TV only has a likely explanation, D44.*

## D44 — The picture fills the projector whatever scaling Windows reports (2027-01-02)

**What happened.** With 0.25.3-dev.69 (D43) the church hall's TV (3840×2160 at 300 %) showed the hymn small in its corner; the
projector (100 %) was right. Found with the church's screens copied exactly, the primary one at 100 %: the window was the size
of the screen, the picture in it was not. The test of D43 had looked only at the windows' places and sizes.

**Cause.**
- The empty window that owns the projector to keep it out of Alt+Tab (D37, 0.25.0) stood at −32000, −32000, where Windows
  counts it to the primary screen. Windows gave the projector its owner's scaling, then its own screen's again, several times
  while it opened and later whenever its place among the windows changed.
- The window's size in pixels stays the same then, so Avalonia was not told it again and kept the size in units of the
  scaling before. Scaling down, the picture is a third of the screen, in the corner; up, three times too big: the title
  slide is then off the screen and the TV **black**.
- So "OBS hides ours, on the TV only" (D43) was probably this, and not OBS: it fits the TV alone going wrong and the
  projector at 100 % never. Not proven: here OBS did not make Windows change the scaling.

**Decision.**
- The owner stands in the corner of the projector's own screen, under it: the scaling no longer changes after opening.
- Whenever it does change, the window is put to its screen's size again and told its size (`WindowBounds.Fill`).
- A projector is put on top (D43) only once it is full screen.
- `presses.log`: `background` adds "(drawn W×H)" when a projector's picture is not its window's size.
- **Setări open, the slide keys still move the show.** The main window ignored them on its settings pages: four Page Downs at
  12:07 and 12:09 that day. Space and the arrows stay with a field, list or slider that has the keyboard; Page Down / Page Up
  always move.

**Verification (ThorSPB, three virtual screens: 1600×1200 at 100 %, 3840×2160 at 300 %, 1920×1080 at 150 %), by picture of every
screen:** opened, covered by OBS and brought back, next slide, on top and not, kept in Alt+Tab, opened three times in a row,
the TV's scaling changed to 200 % and back during a hymn.
