import argparse
import glob
import json
import os
import random
import re
import sys
import zlib
from collections import Counter
from dataclasses import dataclass, field

here = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [here, os.path.dirname(here)]
from label_text import event_label, normalise, occurrences

ROUNDS = [("v3", "v4"), ("v5",)]
CARRY = 1
GROUP = re.compile(r"(?<![平同相對])等共?[0-9０-９一二兩三四五六七八九十百餘多數]*(?:人|名|位|嫌|被告)")
SENT = re.compile(r"[^。！？；!?;\n]*[。！？；!?;]?")


def raw_text(doc):
    import paths

    if doc.startswith("jd-"):
        with open(paths.JD + doc + ".main.txt", encoding="utf-8-sig") as f:
            return f.read()
    if doc.startswith("npa-"):
        with open(paths.NEWS + doc + ".main.txt", encoding="utf-8-sig") as f:
            return f.read()
    p = paths.PR + doc + ".para.txt"
    with open(p if os.path.exists(p) else paths.PR + doc + ".main.txt", encoding="utf-8-sig") as f:
        return f.read()


def event_rows(raw, sentence, trigger, pid, rows):  # noqa: PLR0913
    offset = sentence.find(trigger) if trigger else 0
    assert offset >= 0
    positions = [start + offset for start, _ in occurrences(raw, sentence)]
    return {
        key
        for key, row in rows.items()
        if key[0] == pid and any(row["span"][0] <= at < row["span"][1] for at in positions)
    }


def sentences(text):
    for m in SENT.finditer(text):
        if m.group().strip():
            yield m.start(), m.end()


def add_whole_questions(rows, suspects, fullname, start, end, sentence, names_suspect):  # noqa: PLR0913
    group = names_suspect and bool(GROUP.search(sentence))
    for person in suspects:
        rows.setdefault(
            (person, start),
            {
                "mention": fullname[person],
                "span": (start, end),
                "labels": set(),
                "wide": len(suspects) > 5,
                "group": group,
                "caseonly": names_suspect and not group,
            },
        )


def label_event_rows(raw, rows, events, stats):  # noqa: PLR0913
    for evn in events:
        if evn["sentence"] not in raw:
            stats["event sentence not found"] += 1
            continue
        evidence = [(evn["sentence"], evn["trigger"], "event")]
        for extra in evn.get("also", []):
            if extra not in raw:
                stats["also sentence not found"] += 1
                continue
            evidence.append((extra, None, "also"))
        for pid in dict.fromkeys(evn["persons"] + evn["orgs"]):
            for sentence, trigger, source in evidence:
                keys = event_rows(raw, sentence, trigger, pid, rows)
                if not keys:
                    stats[f"{source} sentence without the party"] += 1
                for key in keys:
                    rows[key]["labels"].add(event_label(evn))
                    if evn.get("prior"):
                        rows[key]["labels"].add("prior")


def _load_json(path, encoding="utf-8"):
    with open(path, encoding=encoding) as f:
        return json.load(f)


def _build_split(path, dups, in_group, out_dir, only_train):  # noqa: PLR0913
    frozen_split = _load_json(out_dir + "split.json") if only_train else None
    split = {"train": [], "dev": [], "test": []}
    for rnd in ROUNDS:
        docs = sorted(d for d in path if d not in dups and any(f"/{v}/" in path[d] for v in rnd))
        random.seed(20261108)
        for kind in (True, False):
            units = sorted({in_group.get(d, (d,)) for d in docs if d.startswith("jd-") == kind})
            random.shuffle(units)
            total, taken = sum(map(len, units)), 0
            for u in units:
                name = "train" if taken < 0.8 * total else "dev" if taken < 0.9 * total else "test"
                split[name] += [d for d in u if d in path and d not in dups]
                taken += len(u)
    if os.path.exists(out_dir + "split.json"):
        split = _apply_fixed_split(out_dir, path, dups)
    if only_train:
        assert split == frozen_split, "Train-only rebuild cannot change the fixed split"
    else:
        with open(out_dir + "split.json", "w", encoding="utf-8") as f:
            json.dump(split, f, indent=1)
    return split


