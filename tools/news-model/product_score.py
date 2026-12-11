"""Score saved Gemma answers against complete-agreement labels, counts only."""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from product_ollama import PROMPT, key, reading_settings
from product_registers import eligible_records
from product_labels import KIND, RELATIONS


def parse(text, answer, stats):
    spans, links = {}, set()
    if answer is None:
        stats["missing"] += 1
        return set(), links
    try:
        rows = json.loads(answer)
    except (ValueError, TypeError):
        stats["non_json"] += 1
        stats["malformed"] += 1
        return set(), links
    if isinstance(rows, dict):
        stats["single_object"] += 1
        rows = [rows]
    if (not isinstance(rows, list) or len(rows) != 1 or not isinstance(rows[0], dict)
            or rows[0].get("doc") != "1" or not isinstance(rows[0].get("spans"), list)
            or not isinstance(rows[0].get("links"), list)):
        stats["malformed"] += 1
        return set(), links
    row = rows[0]
    invalid = False
    ids = Counter(s["id"] for s in row["spans"] if isinstance(s, dict) and isinstance(s.get("id"), str))
    for item in row["spans"]:
        try:
            ident, tag, kind = item["id"], item["type"], item.get("kind", "")
            quote, n = item["quote"], item["occurrence"]
            if (not ident or ids[ident] != 1 or not isinstance(quote, str) or not quote.strip()
                    or type(n) is not int or n < 1 or not isinstance(kind, str)
                    or not (tag == "PRODUCT" and kind in KIND or tag in ("IDENTIFIER", "REFERENT") and not kind)):
                raise ValueError
            hits = list(re.finditer(re.escape(quote), text))
            if n > len(hits):
                stats["unaligned"] += 1
                raise ValueError
            spans[ident] = (*hits[n-1].span(), tag, kind)
        except (KeyError, TypeError, ValueError):
            invalid = True
            stats["bad_span"] += 1
    for link in row["links"]:
        try:
            left, right, kind = spans[link["from"]], spans[link["to"]], link["kind"]
            if left[2] != "PRODUCT" or left == right or not (
                kind == "IDENTIFIER" and right[2] == "IDENTIFIER"
                or kind in RELATIONS and right[2] in ("PRODUCT", "REFERENT")
            ):
                raise ValueError
            links.add((left, right, kind))
        except (KeyError, TypeError, ValueError):
            invalid = True
            stats["bad_link"] += 1
    linked = {right for _, right, _ in links}
    if any(s[2] == "IDENTIFIER" and s not in linked for s in spans.values()):
        invalid = True
    stats["malformed"] += int(invalid)
    return set(spans.values()), links


def items(spans, links):
    result = set()
    for a, b, tag, kind in spans:
        if tag != "REFERENT":
            result.add((tag, ((a, b),), (kind,)))
    for left, right, kind in links:
        task = "CODE_LINK" if kind == "IDENTIFIER" else "RELATION"
        result.add((task, (tuple(left[:2]), tuple(right[:2])), (kind, *left[2:], *right[2:])))
    return result


def pair(expected, answered, same):
    """Maximum one-to-one pairing for this tier, including nested mentions."""
    pairs = {}

    def assign(target, visited):
        for candidate in choices[target]:
            if candidate in visited:
                continue
            visited.add(candidate)
            if candidate not in pairs or assign(pairs[candidate], visited):
                pairs[candidate] = target
                return True
        return False

    choices = {t: [c for c in sorted(answered) if t[0] == c[0] and same(t[1], c[1])]
               for t in sorted(expected)}
    for target in choices:
        assign(target, set())
    return pairs


def overlap(left, right):
    return all(a < d and c < b for (a, b), (c, d) in zip(left, right))


def compare(expected, answered, table):
    for task, _, kinds in expected:
        table[task, kinds[0]]["gold"] += 1
    exact = expected & answered
    for task, _, kinds in exact:
        table[task, kinds[0]]["exact"] += 1
    expected = expected - exact
    answered = answered - exact
    for name, predicate in (("wrong_kind", lambda a, b: a == b), ("overlap", overlap)):
        matches = pair(expected, answered, predicate)
        for task, _, kinds in matches.values():
            table[task, kinds[0]][name] += 1
        expected.difference_update(matches.values())
        answered.difference_update(matches)
    for task, _, kinds in answered:
        table[task, kinds[0]]["false"] += 1


