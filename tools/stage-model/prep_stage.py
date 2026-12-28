import argparse
import collections
import glob
import hashlib
import json
import os
import random
import re
import sys

here = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [here, os.path.dirname(here)]
import gold
import paths
from train_stage import enc

import label_text

R12, REPORT = paths.R12, paths.REPORT
SETS = ["dev", "dev2", "v9", "v11"]
COURT, COURT_SETS = gold.COURT, gold.COURT_SETS
HEAD, BUDGET = 60, 512
SENT = re.compile(r"[^。！？；!?;\n]*[。！？；!?;]?")
ROW_FIELDS = ("doc", "kind", "person", "stage", "name", "evidence", "cropped")
tok = None


def kind(doc, text):
    if any("".join(line.split()) == "主文" for line in text.split("\n")):
        return "judgment"
    return "court-release" if doc.startswith("jy-") else "report"


def spans(text, forms):
    candidates = sorted(
        ((s, e) for f in forms if len(f) >= 2 for s, e in label_text.occurrences(text, f)),
        key=lambda x: (x[0] - x[1], x[0]),
    )
    taken, out = set(), []
    for s, e in candidates:
        if not taken & set(range(s, e)):
            taken |= set(range(s, e))
            out.append((s, e))
    return sorted(out)


def _render_unit(text, marks, unit):
    s, e = unit
    out, at = [], s
    for a, b in ((a, b) for a, b in marks if s <= a and b <= e):
        out += [text[at:a], "[unused1]", text[a:b], "[unused2]"]
        at = b
    return "".join(out) + text[at:e]


def _choose_units(lens, budget):
    if sum(lens) <= budget:
        return list(range(len(lens)))
    chosen, used = [0], lens[0]
    for i in range(1, len(lens)):
        if used + lens[i] > 0.6 * budget:
            break
        chosen.append(i)
        used += lens[i]
    tail = []
    for i in range(len(lens) - 1, chosen[-1], -1):
        if used + lens[i] > budget:
            break
        tail.insert(0, i)
        used += lens[i]
    return chosen + tail


def _join_evidence(text, units, pieces, chosen):  # noqa: PLR0913
    ev, prev = "", None
    for i in chosen:
        if prev is not None:
            gap = text[units[prev][1] : units[i][0]]
            ev += "" if not gap else " " if not gap.strip() else "…"
        ev += pieces[i]
        prev = i
    return ev


def row(d, p):
    global tok
    if tok is None:
        from transformers import AutoTokenizer

        tok = AutoTokenizer.from_pretrained(paths.BERT)
    text, forms = d["text"], [m for m in p["mentions"] if len(m) >= 2]
    others = {m for q in d["people"] if q["role"].startswith("PER-") for m in q["mentions"] if len(m) >= 2}
    sents = [(m.start(), m.end()) for m in SENT.finditer(text) if m.group().strip()]
    own = [any(f in text[s:e] for f in forms) for s, e in sents]
    keep = {i for i, o in enumerate(own) if o}
    keep |= {
        i + 1
        for i, o in enumerate(own)
        if o and i + 1 < len(sents) and not any(f in text[slice(*sents[i + 1])] for f in others)
    }
    units = [(0, min(HEAD, len(text)))] + [
        (max(s, HEAD), e) for i, (s, e) in enumerate(sents) if i in keep and e > HEAD
    ]
    marks = spans(text, forms)
    pieces = [_render_unit(text, marks, u) for u in units]
    lens = [len(enc(tok, x)) + 1 for x in pieces]
    name = (forms or p["mentions"] or [""])[0]
    budget = BUDGET - 3 - min(32, len(enc(tok, name)))
    full = sum(lens)
    ev = _join_evidence(text, units, pieces, _choose_units(lens, budget))
    return {
        "doc": d["doc"],
        "kind": kind(d["doc"], text),
        "person": p["id"],
        "stage": gold.person_stage(d, p),
        "name": name,
        "evidence": ev,
        "cropped": full > budget,
        "no_form": not any(own),
        "tokens_full": full,
    }