def _apply_fixed_split(out_dir, path, dups):
    fixed = _load_json(out_dir + "split.json")
    known = {d for v in fixed.values() for d in v}
    new = sorted(d for d in path if d not in known and d not in dups and not d.startswith("jd-") and "/v6/" in path[d])
    random.seed(20261113)
    random.shuffle(new)
    for i, d in enumerate(new):
        bucket = "train" if i < 0.8 * len(new) else "dev" if i < 0.9 * len(new) else "test"
        fixed[bucket].append(d)
    known = {d for v in fixed.values() for d in v}
    fixed["train"] += sorted(d for d in path if d not in known and "/v7/" in path[d])
    return {k: [d for d in v if d in path] for k, v in fixed.items()}


def _build_ner_spans(raw, lab):
    cands = []
    for kind, tag in (("persons", "PER"), ("orgs", "ORG")):
        for x in lab.get(kind, []):
            cands.extend(
                (s, e, f"{tag}-{x['party']}", x["id"])
                for m in x["mentions"]
                if len(m) >= 2
                for s, e in occurrences(raw, m)
            )
    cands.sort(key=lambda c: (-(c[1] - c[0]), c[0]))
    taken, spans = [False] * len(raw), []
    for s, e, label, _ in cands:
        if any(taken[s:e]):
            continue
        for i in range(s, e):
            taken[i] = True
        spans.append([s, e, label])
    return sorted(spans)


@dataclass
class EventScanner:
    parties: dict
    persons: set
    whole: list
    fullname: dict
    rows: dict = field(default_factory=dict)
    last: object = None
    since: int = 0

    def scan(self, sent, s, e):
        named = []
        for pid, x in self.parties.items():
            m = next((m for m in x["mentions"] if m in sent), None)
            if not m:
                continue
            self.rows[(pid, s)] = {"mention": m, "span": (s, e), "labels": set()}
            if pid in self.persons:
                named += [(sent.rfind(f) + len(f), len(f), pid, f) for f in x["mentions"] if f in sent]
        if named:
            _, _, lp, lm = max(named)
            self.last, self.since = ((lp, lm) if self.parties[lp]["party"] == "Suspect" else None), 0
        elif self.last and self.since < CARRY:
            self.since += 1
            self.rows[(self.last[0], s)] = {"mention": self.last[1], "span": (s, e), "labels": set()}
        names_suspect = any(self.parties[q]["party"] == "Suspect" for _, _, q, _ in named)
        add_whole_questions(self.rows, self.whole, self.fullname, s, e, sent, names_suspect)


def _build_event_rows(raw, lab):
    parties = {x["id"]: x for k in ("persons", "orgs") for x in lab.get(k, [])}
    persons = {x["id"] for x in lab.get("persons", [])}
    suspects = sorted(p for p in persons if parties[p]["party"] == "Suspect")
    fullname = {
        p: max((m for m in parties[p]["mentions"] if m in raw), key=len, default=parties[p]["mentions"][0])
        for p in suspects
    }
    lines = raw.split("\n")
    order = next((sum(len(x) + 1 for x in lines[:k]) for k, x in enumerate(lines) if "".join(x.split()) == "主文"), 0)
    whole = [p for p in suspects if any(m in raw[:order] for m in parties[p]["mentions"])] or suspects
    scanner = EventScanner(parties, persons, whole, fullname)
    for s, e in sentences(raw):
        scanner.scan(raw[s:e], s, e)
    return scanner.rows, whole


