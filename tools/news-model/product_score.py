import argparse
import json
import re
import sys
from collections import Counter, defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "labels"))
from product_labels import KIND, RELATIONS
from product_ollama import PROMPT, key, reading_settings
from product_registers import eligible_records


def _parse_spans(row, text, stats):
    spans, invalid = {}, False
    ids = Counter(s["id"] for s in row["spans"] if isinstance(s, dict) and isinstance(s.get("id"), str))
    for item in row["spans"]:
        try:
            spans[item["id"]] = _read_span(item, ids, text, stats)
        except (KeyError, TypeError, ValueError):
            invalid = True
            stats["bad_span"] += 1
    return spans, invalid


def _read_span(item, ids, text, stats):  # noqa: PLR0913
    ident, tag, kind = item["id"], item["type"], item.get("kind", "")
    quote, n = item["quote"], item["occurrence"]
    valid_kind = (tag == "PRODUCT" and kind in KIND) or (tag in ("IDENTIFIER", "REFERENT") and not kind)
    if (
        not ident
        or ids[ident] != 1
        or not isinstance(quote, str)
        or not quote.strip()
        or type(n) is not int
        or n < 1
        or not isinstance(kind, str)
        or not valid_kind
    ):
        raise ValueError
    hits = list(re.finditer(re.escape(quote), text))
    if n > len(hits):
        stats["unaligned"] += 1
        raise ValueError
    return (*hits[n - 1].span(), tag, kind)


def _parse_links(row, spans, stats):
    links, invalid = set(), False
    for link in row["links"]:
        try:
            left, right, kind = spans[link["from"]], spans[link["to"]], link["kind"]
            ok = (kind == "IDENTIFIER" and right[2] == "IDENTIFIER") or (
                kind in RELATIONS and right[2] in ("PRODUCT", "REFERENT")
            )
            if left[2] != "PRODUCT" or left == right or not ok:
                raise ValueError
            links.add((left, right, kind))
        except (KeyError, TypeError, ValueError):
            invalid = True
            stats["bad_link"] += 1
    return links, invalid


def _decode_rows(answer, stats):
    if answer is None:
        stats["missing"] += 1
        return None
    try:
        rows = json.loads(answer)
    except (ValueError, TypeError):
        stats["non_json"] += 1
        stats["malformed"] += 1
        return None
    if isinstance(rows, dict):
        stats["single_object"] += 1
        rows = [rows]
    if (
        not isinstance(rows, list)
        or len(rows) != 1
        or not isinstance(rows[0], dict)
        or rows[0].get("doc") != "1"
        or not isinstance(rows[0].get("spans"), list)
        or not isinstance(rows[0].get("links"), list)
    ):
        stats["malformed"] += 1
        return None
    return rows[0]


def parse(text, answer, stats):
    row = _decode_rows(answer, stats)
    if row is None:
        return set(), set()
    spans, bad_spans = _parse_spans(row, text, stats)
    links, bad_links = _parse_links(row, spans, stats)
    linked = {right for _, right, _ in links}
    orphan = any(s[2] == "IDENTIFIER" and s not in linked for s in spans.values())
    stats["malformed"] += int(bad_spans or bad_links or orphan)
    return set(spans.values()), links


def items(spans, links):
    result = {(tag, ((a, b),), (kind,)) for a, b, tag, kind in spans if tag != "REFERENT"}
    for left, right, kind in links:
        task = "CODE_LINK" if kind == "IDENTIFIER" else "RELATION"
        result.add((task, (tuple(left[:2]), tuple(right[:2])), (kind, *left[2:], *right[2:])))
    return result


def pair(expected, answered, same):
    pairs = {}
    choices = {t: [c for c in sorted(answered) if t[0] == c[0] and same(t[1], c[1])] for t in sorted(expected)}

    def assign(target, visited):
        for candidate in choices[target]:
            if candidate in visited:
                continue
            visited.add(candidate)
            if candidate not in pairs or assign(pairs[candidate], visited):
                pairs[candidate] = target
                return True
        return False

    for target in choices:
        assign(target, set())
    return pairs


def overlap(left, right):
    return all(a < d and c < b for (a, b), (c, d) in zip(left, right, strict=True))


def compare(expected, answered, table):
    for task, _, kinds in expected:
        table[task, kinds[0]]["gold"] += 1
    exact = expected & answered
    for task, _, kinds in exact:
        table[task, kinds[0]]["exact"] += 1
    expected, answered = expected - exact, answered - exact
    for name, predicate in (("wrong_kind", lambda a, b: a == b), ("overlap", overlap)):
        matches = pair(expected, answered, predicate)
        for task, _, kinds in matches.values():
            table[task, kinds[0]][name] += 1
        expected.difference_update(matches.values())
        answered.difference_update(matches)
    for task, _, kinds in answered:
        table[task, kinds[0]]["false"] += 1


