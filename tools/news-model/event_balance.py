import argparse
import json
import math
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from itertools import combinations
from pathlib import Path


@dataclass
class BalanceCounts:
    heads: set
    case_heads: set
    counts: Counter = field(default_factory=Counter)
    positive_rows: Counter = field(default_factory=Counter)
    positives: dict = field(default_factory=lambda: defaultdict(Counter))
    documents: dict = field(default_factory=lambda: defaultdict(set))
    pairs: dict = field(default_factory=lambda: defaultdict(Counter))
    incomplete: dict = field(default_factory=lambda: defaultdict(list))

    def ingest(self, row):
        case = bool(row.get("caseonly"))
        active = set(row["labels"])
        if not active <= self.heads:
            raise ValueError("Row contains a label outside the checkpoint label map")
        if case:
            active &= self.case_heads
        unknown = set(row.get("unknown_heads", []))
        if unknown and (unknown & active or not unknown <= (self.case_heads if case else self.heads)):
            raise ValueError("Unknown supervision must name unlabelled, active heads")
        if unknown:
            self.incomplete[case].append((unknown, active))
        self.counts[case] += 1
        self.positive_rows[case] += bool(active)
        self.documents[case].add(row["doc"])
        for label in active:
            self.positives[case, label][row["doc"]] += 1
        self.pairs[case].update(combinations(sorted(active), 2))

    def known_pair(self, case, left, right, support):  # noqa: PLR0913
        n, a, b = self.counts[case], support[left]["rows"], support[right]["rows"]
        for missing, active in self.incomplete[case]:
            if left in missing or right in missing:
                n -= 1
                a -= left in active
                b -= right in active
        return n, a, b

    def correlations(self, case, labels, support):
        out = []
        for left, right in combinations(labels, 2):
            known, a, b = self.known_pair(case, left, right, support)
            both = self.pairs[case][left, right]
            denominator = math.sqrt(a * b * (known - a) * (known - b))
            if denominator:
                phi = (known * both - a * b) / denominator
                out.append({"left": left, "right": right, "known_rows": known, "joint_rows": both, "phi": phi})
        return sorted(out, key=lambda p: -abs(p["phi"]))


def summarize(rows, heads):
    case_heads = {label for label in heads if label.split("-")[0] in {"Investigation", "Referral"}}
    bal = BalanceCounts(heads, case_heads)
    for row in rows:
        bal.ingest(row)
    result = {}
    for case, n in bal.counts.items():
        labels = sorted(case_heads if case else heads)
        support = {
            label: {
                "rows": bal.positives[case, label].total(),
                "documents": len(bal.positives[case, label]),
                "largest_document_rows": max(bal.positives[case, label].values(), default=0),
                "known_rows": n - sum(label in missing for missing, _ in bal.incomplete[case]),
            }
            for label in labels
        }
        result["case_only" if case else "ordinary"] = {
            "rows": n,
            "documents": len(bal.documents[case]),
            "positive_rows": bal.positive_rows[case],
            "labels": support,
            "associations": bal.correlations(case, labels, support),
        }
    return result


def main():
    parser = argparse.ArgumentParser(description="Report support and pairwise phi for active event job labels.")
    parser.add_argument("job", type=Path, help="Prepared event job directory")
    job = parser.parse_args().job
    config = json.loads((job / "models/ev-start/config.json").read_bytes())
    with (job / "data/ev-train.jsonl").open(encoding="utf-8-sig") as source:
        print(json.dumps(summarize(map(json.loads, source), set(config["id2label"].values())), indent=2))


if __name__ == "__main__":
    main()