def score(labels, out):
    config = json.loads((out / "config.json").read_bytes())
    if config["prompt"] != PROMPT or config["settings"] not in (reading_settings(False), reading_settings(True)):
        raise SystemExit("unexpected prompt or model settings")
    tables = defaultdict(lambda: defaultdict(Counter))
    stats = defaultdict(Counter)
    for doc, text, row in eligible_records(labels):
        split = row["split"]
        gold = items(row["spans"], row["links"])
        result = json.loads((out / split / (key(doc, text) + ".json")).read_bytes())
        counters = Counter(documents=1, seconds=result["seconds"], attempts=result["attempts"])
        if result.get("stop") == "length":
            counters["length_limit"] += 1
        found = items(*parse(text, result["answer"], counters))
        groups = ["all"]
        if not any(task == "PRODUCT" for task, _, _ in gold):
            groups.append("empty")
        for group in groups:
            stats[split, group].update(counters)
            compare(gold, found, tables[split, group])
            for task, kind in {(task, kinds[0]) for task, _, kinds in gold}:
                tables[split, group][task, kind].update(counters)
    for group, counts in sorted(stats.items()):
        table = tables[group]
        print(*group, {k: v for k, v in counts.items() if k != "seconds"},
              "seconds/doc", round(counts["seconds"] / counts["documents"], 2))
        fields = "gold exact wrong_kind overlap false".split()
        print("task kind", *fields, "gold_docs missing malformed seconds/doc")
        for task, kind in sorted(table):
            row = table[task, kind]
            timing = round(row["seconds"] / row["documents"], 2) if row["documents"] else "-"
            print(task, kind or "-", *(row[field] for field in fields),
                  row["documents"], row["missing"], row["malformed"], timing)
        totals = sum((c for (task, _), c in table.items() if task == "PRODUCT"), Counter())
        print("PRODUCT TOTAL", *(totals[field] for field in fields))
        if group[1] == "empty":
            print("false products/100", round(totals["false"] * 100 / counts["documents"], 2))


def selfcheck():
    text = "Alpha Beta 123 Delta"
    first, second, code = (0, 5, "PRODUCT", "FUND"), (6, 10, "PRODUCT", "DEBT"), (11, 14, "IDENTIFIER", "")
    gold = items([first, second, code], [(second, code, "IDENTIFIER"), (first, second, "UNDERLYING")])
    row = dict(doc="1", spans=[
        dict(id="a", type="PRODUCT", kind="FUND", quote="Alpha", occurrence=1),
        dict(id="b", type="PRODUCT", kind="EQUITY", quote="Beta", occurrence=1),
        dict(id="c", type="IDENTIFIER", quote="12", occurrence=1),
        dict(id="d", type="PRODUCT", kind="FUND", quote="Delta", occurrence=1)],
        links=[{"from": "b", "to": "c", "kind": "IDENTIFIER"},
               {"from": "a", "to": "b", "kind": "UNDERLYING"}])
    stats, table = Counter(), defaultdict(Counter)
    compare(gold, items(*parse(text, json.dumps([row]), stats)), table)
    assert not stats["malformed"]
    assert table["PRODUCT", "FUND"] == dict(gold=1, exact=1, false=1)
    assert table["PRODUCT", "DEBT"] == dict(gold=1, wrong_kind=1)
    assert table["IDENTIFIER", ""] == dict(gold=1, overlap=1)
    assert table["CODE_LINK", "IDENTIFIER"] == dict(gold=1, overlap=1)
    assert table["RELATION", "UNDERLYING"] == dict(gold=1, wrong_kind=1)
    parse(text, "?", stats)
    parse(text, None, stats)
    assert stats["non_json"] == stats["malformed"] == stats["missing"] == 1
    assert parse(text, json.dumps(row), stats) == parse(text, json.dumps([row]), stats)
    assert stats["single_object"] == 1
    row["spans"][0]["quote"] = "absent"
    assert len(parse(text, json.dumps([row]), stats)[0]) == 3 and stats["unaligned"] == 1
    print("selfcheck passed")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("labels", type=Path, nargs="?")
    parser.add_argument("out", type=Path, nargs="?")
    parser.add_argument("--selfcheck", action="store_true")
    args = parser.parse_args()
    if args.selfcheck:
        selfcheck()
    elif args.labels and args.out:
        score(args.labels, args.out)
    else:
        parser.error("supply labels and out")
