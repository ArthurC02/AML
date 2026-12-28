import argparse
import collections
import glob
import hashlib
import json
import os
import sys

here = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [here, os.path.dirname(here)]
import paths
import prep

from reading_fold import for_reading


def _load_config(options):
    if options.split == "dev":
        with open(paths.round_dir(paths.ROUND) + "split.json", encoding="utf-8") as f:
            split = json.load(f)
        dirs = [paths.LABELS + d for d in ("v6/ver/", "v6/npa/fin/", "v7/ver/")]
        return split, dirs + ([options.fixdir] if options.fixdir else [])
    with open(paths.DEV2 + "split.json", encoding="utf-8") as f:
        return {"dev": json.load(f)["dev"]}, [paths.LABELS + "v10/ver/"]


def _index_labels(dirs):
    path = {}
    for d in dirs:
        if not os.path.isdir(d):
            raise FileNotFoundError(d)
        for f in glob.glob(os.path.join(d, "*.json")):
            path[os.path.basename(f)[:-5]] = f
    return path


def _load_preds(dump, thr):
    pred = collections.defaultdict(set)
    with open(dump, encoding="utf-8") as f:
        for line in f:
            d, k, lab, p, _, _ = line.rstrip("\n").split("\t")
            if float(p) >= thr:
                pred[d].add((k, lab))
    return pred


def _build_gold(lab, identical):
    canon, seen, mentions = {}, {}, {}
    for x in lab.get("persons", []) + lab.get("orgs", []):
        for m in x["mentions"]:
            canon.setdefault(x["id"], seen.setdefault(m, x["id"]))
        mentions[x["id"]] = [for_reading(m) for m in x["mentions"]]
    cz = (lambda i: canon.get(i, i)) if identical else (lambda i: i)
    gold = set()
    for ev in lab.get("events", []):
        for party in ev["persons"] + ev["orgs"]:
            pid = cz(party)
            gold.add((pid, prep.event_label(ev)))
            if ev.get("prior"):
                gold.add((pid, "prior"))
    return cz, mentions, gold


def _resolve_fragment(k, doc, raw, mentions, cz):  # noqa: PLR0913
    name = next(
        (
            raw[i : i + n]
            for n in range(1, 13)
            for i in range(len(raw) - n + 1)
            if hashlib.sha256((doc + "\0x:" + raw[i : i + n]).encode()).hexdigest() == k[2:]
        ),
        None,
    )
    owners = {cz(party) for party, forms in mentions.items() if name and any(name in m for m in forms)}
    return owners.pop() if len(owners) == 1 else k


def _score_doc(doc, mode, path, pred, per):  # noqa: PLR0913
    with open(path[doc], encoding="utf-8-sig") as f:
        lab = json.load(f)
    cz, mentions, gold = _build_gold(lab, "identically" in mode)
    need_raw = mode != "strict" and any(k.startswith("x:") for k, _ in pred[doc])
    raw = for_reading(prep.raw_text(doc)) if need_raw else ""
    got = {
        (cz(_resolve_fragment(k, doc, raw, mentions, cz) if k.startswith("x:") and mode != "strict" else k), lab_name)
        for k, lab_name in pred[doc]
    }
    xleft = sum(k.startswith("x:") for k, _ in got)
    tp = fp = fn = 0
    for c in got | gold:
        idx = 0 if c in got and c in gold else 1 if c in got else 2
        per[c[1]][idx] += 1
        tp += idx == 0
        fp += idx == 1
        fn += idx == 2
    return tp, fp, fn, xleft


def main():
    parser = argparse.ArgumentParser(description="Score an evaluator dump against every labelled event.")
    parser.add_argument("split", choices=("dev", "dev2"))
    parser.add_argument("dump")
    parser.add_argument("threshold", type=float, nargs="?", default=0.3)
    parser.add_argument("fixdir", nargs="?")
    options = parser.parse_args()
    split, dirs = _load_config(options)
    path, pred = _index_labels(dirs), _load_preds(options.dump, options.threshold)
    per = collections.defaultdict(lambda: [0, 0, 0])
    for mode in ("strict", "fragment", "fragment + persons written identically are one name"):
        per = collections.defaultdict(lambda: [0, 0, 0])
        totals = [_score_doc(doc, mode, path, pred, per) for doc in split["dev"] if doc in path]
        tp, fp, fn, xleft = (sum(col) for col in zip(*totals, strict=False)) if totals else (0, 0, 0, 0)
        print(
            f"{mode}: gold {tp + fn} P {tp / (tp + fp):.3f} R {tp / (tp + fn):.3f} F1 {2 * tp / (2 * tp + fp + fn):.3f} "
            f"(tp {tp} fp {fp} of which unlabelled names {xleft}, fn {fn})"
        )
    print("fn by label:", sorted(((k, v[2]) for k, v in per.items() if v[2]), key=lambda x: -x[1])[:12])


if __name__ == "__main__":
    main()
