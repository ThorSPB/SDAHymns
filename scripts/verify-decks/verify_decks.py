#!/usr/bin/env python3
"""
Checks that SDAHymns shows the same words as the PowerPoint decks.

The oracle is LibreOffice: convert-oracle.ps1 renders every deck to .pptx with an import
filter that shares no code with ours. This script compares its words against the golden
snapshots the app's own pipeline writes (`snapshot-decks`):

  reader      every slide's words, ours vs LibreOffice's - catches text the reader drops
              or invents (a placeholder it skipped, a text box it missed)
  projection  every word the app will put on screen for a hymn - title slide plus each
              section, with its "1." / "Refren" caption - vs every word on the deck's
              slides; catches the parser losing, duplicating or mangling text

Words are compared as multisets after folding case, diacritic spellings and punctuation,
so a refrain sung three times must appear three times. A few differences are deliberate
and are listed in INTENTIONAL below; anything else is reported with the exact words.

  python3 verify_decks.py --oracle D:/tmp/sdahymns-oracle \
      --fixtures tests/SDAHymns.Tests/Fixtures/decks --report verify-report

stdlib only, so it runs on the Pi or on Windows alike.
"""
import argparse, collections, html, json, pathlib, re, sys, unicodedata, zipfile
import xml.etree.ElementTree as ET

CATEGORIES = {"companioni": "Imnuri companioni", "crestine": "Imnuri crestine",
              "exploratori": "Imnuri exploratori", "licurici": "Imnuri licurici",
              "tineret": "Imnuri tineret"}

# Nothing on a slide is dropped on purpose except navigation buttons; labels like "Refren"
# and "(continuare – 1)" move into a section's caption, which is counted as shown.
NAVIGATION = re.compile(r"^\d{1,3}\s*-\s*\d{1,3}$")       # "1-30" hyperlink buttons

# INTENTIONAL (D36): what the projection leaves out or adds on purpose.
FOOTER = re.compile(r"^(?:\d{1,3}\s*/\s*\d{3}|IMNURI CRE[SȘŞ]TINE(?:\s+\d{4})?)$", re.I)     # 737-920: "845/920"
LABEL = re.compile(r"(?im)(?:^|(?<=\s))(?:refren(?:ul)?(?:\s+final)?\s*:|(?-i:(?<!\S)R\s?[.:]))")  # moves into the caption

P = "{http://schemas.openxmlformats.org/presentationml/2006/main}"
A = "{http://schemas.openxmlformats.org/drawingml/2006/main}"
R = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}"


def words(text):
    """Multiset of comparable words: NFC, comma diacritics, lowercase, no punctuation.
    Bare numbers are dropped - stanza numbers move into captions, and the deck's
    "Imnul 24" / "24." title prefixes are the same number written differently."""
    text = unicodedata.normalize("NFC", text)
    for a, b in (("ş", "ș"), ("ţ", "ț"), ("Ş", "Ș"), ("Ţ", "Ț")):
        text = text.replace(a, b)
    out = collections.Counter()
    for line in re.split(r"[\r\n\v]+", text):
        if NAVIGATION.match(line.strip()):
            continue
        # Split letters from digits too: the OOXML decks run "continuare" and "1" together.
        for w in re.findall(r"[^\W\d_]+|\d+", line.lower()):
            if not w.isdigit():
                out[w] += 1
    return out


def oracle_slides(pptx):
    """Every a:t on every slide, in slide order - exhaustive on purpose: groups,
    tables and placeholders alike, because the oracle must not share our filters."""
    z = zipfile.ZipFile(pptx)
    rels = {r.get("Id"): r.get("Target") for r in ET.fromstring(z.read("ppt/_rels/presentation.xml.rels"))}
    pres = ET.fromstring(z.read("ppt/presentation.xml"))
    slides = []
    slide_list = pres.find(f"{P}sldIdLst")
    for sid in (slide_list if slide_list is not None else []):
        target = rels[sid.get(f"{R}id")].lstrip("/")
        target = target if target.startswith("ppt/") else "ppt/" + target
        root = ET.fromstring(z.read(target))
        paras = []
        for p in root.iter(f"{A}p"):
            # <a:br/> is a line break inside a paragraph: without it the last word of
            # one line glues onto the first word of the next ("tău" + "și").
            parts = []
            for child in p:
                if child.tag == f"{A}br":
                    parts.append("\n")
                else:
                    parts.extend(t.text or "" for t in child.iter(f"{A}t"))
            paras.append("".join(parts))
        slides.append("\n".join(paras))
    return slides


def parse_snapshot(path):
    """`### name | ...` blocks -> {name: (header, body)}"""
    out = {}
    for block in path.read_text(encoding="utf-8").split("\n### ")[1:]:
        head, _, body = block.partition("\n")
        out[head.split(" | ")[0]] = (head, body)
    return out


