"""Score frozen gold against strict and optional Profile-person evaluator dumps at 0.40."""

import argparse
import json
import sys
from collections import Counter
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))


def counts(gold, predicted):
    tp = len(gold & predicted)
    fp = len(predicted - gold)
    fn = len(gold - predicted)
    denominator = 2 * tp + fp + fn
    return {"tp": tp, "fp": fp, "fn": fn, "f1": 2 * tp / denominator if denominator else None}


def event_parties(doc, event, roles):
    from prep import event_label

    undecided = event.get("undetermined", False)
    if not isinstance(undecided, bool):
        raise ValueError("Expected a Boolean undetermined marker")
    for party in event["persons"] + event["orgs"]:
        key = (doc, party, roles[party], event_label(event))
        marker = (doc, party, roles[party], "prior")
        yield key, marker, undecided, event.get("prior")


def read_reference(doc, label_root, sources):
    candidates = [label_root / source / (doc + ".json") for source in sources]
    source = next((p for p in reversed(candidates) if p.exists()), None)
    if source is None:
        raise FileNotFoundError("Missing event reference")
    return json.loads(source.read_bytes())


def references(documents, label_root, sources, parties):
    for doc in documents:
        ref = read_reference(doc, label_root, sources)
        roles = {p["id"]: p["party"] for p in ref.get("persons", []) + ref.get("orgs", [])}
        parties.update((doc, party) for party in roles)
        yield from (row for event in ref["events"] for row in event_parties(doc, event, roles))


def reference(documents, label_root, sources):
    current, prior_types, prior_markers, undetermined = set(), set(), set(), set()
    parties = set()

    for key, marker, undecided, prior in references(documents, label_root, sources, parties):
        target = prior_types if prior else current
        (undetermined if undecided else target).add(key)
        (undetermined if undecided else prior_markers).update([marker] if prior else [])
    gold = current | prior_types | prior_markers
    return gold, prior_types - current, prior_markers, parties, undetermined - gold


def read_prediction(line, documents):
    fields = line.split("\t")
    if len(fields) != 14 or fields[0] not in documents:
        raise ValueError("Expected a product .pv row from the requested dev split")
    doc, party, event, probability = fields[:4]
    score = float(probability)
    if not 0 <= score <= 1:
        raise ValueError("Invalid event probability")
    return score, (doc, party, fields[-2], event)


def strict_predictions(dump, documents):
    lines = dump.read_text(encoding="utf-8-sig").splitlines()
    rows = (read_prediction(line, documents) for line in lines)
    return {key for score, key in rows if score >= 0.40}


def profile_members(fields, parties, used):
    if len(fields) != 8:
        raise ValueError("Expected a profile-members dump")
    doc, anchor = fields[:2]
    members = {(doc, party) for party in fields[7].split(",")}
    if (doc, anchor) not in members or members - parties or used & members:
        raise ValueError("Invalid Profile-person group")
    used.update(members)
    return doc, anchor, members


def document_record(fields, manifest):
    if len(fields) != 3 or fields[0] != "#":
        return False
    _, doc, total = fields
    if doc in manifest:
        raise ValueError("Repeated Profile-person document record")
    manifest[doc] = int(total)
    return True


def profile_rows(dump, parties, documents):
    used = set()
    manifest, actual = {}, Counter()
    rows = dump.read_text(encoding="utf-8-sig").splitlines()
    if not rows:
        raise ValueError("Empty Profile-person dump")
    fields_list = (line.split("\t") for line in rows)
    for fields in (item for item in fields_list if not document_record(item, manifest)):
        doc, anchor, members = profile_members(fields, parties, used)
        actual[doc] += 1
        yield doc, anchor, members, fields[6]
    if manifest.keys() != documents or any(actual[doc] != total for doc, total in manifest.items()):
        raise ValueError("Incomplete Profile-person dump or unexpected split")


def profile_keys(dump, gold, parties, documents, undetermined=()):

    profiles = set()
    events = {}
    for doc, party, _, event in gold:
        events.setdefault((doc, party), set()).add(event)
    uncertain_events = {}
    for doc, party, _, event in undetermined:
        uncertain_events.setdefault((doc, party), set()).add(event)
    expected, predicted, ignored = set(), set(), set()
    for doc, anchor, members, values in profile_rows(dump, parties, documents):
        profiles.add((doc, anchor))
        expected.update((doc, anchor, e) for m in members for e in events.get(m, ()))
        ignored.update((doc, anchor, e) for m in members for e in uncertain_events.get(m, ()))
        predicted.update((doc, anchor, e) for e in values.split(",") if e)
    return profiles, expected, predicted, ignored


def profile_counts(dump, gold, parties, documents, undetermined=()):
    profiles, expected, predicted, ignored = profile_keys(dump, gold, parties, documents, undetermined)
    result = counts(expected, predicted - (ignored - expected))
    return dict(persons=len(profiles), passes_gate=2 * result["tp"] > 19 * (result["fp"] + result["fn"]), **result)


def dev_reference(split):
    import paths

    if split == "dev":
        folder = Path(paths.round_dir(paths.ROUND))
        sources = ["v6/ver", "v6/npa/fin", "v7/ver", "review-current/fix"]
    else:
        folder = Path(paths.DEV2)
        sources = ["v10/ver"]
    documents = set(json.loads((folder / "split.json").read_bytes())["dev"])
    return documents, reference(documents, Path(paths.LABELS), sources)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("split", choices=["dev", "dev2"])
    parser.add_argument("dump", type=Path)
    parser.add_argument("--profile", type=Path, help="Profile-person dump at 0.40 with profile-members")
    args = parser.parse_args()
    documents, (gold, prior_only, markers, parties, undetermined) = dev_reference(args.split)
    predicted = strict_predictions(args.dump, documents)
    strict = dict(documents=len(documents), **counts(gold, predicted - undetermined))
    if args.profile is None:
        print(json.dumps(strict))
        return
    print(
        json.dumps(
            {
                "profile": profile_counts(args.profile, gold, parties, documents, undetermined),
                "strict": strict,
                "historical_recall": {
                    "typed": {"found": len(prior_only & predicted), "gold": len(prior_only)},
                    "markers": {"found": len(markers & predicted), "gold": len(markers)},
                },
            }
        )
    )


if __name__ == "__main__":
    try:
        main()
    except (OSError, KeyError, ValueError, TypeError) as error:
        raise SystemExit(f"Cannot score role events ({type(error).__name__})") from None
