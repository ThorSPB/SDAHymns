# verify-decks — does the app show what the PowerPoints show?

Compares every word SDAHymns will project against the hymn decks, using **LibreOffice as an
independent oracle**: its PowerPoint import shares no code with ours, so a bug in our reader
cannot hide by being reproduced on both sides. (A first attempt compared our reader against a
second reader of our own; both dropped the same placeholder text and agreed perfectly.)

Two checks per deck:

| check | compares | catches |
|---|---|---|
| reader | each slide's words, ours vs LibreOffice's | text the reader skips or invents: a placeholder, a text box, WordArt |
| projection | everything the app puts on screen for the hymn (title slide + every section with its `1.` / `Refren` caption) vs every word on the deck | the parser losing, duplicating or mangling text, a title projected as a stanza |

Words are compared as multisets (case, diacritic spelling and punctuation folded), so a refrain
sung three times must be shown three times. Deliberate differences are encoded in
`verify_decks.py` and nowhere else: `continuare` markers, `1-30`-style navigation buttons, bare
numbers (they move into captions). Hymns whose first slide is lyrics rather than a title are not
failures but are listed under **For review**.

## Running it (ThorSPC: needs LibreOffice and the hymn library)

```powershell
# 1. snapshot what the app will show (writes tests/SDAHymns.Tests/Fixtures/decks)
dotnet run --project src\SDAHymns.CLI -- snapshot-decks --path "Imnuri Azs\Resurse" --out tests\SDAHymns.Tests\Fixtures\decks

# 2. render the oracle (cached; only changed decks are converted again)
pwsh scripts\verify-decks\convert-oracle.ps1 -Resurse "Imnuri Azs\Resurse" -Out D:\tmp\sdahymns-oracle

# 3. compare; exit 0 = every deck agrees
python scripts\verify-decks\verify_decks.py --oracle D:\tmp\sdahymns-oracle --fixtures tests\SDAHymns.Tests\Fixtures\decks --report D:\tmp\sdahymns-verify\report
```

`report.html` lists each differing deck with the exact missing / extra words; `report.json` is
the same for scripts. Run it after any change to the readers or `HymnStructureParser`, and
after adding or editing decks.
