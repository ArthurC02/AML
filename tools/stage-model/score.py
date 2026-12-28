import collections
import json
import sys

USAGE = """Classifier against the rules on the same persons. Counts only.
usage: score.py out/pred-<set>-e<k>.jsonl <AML_EVAL>/sg-<set>-r17.tsv
"""


def _load_wrong(path):
    with open(path, encoding="utf-8") as f:
        rows = [line.rstrip("\n").split("\t") for line in f]
    return {(r[0], r[1]): (r[2].upper(), r[3].upper()) for r in rows}


def _count_rows(pred, wrong):
    c = collections.Counter()
    for r in pred:
        clf, rule = r["pred"] == r["gold"], (r["doc"], r["person"]) not in wrong
        bucket = "both" if clf and rule else "only rules" if rule else "only classifier" if clf else "neither"
        for k in ("all", r["kind"]):
            c[(k, "n")] += 1
            c[(k, "clf")] += clf
            c[(k, "rule")] += rule
            c[(k, bucket)] += 1
    return c


def main():
    if sys.argv[1:] == ["--help"]:
        print(USAGE)
        sys.exit(0)
    with open(sys.argv[1], encoding="utf-8") as f:
        pred = [json.loads(line) for line in f]
    wrong = _load_wrong(sys.argv[2])
    keys = {(r["doc"], r["person"]) for r in pred}
    assert all(wrong[(r["doc"], r["person"])][0] == r["gold"] for r in pred if (r["doc"], r["person"]) in wrong), (
        "reference differs from the tsv"
    )
    c = _count_rows(pred, wrong)
    print(f"persons {len(pred)} | tsv rows not in the prediction file {len(set(wrong) - keys)}")
    for k in ["all", *sorted({r["kind"] for r in pred})]:
        print(
            f"{k:<14s} n {c[(k, 'n')]:4d} | classifier right {c[(k, 'clf')]:4d} | rules right {c[(k, 'rule')]:4d} "
            f"| both {c[(k, 'both')]}, only rules {c[(k, 'only rules')]}, "
            f"only classifier {c[(k, 'only classifier')]}, neither {c[(k, 'neither')]}"
        )


if __name__ == "__main__":
    main()
