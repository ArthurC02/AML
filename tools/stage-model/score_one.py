import collections
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gold
import paths

USAGE = """Gemma 12B with one person per call (job49) against the reference and earlier all-persons runs. Counts only.
usage: score_one.py <out dir> [--heldback]
"""
SETS = ["dev", "dev2", "v9", "accept", "accept3", "accept4", "v11", "accept5"]
TAG = "gemma4_12b-it-q4_K_M"
DL = paths.DOWNLOADS


def source(s):
    return gold.COURT + s + ".jsonl" if s in gold.COURT_SETS else gold.REPORT + s + "-stage.jsonl"


def earlier(s):
    return DL + ("aml48" if s in gold.COURT_SETS else "aml45") + "/out/" + TAG + "/" + s + ".jsonl"


def _try_parse(line):
    try:
        return json.loads(line)
    except ValueError:
        return None


def load(path):
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8") as f:
        parsed = (_try_parse(line) for line in f)
        return {r["doc"]: r for r in parsed if r is not None}


def stages(recs):
    return {(r["doc"], str(p["id"])): p["stage"] for r in recs.values() for p in r["persons"]}


def _tally(ref, one, al):
    c = collections.Counter()
    for k, g in ref.items():
        a, b = one.get(k, "ABSENT") == g, al.get(k, "ABSENT") == g
        c["one"] += a
        c["all"] += b
        c["both" if a and b else "only one-person" if a else "only all-persons" if b else "neither"] += 1
        c["one MISSING"] += one.get(k) == "MISSING"
        c["one ABSENT"] += k not in one
        c["all ABSENT"] += k not in al
    return c


def score(s, one_path, all_path):
    with open(source(s), encoding="utf-8") as f:
        docs = [d for d in (json.loads(line) for line in f) if gold.suspects(d)]
    ref = {(d["doc"], str(p["id"])): gold.person_stage(d, p) for d in docs for p in gold.suspects(d)}
    one_recs, all_recs = load(one_path), load(all_path)
    one, al = stages(one_recs), stages(all_recs)
    c = _tally(ref, one, al)
    in_one = sum(d["doc"] in one_recs for d in docs)
    errs = sum(r["error"] is not None for r in one_recs.values())
    in_all = sum(d["doc"] in all_recs for d in docs)
    print(
        f"[{s}] documents {len(docs)}, in one-person output {in_one} (with error {errs}), "
        f"in all-persons output {in_all} | persons {len(ref)} | one-person MISSING {c['one MISSING']} "
        f"ABSENT {c['one ABSENT']} | all-persons ABSENT {c['all ABSENT']} | not in reference {len(set(one) - set(ref))}"
    )
    print(
        f"    right: one-person {c['one']}/{len(ref)}, all-persons {c['all']}/{len(ref)} "
        f"| both {c['both']}, only one-person {c['only one-person']}, "
        f"only all-persons {c['only all-persons']}, neither {c['neither']}"
    )
    return c, len(ref)


def main():
    if sys.argv[1:] == ["--help"]:
        print(USAGE)
        sys.exit(0)
    args = [a for a in sys.argv[1:] if a != "--heldback"]
    if len(args) != 1:
        sys.exit(USAGE)
    root, heldback = args[0], "--heldback" in sys.argv
    if os.path.isdir(os.path.join(root, TAG)):
        root = os.path.join(root, TAG)
    tot, n = collections.Counter(), 0
    for s in (s for s in SETS if heldback or not paths.held([s])):
        p = os.path.join(root, s + ".jsonl")
        if not os.path.exists(p):
            print(f"[{s}] no one-person output")
            continue
        c, k = score(s, p, earlier(s))
        tot += c
        n += k
    print(
        f"[scored sets] persons {n} | right: one-person {tot['one']}, all-persons {tot['all']} "
        f"| both {tot['both']}, only one-person {tot['only one-person']}, "
        f"only all-persons {tot['only all-persons']}, neither {tot['neither']}"
    )


if __name__ == "__main__":
    main()