def _train_doc(r, files, ev):
    with open(max(files[r["doc"]])[1], encoding="utf-8-sig") as f:
        lab = json.load(f)
    people = [
        {
            "id": p["id"],
            "role": ("PER-" if k == "persons" else "ORG-") + ("Other" if p["party"] == "Witness" else p["party"]),
            "party": p["party"],
            "mentions": [label_text.normalise(m) for m in p["mentions"]],
        }
        for k in ("persons", "orgs")
        for p in lab.get(k, [])
    ]
    first = {p["id"]: p["mentions"][0] for p in people if p["mentions"]}
    extra = [
        {
            "mention": first[pid],
            "sentence": e.get("sentence") or "",
            "labels": [label_text.event_label(e)] + (["prior"] if e.get("prior") else []),
        }
        for e in lab.get("events", [])
        for pid in e.get("persons", [])
        if pid in first
    ]
    return {"doc": r["doc"], "text": r["text"], "people": people, "events": list(ev[r["doc"]]) + extra}


def train_docs(exclude):
    with open(R12 + "split.json", encoding="utf-8") as f:
        split = json.load(f)
    files = {}
    for rank, dd in enumerate([*paths.LABEL_DIRS, paths.LABELS + "v10/ver/"]):
        for path in glob.glob(dd + "*.json"):
            files.setdefault(os.path.basename(path)[:-5], []).append((rank, path))
    ids = set(split["train"]) - exclude
    assert not ids & (set(split["dev"]) | set(split["test"]))
    ev = collections.defaultdict(list)
    with open(R12 + "ev-train.jsonl", encoding="utf-8") as f:
        for r in (json.loads(line) for line in f):
            if r["doc"] in ids:
                ev[r["doc"]].append({"mention": r["mention"], "sentence": r["sentence"], "labels": r["labels"]})
    with open(R12 + "ner-train.jsonl", encoding="utf-8") as f:
        for r in (json.loads(line) for line in f):
            if r["doc"] in ids:
                yield _train_doc(r, files, ev)


def pct(xs, q):
    return sorted(xs)[min(len(xs) - 1, int(q * len(xs)))] if xs else 0


def _text_hash(doc):
    return hashlib.md5(doc["text"].encode()).hexdigest()


def _check_train_marks(docs, rows, log):
    random.seed(1)
    people = {(d["doc"], p["id"]): set(p["mentions"]) for d in docs for p in d["people"]}
    marks = [
        m in people[(r["doc"], r["person"])]
        for r in random.sample(rows, 20)
        for m in re.findall(r"\[unused1\](.*?)\[unused2\]", r["evidence"])
    ]
    ok, bad = sum(marks), sum(not x for x in marks)
    log(f"check: 20 random train rows, marked spans equal to a form of the person {ok}, not {bad}")
    assert bad == 0


def write(out_dir, k, kdocs, rs, log):  # noqa: PLR0913
    with open(f"{out_dir}{k}.jsonl", "w", encoding="utf-8") as w:
        for r in rs:
            w.write(json.dumps({x: r[x] for x in ROW_FIELDS}, ensure_ascii=False) + "\n")
    lengths = [r["tokens_full"] for r in rs]
    kinds = dict(collections.Counter(kind(d["doc"], d["text"]) for d in kdocs))
    log(f"\n[{k}] docs {len(kdocs)} rows {len(rs)} | kinds(docs) {kinds}")
    log("  stages", dict(collections.Counter(r["stage"] for r in rs).most_common()))
    for kd in sorted({r["kind"] for r in rs}):
        sub = [r["stage"] for r in rs if r["kind"] == kd]
        log("  stages", kd, len(sub), dict(collections.Counter(sub).most_common()))
    cropped = sum(r["cropped"] for r in rs)
    no_form = sum(r["no_form"] for r in rs)
    log(
        f"  cropped {cropped} ({cropped / max(1, len(rs)):.3f}) | person has no form in text {no_form} | evidence tokens before crop p50 {pct(lengths, 0.5)} p90 {pct(lengths, 0.9)} p99 {pct(lengths, 0.99)} max {max(lengths)}"
    )
    log("  duplicates (doc, person)", len(rs) - len({(r["doc"], r["person"]) for r in rs}))
    log(
        "  judgment-prefix (jd-) docs without a 主文 line",
        sum(d["doc"].startswith("jd-") and kind(d["doc"], d["text"]) != "judgment" for d in kdocs),
    )