@dataclass
class SplitWriter:
    name: str
    path: dict
    ner: object
    ev: object
    stats: Counter

    def write_doc(self, doc):
        lab = _load_json(self.path[doc], encoding="utf-8-sig")
        raw = raw_text(doc)
        text = normalise(raw)
        spans = _build_ner_spans(raw, lab)
        self.stats[f"{self.name} ner spans"] += len(spans)
        self.ner.write(json.dumps({"doc": doc, "text": text, "spans": spans}, ensure_ascii=False) + "\n")
        rows, whole = _build_event_rows(raw, lab)
        label_event_rows(raw, rows, lab.get("events", []), self.stats)
        self._emit_ev_rows(doc, text, whole, rows)

    def _emit_ev_rows(self, doc, text, whole, rows):  # noqa: PLR0913
        for (pid, s), r in rows.items():
            if (
                self.name == "train"
                and r.get("wide")
                and not r["labels"]
                and zlib.crc32(f"{doc}|{s}|{pid}".encode()) % len(whole) >= 3
            ):
                self.stats["train wide negative rows left out"] += 1
                continue
            a, b = r["span"]
            payload = {
                "doc": doc,
                "mention": normalise(r["mention"]),
                "sentence": text[a:b].strip(),
                "labels": sorted(r["labels"]),
            }
            if r.get("caseonly"):
                payload["caseonly"] = True
            self.ev.write(json.dumps(payload, ensure_ascii=False) + "\n")
            _tally_ev(self.stats, self.name, r)


def _tally_ev(stats, name, r):
    stats[f"{name} ev rows"] += 1
    stats[f"{name} ev positive rows"] += bool(r["labels"])
    stats[f"{name} group rows"] += bool(r.get("group"))
    stats[f"{name} group positive rows"] += bool(r.get("group") and r["labels"])
    stats[f"{name} caseonly rows"] += bool(r.get("caseonly"))
    stats[f"{name} caseonly positive rows"] += bool(r.get("caseonly") and r["labels"])
    for label in r["labels"] if r.get("caseonly") else ():
        stats[f"{name} caseonly label {label}"] += 1


def main(label_dirs, out_dir, only_train=False):
    import paths

    labels_root = paths.LABELS
    excluded = set(_load_json(labels_root + "v6/npa/excluded.json")["docs"])
    dups = {d for v in ("v4", "v5") for d in _load_json(labels_root + f"{v}/duplicates.json")}
    near = [g for v in ("v4", "v5") for g in _load_json(labels_root + f"{v}/neardup-groups.json")]
    os.makedirs(out_dir, exist_ok=True)
    path = {os.path.basename(f)[:-5]: f.replace("\\", "/") for d in label_dirs for f in glob.glob(d + "*.json")}
    path = {d: p for d, p in path.items() if d not in excluded}
    in_group = {d: tuple(g) for g in near for d in g}
    split = _build_split(path, dups, in_group, out_dir, only_train)
    stats = Counter()
    for name, ids in split.items():
        if only_train and name != "train":
            continue
        with (
            open(out_dir + f"ner-{name}.jsonl", "w", encoding="utf-8") as ner,
            open(out_dir + f"ev-{name}.jsonl", "w", encoding="utf-8") as ev,
        ):
            writer = SplitWriter(name, path, ner, ev, stats)
            for doc in ids:
                writer.write_doc(doc)
    for k, v in sorted(stats.items()):
        print(k, v)
    print({k: len(v) for k, v in split.items()})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Turn gold labels into training rows.")
    parser.add_argument("--round")
    parser.add_argument("--out")
    parser.add_argument("--train-only", action="store_true")
    args = parser.parse_args()
    import paths

    rnd = args.round or paths.ROUND
    if rnd not in paths.ROUND_LABELS:
        parser.error("unknown label round")
    out = args.out.replace("\\", "/").rstrip("/") + "/" if args.out else paths.round_dir(rnd)
    assert os.path.exists(out + "split.json"), "the split is fixed: copy split.json into " + out + " first"
    main(paths.ROUND_LABELS[rnd], out, args.train_only)