def _print_group(group, counts, table):
    print(
        *group,
        {k: v for k, v in counts.items() if k != "seconds"},
        "seconds/doc",
        round(counts["seconds"] / counts["documents"], 2),
    )
    fields = ("gold", "exact", "wrong_kind", "overlap", "false")
    print("task kind", *fields, "gold_docs missing malformed seconds/doc")
    for task, kind in sorted(table):
        row = table[task, kind]
        timing = round(row["seconds"] / row["documents"], 2) if row["documents"] else "-"
        print(task, kind or "-", *(row[f] for f in fields), row["documents"], row["missing"], row["malformed"], timing)
    totals = sum((c for (task, _), c in table.items() if task == "PRODUCT"), Counter())
    print("PRODUCT TOTAL", *(totals[f] for f in fields))
    if group[1] == "empty":
        print("false products/100", round(totals["false"] * 100 / counts["documents"], 2))


def score(labels, out):
    config = json.loads((out / "config.json").read_bytes())
    if config["prompt"] != PROMPT or config["settings"] not in (reading_settings(False), reading_settings(True)):
        raise SystemExit("unexpected prompt or model settings")
    tables, stats = defaultdict(lambda: defaultdict(Counter)), defaultdict(Counter)
    for doc, text, row in eligible_records(labels):
        split, gold = row["split"], items(row["spans"], row["links"])
        result = json.loads((out / split / (key(doc, text) + ".json")).read_bytes())
        counters = Counter(documents=1, seconds=result["seconds"], attempts=result["attempts"])
        if result.get("stop") == "length":
            counters["length_limit"] += 1
        found = items(*parse(text, result["answer"], counters))
        for group in ("all", *(() if any(t == "PRODUCT" for t, _, _ in gold) else ("empty",))):
            stats[split, group].update(counters)
            compare(gold, found, tables[split, group])
            for task, kind in {(task, kinds[0]) for task, _, kinds in gold}:
                tables[split, group][task, kind].update(counters)
    for group, counts in sorted(stats.items()):
        _print_group(group, counts, tables[group])


def selfcheck():
    text = "Alpha Beta 123 Delta"
    first, second, code = (0, 5, "PRODUCT", "FUND"), (6, 10, "PRODUCT", "DEBT"), (11, 14, "IDENTIFIER", "")
    gold = items([first, second, code], [(second, code, "IDENTIFIER"), (first, second, "UNDERLYING")])
    row = {
        "doc": "1",
        "spans": [
            {"id": "a", "type": "PRODUCT", "kind": "FUND", "quote": "Alpha", "occurrence": 1},
            {"id": "b", "type": "PRODUCT", "kind": "EQUITY", "quote": "Beta", "occurrence": 1},
            {"id": "c", "type": "IDENTIFIER", "quote": "12", "occurrence": 1},
            {"id": "d", "type": "PRODUCT", "kind": "FUND", "quote": "Delta", "occurrence": 1},
        ],
        "links": [{"from": "b", "to": "c", "kind": "IDENTIFIER"}, {"from": "a", "to": "b", "kind": "UNDERLYING"}],
    }
    stats, table = Counter(), defaultdict(Counter)
    compare(gold, items(*parse(text, json.dumps([row]), stats)), table)
    assert not stats["malformed"] and table["PRODUCT", "FUND"] == {"gold": 1, "exact": 1, "false": 1}
    assert table["PRODUCT", "DEBT"] == {"gold": 1, "wrong_kind": 1} and table["IDENTIFIER", ""] == {
        "gold": 1,
        "overlap": 1,
    }
    assert table["CODE_LINK", "IDENTIFIER"] == {"gold": 1, "overlap": 1} and table["RELATION", "UNDERLYING"] == {
        "gold": 1,
        "wrong_kind": 1,
    }
    parse(text, "?", stats)
    parse(text, None, stats)
    assert stats["non_json"] == stats["malformed"] == stats["missing"] == 1
    assert parse(text, json.dumps(row), stats) == parse(text, json.dumps([row]), stats) and stats["single_object"] == 1
    row["spans"][0]["quote"] = "absent"
    assert len(parse(text, json.dumps([row]), stats)[0]) == 3 and stats["unaligned"] == 1
    print("selfcheck passed")


def main():
    parser = argparse.ArgumentParser(description="Score saved Gemma answers against complete-agreement labels.")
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


if __name__ == "__main__":
    main()