def _load_jsonl(path):
    with open(path, encoding="utf-8") as f:
        return [json.loads(line) for line in f]


def _write_court_sets(out_dir, train_ids, train_hashes):
    cout = []

    def log(*a):
        cout.append(" ".join(str(x) for x in a))

    for s in COURT_SETS:
        cd = _load_jsonl(COURT + s + ".jsonl")
        shared, same = train_ids & {d["doc"] for d in cd}, sum(_text_hash(d) in train_hashes for d in cd)
        log("check: train /", s, "shared doc ids", len(shared), "| identical texts", same)
        assert not shared and not same, s
        write(out_dir, s, cd, [row(d, p) for d in cd for p in gold.suspects(d)], log)
    with open(out_dir + "stats-court.txt", "w", encoding="utf-8") as f:
        f.write("\n".join(cout) + "\n")
    print("\n".join(cout))


def _report_splits(split, evdocs, docs, same_text, log):  # noqa: PLR0913
    exclude = {d["doc"] for v in evdocs.values() for d in v}
    log(
        "prep_r12 train docs",
        len(split["train"]),
        "| dropped as evaluation docs",
        len(set(split["train"]) & exclude),
        "| dropped for a text identical to an evaluation doc",
        len(same_text),
        "| prep_r12 dev/test docs",
        len(split["dev"]) + len(split["test"]),
        "| train docs kept",
        len(docs["train"]),
    )
    for s in SETS:
        s_ids = {d["doc"] for d in evdocs[s]}
        log(
            "  eval",
            s,
            "docs",
            len(evdocs[s]),
            "also in prep_r12 train",
            len(s_ids & set(split["train"])),
            "in prep_r12 dev",
            len(s_ids & set(split["dev"])),
            "in prep_r12 test",
            len(s_ids & set(split["test"])),
        )
    train_ids, train_hashes = {d["doc"] for d in docs["train"]}, {_text_hash(d) for d in docs["train"]}
    for s in SETS:
        shared = train_ids & {d["doc"] for d in evdocs[s]}
        assert not shared, s
        log(
            "check: train /",
            s,
            "shared doc ids",
            len(shared),
            "| identical texts",
            sum(_text_hash(d) in train_hashes for d in evdocs[s]),
        )


def _write_main_sets(out_dir, split, evdocs, docs, same_text):  # noqa: PLR0913
    rows = {k: [row(d, p) for d in v for p in gold.suspects(d)] for k, v in docs.items()}
    out = []

    def log(*a):
        out.append(" ".join(str(x) for x in a))

    _report_splits(split, evdocs, docs, same_text, log)
    for k, rs in rows.items():
        write(out_dir, k, docs[k], rs, log)
    tr = rows["train"]
    unk = sum(r["stage"] == "UNKNOWN" for r in tr)
    log(f"\ntrain UNKNOWN {unk} of {len(tr)} ({unk / len(tr):.3f})")
    _check_train_marks(docs["train"], tr, log)
    with open(out_dir + "stats.txt", "w", encoding="utf-8") as f:
        f.write("\n".join(out) + "\n")
    print("\n".join(out))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", default=paths.WORK, help="output workspace")
    out_dir = os.path.join(parser.parse_args().out, "data", "")
    os.makedirs(out_dir, exist_ok=True)
    evdocs = {s: _load_jsonl(REPORT + s + "-stage.jsonl") for s in SETS}
    exclude = {d["doc"] for v in evdocs.values() for d in v}
    with open(R12 + "split.json", encoding="utf-8") as f:
        split = json.load(f)
    evtexts = {_text_hash(d) for v in evdocs.values() for d in v}
    cand = list(train_docs(exclude))
    same_text = [d for d in cand if _text_hash(d) in evtexts]
    docs = {"train": [d for d in cand if _text_hash(d) not in evtexts], **evdocs}
    _write_main_sets(out_dir, split, evdocs, docs, same_text)
    _write_court_sets(out_dir, {d["doc"] for d in docs["train"]}, {_text_hash(d) for d in docs["train"]})


if __name__ == "__main__":
    main()