def text_slides(body):
    return [chunk.split("\n", 1)[1] if "\n" in chunk else "" for chunk in body.split("--- slide ")[1:]]


def projected_words(head, body):
    """What the app puts on screen: the title slide, then each section with its caption."""
    title = head.split(" | ")[2] if head.count(" | ") >= 2 else ""
    shown = collections.Counter(words(title))
    for chunk in re.split(r"^--- ", body, flags=re.M)[1:]:
        caption, _, content = chunk.partition("\n")
        if caption.split()[1:2] == ["Refrain"]:
            shown["refren"] += 1
        bracket = re.search(r"\[(.*)\]", caption)
        if bracket:
            shown += words(bracket.group(1))   # a caption from the deck, e.g. "(continuare – 1)"
        shown += words(content)
    return shown


def lyrics(slide):
    """A deck slide's words as they should be projected: no footer, no refrain label."""
    kept = [l for l in re.split(r"[\r\n\v]+", slide) if not FOOTER.match(l.strip())]
    return words(LABEL.sub(" ", "\n".join(kept)))


def sections(body):
    """(kind, number, content) of every section in a structure snapshot."""
    out = []
    for chunk in re.split(r"^--- ", body, flags=re.M)[1:]:
        caption, _, content = chunk.partition("\n")
        parts = caption.split()
        out.append((parts[1], parts[2] if len(parts) > 2 and parts[2].isdigit() else "", content))
    return out


def deliberate(sbody, slides, title_words):
    """The notes the parser leaves when it departs from the deck: (slides to compare, words added)."""
    added = collections.Counter()
    if "the second copy left out" in sbody:
        again = next(i for i in range(1, len(slides)) if words(slides[i]) == title_words)
        slides = slides[:again]
    if m := re.search(r"stanza (\d+) is on two slides in a row", sbody):
        stanza = next(c for k, n, c in sections(sbody) if k == "Verse" and n == m.group(1))
        added -= collections.Counter()      # the deck's extra copy counts as shown
        added.subtract(words(stanza))
    if m := re.search(r"refrain added after stanza ([\d, ]+);", sbody):
        refrain = words(next(c for k, _, c in sections(sbody) if k == "Refrain"))
        for _ in m.group(1).split(","):
            added.update(refrain)
    return slides, added


def auto_numbers(pptx):
    """Per slide, the automatic list number PowerPoint draws before its first text ("1."), or None. It is
    not in the slide's text, so this is the check on the stanza numbers the parser works out."""
    ns, out = {"a": A[1:-1]}, []
    z = zipfile.ZipFile(pptx)
    count = len([n for n in z.namelist() if re.match(r"ppt/slides/slide\d+\.xml$", n)])
    for i in range(1, count + 1):
        root, found = ET.fromstring(z.read(f"ppt/slides/slide{i}.xml")), None
        for para in root.iter(f"{A}p"):
            if "".join(t.text or "" for t in para.iter(f"{A}t")).strip():
                auto = para.find("a:pPr/a:buAutoNum", ns)
                if auto is not None and found is None:
                    found = int(auto.get("startAt", "1"))
        out.append(found)
    return out


