"""Report support and pairwise phi for the active labels in a prepared event job."""
import argparse
from collections import Counter, defaultdict
from itertools import combinations
import json
import math
from pathlib import Path


def summarize(rows, heads):
    counts = Counter()
    positive_rows = Counter()
    positives = defaultdict(Counter)
    documents = defaultdict(set)
    pairs = defaultdict(Counter)
    incomplete = defaultdict(list)
    case_heads = {label for label in heads if label.split("-")[0] in {"Investigation", "Referral"}}
    for row in rows:
        case = bool(row.get("caseonly"))
        active = set(row["labels"])
        if not active <= heads:
            raise ValueError("Row contains a label outside the checkpoint label map")
        if case:
            active &= case_heads
        unknown = set(row.get("unknown_heads", []))
        if unknown:
            if unknown & active or not unknown <= (case_heads if case else heads):
                raise ValueError("Unknown supervision must name unlabelled, active heads")
            incomplete[case].append((unknown, active))
        counts[case] += 1
        positive_rows[case] += bool(active)
        documents[case].add(row["doc"])
        for label in active:
            positives[case, label][row["doc"]] += 1
        pairs[case].update(combinations(sorted(active), 2))

    result = {}
    for case, n in counts.items():
        labels = sorted(case_heads if case else heads)
        support = {}
        for label in labels:
            docs = positives[case, label]
            support[label] = dict(rows=docs.total(), documents=len(docs), largest_document_rows=max(docs.values(), default=0),
                                  known_rows=n-sum(label in missing for missing, _ in incomplete[case]))
        correlations = []
        for left, right in combinations(labels, 2):
            a, b = support[left]["rows"], support[right]["rows"]
            both = pairs[case][left, right]
            known = n
            for missing, active in incomplete[case]:
                if left in missing or right in missing:
                    known -= 1
                    a -= left in active
                    b -= right in active
            denominator = math.sqrt(a * b * (known - a) * (known - b))
            if denominator:
                correlations.append(dict(left=left, right=right, known_rows=known, joint_rows=both, phi=(known * both - a * b) / denominator))
        result["case_only" if case else "ordinary"] = dict(rows=n, documents=len(documents[case]),
            positive_rows=positive_rows[case], labels=support, associations=sorted(correlations, key=lambda p: -abs(p["phi"])))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("job", type=Path, help="Prepared event job directory")
    job = parser.parse_args().job
    config = json.loads((job / "models/ev-start/config.json").read_bytes())
    with (job / "data/ev-train.jsonl").open(encoding="utf-8-sig") as source:
        print(json.dumps(summarize(map(json.loads, source), set(config["id2label"].values())), indent=2))
