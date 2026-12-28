import collections
import json
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "stage-model"))
import gold
import paths

USAGE = """Recheck of the hardest persons of a development court set by two further blind passes.
usage: recheck.py pick <set> <eval out dir> <dir>
       recheck.py compare <set> <dir>
"""


def tsv(p):
    with open(p, encoding="utf-8") as f:
        return [line.rstrip("\n").split("\t") for line in f if line.strip()]


def pick(rows):
    return [(r[0], r[1]) for r in rows[1:] if sum(x != r[2] for x in r[3:6]) >= 2]


def compare(ref, a, b):
    c = collections.Counter()
    for k, s in ref.items():
        x, y = a.get(k), b.get(k)
        c["confirmed" if x == y == s else "label error" if x == y else "split"] += 1
        if x != y and s in (x, y):
            c["split, one pass gives the reference"] += 1
    return c


def selfcheck():
    rows = [
        ["doc", "person", "reference", "rules", "classifier", "llm"],
        ["d", "P1", "CONVICTED", "CONVICTED", "INDICTED", "UNKNOWN"],
        ["d", "P2", "CONVICTED", "CONVICTED", "CONVICTED", "INDICTED"],
    ]
    assert pick(rows) == [("d", "P1")]
    ref = {("d", "P1"): "CONVICTED", ("d", "P2"): "INDICTED", ("d", "P3"): "ALLEGED"}
    a = {("d", "P1"): "CONVICTED", ("d", "P2"): "WANTED", ("d", "P3"): "ALLEGED"}
    b = {("d", "P1"): "CONVICTED", ("d", "P2"): "WANTED", ("d", "P3"): "UNKNOWN"}
    assert compare(ref, a, b) == {
        "confirmed": 1,
        "label error": 1,
        "split": 1,
        "split, one pass gives the reference": 1,
    }
    for s in ("Accept5", "V11"):
        _assert_refused(s)
    print("selfcheck OK")


def _assert_refused(name):
    try:
        main(["pick", name, ".", "."])
    except SystemExit as e:
        assert e.code == USAGE, name
    else:
        raise AssertionError(name)


def _run_pick(name, docs, eval_out, out_dir):  # noqa: PLR0913
    keys = pick(tsv(os.path.join(eval_out, name + ".tsv")))
    forms = {(d, p["id"]): "|".join(p["mentions"]) for d, doc in docs.items() for p in gold.suspects(doc)}
    os.makedirs(out_dir, exist_ok=True)
    with open(os.path.join(out_dir, "persons.tsv"), "w", encoding="utf-8", newline="\n") as w:
        w.writelines(f"{k[0]}\t{k[1]}\t{forms[k]}\n" for k in keys)
    print("persons", len(keys), "documents", len({d for d, _ in keys}))


def _run_compare(docs, target_dir):
    keys = [tuple(r[:2]) for r in tsv(os.path.join(target_dir, "persons.tsv"))]
    stage = {(d, p["id"]): gold.person_stage(doc, p) for d, doc in docs.items() for p in gold.suspects(doc)}
    a, b = ({tuple(r[:2]): r[2] for r in tsv(os.path.join(target_dir, x + ".tsv"))} for x in "ab")
    print("persons", len(keys), dict(compare({k: stage[k] for k in keys}, a, b)))


def main(argv):
    if argv == ["--selfcheck"]:
        return selfcheck()
    if len(argv) < 3 or paths.held([argv[1]]) or argv[0] not in ("pick", "compare"):
        sys.exit(USAGE)
    with open(paths.COURT + argv[1] + ".jsonl", encoding="utf-8") as f:
        docs = {d["doc"]: d for d in map(json.loads, f)}
    if argv[0] == "pick" and len(argv) == 4:
        _run_pick(argv[1], docs, argv[2], argv[3])
    elif argv[0] == "compare" and len(argv) == 3:
        _run_compare(docs, argv[2])
    else:
        sys.exit(USAGE)


if __name__ == "__main__":
    main(sys.argv[1:])