def diff(expected, actual):
    return dict(expected - actual), dict(actual - expected)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--oracle", required=True, type=pathlib.Path)
    ap.add_argument("--fixtures", required=True, type=pathlib.Path)
    ap.add_argument("--report", required=True, type=pathlib.Path, help="output path without extension")
    ap.add_argument("--only-converted", action="store_true", help="skip decks the oracle folder does not have (a partial run)")
    args = ap.parse_args()

    results = []
    for slug, folder in CATEGORIES.items():
        text = parse_snapshot(args.fixtures / "text" / f"{slug}.txt")
        structure = parse_snapshot(args.fixtures / "structure" / f"{slug}.txt")
        for name, (thead, tbody) in sorted(text.items()):
            if name.lower().endswith(".pps"):
                continue   # the app's scratch file, not a hymn
            pptx = args.oracle / folder / (pathlib.Path(name).stem + ".pptx")
            r = {"category": slug, "deck": name, "problems": []}
            if not pptx.exists() and args.only_converted:
                continue
            if not pptx.exists():
                r["problems"].append({"kind": "no-oracle", "detail": "LibreOffice produced no output"})
                results.append(r); continue
            ours, theirs = text_slides(tbody), oracle_slides(pptx)
            if len(ours) != len(theirs):
                r["problems"].append({"kind": "slide-count", "detail": f"ours {len(ours)}, LibreOffice {len(theirs)}"})
            for i, (a, b) in enumerate(zip(ours, theirs), 1):
                missing, extra = diff(words(b), words(a))
                if missing or extra:
                    r["problems"].append({"kind": "reader", "slide": i, "missing": missing, "extra": extra})
            if name in structure:
                shead, sbody = structure[name]
                compared, added = deliberate(sbody, theirs, words(theirs[0]) if theirs else collections.Counter())
                deck_words = collections.Counter()
                for s in compared:
                    deck_words += lyrics(s)
                deck_words.update(added)
                deck_words.pop("refren", None); deck_words.pop("refrenul", None)
                shown = projected_words(shead, sbody); shown.pop("refren", None)
                # The title slide comes from index.xml where it exists, so its words are
                # compared separately and only reported when the lyrics already agree.
                # Follow the parser's own call on whether slide 1 is a title: a song can open
                # straight on its first line (licurici 1). Those hymns are listed for review.
                lyrics_first = "first slide treated as lyrics" in sbody
                if lyrics_first:
                    r["review"] = "no title slide: slide 1 is projected as lyrics"
                numbers = [int(n) for n in re.findall(r"unnumbered slide treated as stanza (\d+)", sbody)]
                if numbers and (autos := {n for n in auto_numbers(pptx) if n}):
                    r["auto_numbers"] = "agree" if set(numbers) <= autos else f"parser {numbers}, PowerPoint {sorted(autos)}"
                title_words = lyrics(theirs[0]) if theirs and not lyrics_first else collections.Counter()
                missing, extra = diff(deck_words - title_words, shown - words(shead.split(" | ")[2]))
                if missing or extra:
                    r["problems"].append({"kind": "projection", "missing": missing, "extra": extra})
            results.append(r)

    bad = [r for r in results if r["problems"]]
    review = [f"{r['category']}/{r['deck']}: {r['review']}" for r in results if r.get("review")]
    kinds = collections.Counter(p["kind"] for r in bad for p in r["problems"])
    summary = {"decks": len(results), "clean": len(results) - len(bad), "with_problems": len(bad),
               "by_kind": dict(kinds), "review": review}
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.with_suffix(".json").write_text(json.dumps({"summary": summary, "decks": bad}, ensure_ascii=False, indent=1), encoding="utf-8")
    args.report.with_suffix(".html").write_text(render_html(summary, bad), encoding="utf-8")

    print(f"{summary['decks']} decks: {summary['clean']} clean, {summary['with_problems']} with differences")
    for k, v in kinds.most_common():
        print(f"   {v:>5}  {k}")
    for line in review:
        print(f"   review  {line}")
    autos = collections.Counter(r["auto_numbers"] for r in results if "auto_numbers" in r)
    print(f"stanza numbers worked out, checked against PowerPoint's automatic ones: {dict(autos)}")
    print(f"report: {args.report.with_suffix('.html')}")
    return 0 if not bad else 1


def render_html(summary, bad):
    rows = []
    for r in bad:
        items = []
        for p in r["problems"]:
            where = f"slide {p['slide']}" if "slide" in p else p["kind"]
            if "missing" in p:
                miss = " ".join(f"{w}×{n}" if n > 1 else w for w, n in p["missing"].items())
                ext = " ".join(f"{w}×{n}" if n > 1 else w for w, n in p["extra"].items())
                items.append(f"<li><b>{html.escape(p['kind'])}</b> {html.escape(where)}"
                             + (f"<div class=m>missing: {html.escape(miss)}</div>" if miss else "")
                             + (f"<div class=x>extra: {html.escape(ext)}</div>" if ext else "") + "</li>")
            else:
                items.append(f"<li><b>{html.escape(p['kind'])}</b> {html.escape(p['detail'])}</li>")
        rows.append(f"<section><h3>{html.escape(r['category'])} / {html.escape(r['deck'])}</h3><ul>{''.join(items)}</ul></section>")
    return f"""<!doctype html><meta charset=utf-8><title>SDAHymns deck verification</title>
<style>body{{background:#111;color:#ddd;font:14px system-ui;margin:2rem;max-width:1100px}}
h1{{font-weight:600}}section{{border-top:1px solid #333;padding:.4rem 0}}h3{{margin:.3rem 0;color:#fff}}
.m{{color:#f08080}}.x{{color:#9ad}}li{{margin:.2rem 0}}code{{color:#cfc}}</style>
<h1>Deck verification</h1><p>{summary['decks']} decks · <b>{summary['clean']}</b> clean ·
<b>{summary['with_problems']}</b> with differences · {html.escape(json.dumps(summary['by_kind']))}</p>
<p><span class=m>missing</span> = in the PowerPoint (as LibreOffice reads it) but not in the app ·
<span class=x>extra</span> = in the app but not in the PowerPoint</p>
<h2>For review</h2><ul>{''.join(f"<li>{html.escape(x)}</li>" for x in summary['review']) or "<li>none</li>"}</ul>
{''.join(rows)}"""


if __name__ == "__main__":
    sys.exit(main())
