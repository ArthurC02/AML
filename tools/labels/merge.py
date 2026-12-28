import collections
import glob
import json
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "stage-model"))
import paths

USAGE = """Two blind label passes of court releases -> evaluator documents for agreed persons.
usage: merge.py <round> <out.jsonl> [--fin] [--force]
       merge.py check <round>/<pass>
"""
EV = {
    "CONVICTED": ["Conviction"],
    "ACQUITTED": ["Acquittal"],
    "DISMISSED": ["NonIndictment"],
    "INDICTED": ["Indictment"],
    "WANTED": ["WantedNotice"],
    "ALLEGED": ["Investigation"],
    "UNKNOWN": [],
}
KINDS = {"verdict", "ruling", "other"}
BAD = "persons with format errors"
FILE_ERRORS = ("doc differs from file name", "kind")


def load(d):
    result = {}
    for f in glob.glob(paths.LABELS + d + "/jy-*.json"):
        with open(f, encoding="utf-8-sig") as stream:
            result[os.path.basename(f)[:-5]] = json.load(stream)
    return result


def text(doc):
    with open(paths.COURT_RAW + doc + ".main.txt", encoding="utf-8-sig") as stream:
        return stream.read()


def _match_person(p, b_persons, c):
    matches = [x for x in b_persons if set(x["forms"]) & set(p["forms"])]
    if not matches:
        c["listed by one pass only"] += 1
        return False
    if matches[0]["stage"] != p["stage"]:
        c["stage differs"] += 1
        c[p["stage"] + "/" + matches[0]["stage"]] += 1
        return False
    c["same"] += 1
    return True


def _merge_doc(doc, a_doc, b_doc, raw, c):  # noqa: PLR0913
    t = raw(doc)
    people, events = [], []
    a_persons = a_doc["persons"]
    b_persons = b_doc["persons"] if b_doc is not None else None
    for p in a_persons:
        forms = [f for f in p["forms"] if f and f in t]
        if not forms or (b_persons is not None and not _match_person(p, b_persons, c)):
            continue
        people.append(
            {
                "id": f"P{len(people) + 1}",
                "role": "PER-Suspect",
                "party": "Suspect",
                "mentions": forms,
                "descriptors": [],
            }
        )
        if EV[p["stage"]]:
            events.append({"mention": forms[0], "sentence": "", "labels": EV[p["stage"]]})
    if b_persons is not None:
        c["listed by one pass only"] += sum(
            1 for x in b_persons if not any(set(x["forms"]) & set(p["forms"]) for p in a_persons)
        )
    return {"doc": doc, "old": False, "text": t, "ids": [], "people": people, "events": events} if people else None


def merge(A, B, raw):
    c, rows = collections.Counter(), []
    for doc in sorted(A):
        b_doc = None if B is None else B.get(doc, {"persons": []})
        row = _merge_doc(doc, A[doc], b_doc, raw, c)
        if row is not None:
            c["docs"] += 1
            rows.append(json.dumps(row, ensure_ascii=False))
    return rows, c


def _person_errors(p, t):
    forms = p.get("forms")
    if not isinstance(forms, list) or not forms or not all(isinstance(f, str) and f for f in forms):
        return ["forms"]
    checks = (
        ("no form in the text", not any(f in t for f in forms)),
        ("defendant", not isinstance(p.get("defendant"), bool)),
        ("stage", p.get("stage") not in EV),
    )
    return [k for k, bad in checks if bad]


def check(labels, raw):
    e = collections.Counter()
    for doc, lab in labels.items():
        if lab.get("doc") != doc:
            e["doc differs from file name"] += 1
        if lab.get("kind") not in KINDS:
            e["kind"] += 1
        t = raw(doc)
        for errs in (_person_errors(p, t) for p in lab.get("persons", [])):
            e.update(errs)
            if set(errs) - {"no form in the text"}:
                e[BAD] += 1
    return e


def refusal(passes, raw):
    bad = [
        f"pass {n}: {e[BAD]} persons, {sum(e[k] for k in FILE_ERRORS)} files"
        for n, lab in passes
        if (e := check(lab, raw)) and (e[BAD] or any(e[k] for k in FILE_ERRORS))
    ]
    return "refused, format errors (see merge.py check <round>/<pass>): " + "; ".join(bad) if bad else None


def selfcheck():
    raw = {"jy-1": "被告王小明判刑，李大華無罪，陳一二通緝。"}.get
    A = {
        "jy-1": {
            "doc": "jy-1",
            "kind": "verdict",
            "persons": [
                {"forms": ["王小明"], "defendant": True, "stage": "CONVICTED"},
                {"forms": ["李大華"], "defendant": True, "stage": "ACQUITTED"},
                {"forms": ["陳一二"], "defendant": False, "stage": "WANTED"},
            ],
        }
    }
    B = {
        "jy-1": {
            "doc": "jy-1",
            "kind": "verdict",
            "persons": [
                {"forms": ["王小明", "王男"], "defendant": True, "stage": "CONVICTED"},
                {"forms": ["李大華"], "defendant": True, "stage": "CONVICTED"},
                {"forms": ["張三"], "defendant": False, "stage": "UNKNOWN"},
            ],
        }
    }
    rows, c = merge(A, B, raw)
    d = json.loads(rows[0])
    assert [p["mentions"] for p in d["people"]] == [["王小明"]] and d["events"] == [
        {"mention": "王小明", "sentence": "", "labels": ["Conviction"]}
    ], d
    assert (c["same"], c["stage differs"], c["listed by one pass only"], c["docs"]) == (1, 1, 2, 1), c
    assert len(json.loads(merge(A, None, raw)[0][0])["people"]) == 3
    assert not check(A, raw) and check(B, raw) == {"no form in the text": 1}, check(B, raw)
    S = {
        "jy-1": {
            "doc": "jy-1",
            "kind": "verdict",
            "persons": [{"forms": "王小明", "defendant": True, "stage": "CONVICTED"}],
        }
    }
    assert refusal([("a", A), ("b", B)], raw) is None and refusal([("a", S), ("b", B)], raw).endswith(
        "pass a: 1 persons, 0 files"
    )
    print("selfcheck OK")


def _run_check(target):
    if not (lab := load(target)):
        sys.exit(f"no jy-*.json in labels/{target}")
    print("files", len(lab), "errors", dict(check(lab, text)) or "none")


def main(argv):
    if argv == ["--selfcheck"]:
        return selfcheck()
    if len(argv) == 2 and argv[0] == "check":
        return _run_check(argv[1])
    flags = argv[2:]
    if len(argv) < 2 or len(set(flags)) != len(flags) or set(flags) - {"--fin", "--force"}:
        sys.exit(USAGE)
    if os.path.exists(argv[1]) and "--force" not in flags:
        sys.exit(f"refused: {argv[1]} exists (--force overwrites it)")
    passes = (
        [("fin", load(argv[0] + "/fin"))]
        if "--fin" in flags
        else [("a", load(argv[0] + "/a")), ("b", load(argv[0] + "/b"))]
    )
    if empty := [n for n, lab in passes if not lab]:
        sys.exit(f"no jy-*.json in labels/{argv[0]}/{','.join(empty)}")
    if why := refusal(passes, text):
        sys.exit(why)
    rows, c = merge(passes[0][1], passes[1][1] if len(passes) == 2 else None, text)
    with open(argv[1], "w", encoding="utf-8") as f:
        f.write("\n".join(rows) + "\n")
    print(dict(c))


if __name__ == "__main__":
    main(sys.argv[1:])
