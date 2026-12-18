"""Count-only diagnostics on frozen Profile predictions. No model or training input."""
from collections import defaultdict
from fractions import Fraction
from pathlib import Path
import argparse
import json
import sys

STEPS = frozenset("Investigation Referral Indictment Questioning Arrest Detention Bail".split())


def _score(tp, fp, fn):
    den = 2 * tp + fp + fn
    return dict(tp=tp, fp=fp, fn=fn, f1=2 * tp / den if den else None,
                passes_gate=2 * tp > 19 * (fp + fn))


def _ceiling(fixed, gold, groups):
    # Keep the non-candidates fixed. For any optimal F1, including a group helps
    # exactly when its precision exceeds F1/2. Some optimum is therefore a prefix.
    tp, fp = len(fixed & gold), len(fixed - gold)
    best = (tp, fp)
    for correct, size in sorted(groups, key=lambda x: Fraction(*x), reverse=True):
        tp += correct
        fp += size - correct
        t, p = best
        if tp * (len(gold) + p) > t * (len(gold) + fp):
            best = tp, fp
    t, p = best
    return _score(t, p, len(gold) - t)


def owner_probe(profiles, predicted, gold, ignored):
    """Compare indistinguishable candidates and probe retrieval with the target hidden."""
    people, types, labels = defaultdict(set), defaultdict(set), defaultdict(set)
    for doc, person in profiles:
        people[doc].add(person)
    for doc, person, label in predicted:
        labels[doc, person].add(label)
        if label in STEPS:
            types[doc].add(label)

    pools = {name: defaultdict(set) for name in ("document", "steps", "steps_prior", "all_labels", "individual")}
    add, remove = set(), set()
    for doc, kinds in types.items():
        for kind in kinds:
            peers = defaultdict(set)
            for person in people[doc]:
                key = doc, person, kind
                others = labels[doc, person] - {kind}
                steps = frozenset(others & STEPS)
                signature = steps, "prior" in others
                if steps:
                    peers[signature].add(key)
                base = doc, kind, key in predicted
                pools["document"][base].add(key)
                pools["steps"][base, steps].add(key)
                pools["steps_prior"][base, signature].add(key)
                pools["all_labels"][base, frozenset(others)].add(key)
                pools["individual"][key].add(key)
            for group in peers.values():
                yes, no = group & predicted, group - predicted
                if len(no) == 1 and yes:
                    add.update(no)
                if len(yes) == 1 and no:
                    remove.update(yes)

    # References only enter here. Preserve every neighbour's raw output above.
    excluded = ignored - gold
    baseline = predicted - excluded
    fixed = {key for key in baseline if key[2] not in STEPS}
    bounds = {}
    for name, pool in pools.items():
        sizes = [(len(group & gold), len(group - excluded)) for group in pool.values() if group - excluded]
        mixed = [(n, size) for n, size in sizes if 0 < n < size]
        bounds[name] = dict(mixed_groups=len(mixed), mixed_keys=sum(size for _, size in mixed),
                            **_ceiling(fixed, gold, sizes))

    def score(keys):
        return _score(len(keys & gold), len(keys - gold), len(gold - keys))

    return dict(baseline=score(baseline), oracle=bounds,
                add_only=score(baseline | (add - excluded)), remove_only=score(baseline - remove),
                ignored_additions=len(add & excluded), ignored_removals=len(remove & excluded))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("split", choices=["dev", "dev2"])
    parser.add_argument("profile", type=Path, help="Frozen profile-members TSV at 0.40")
    args = parser.parse_args()
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from score_role_event import dev_reference, profile_keys
    documents, (gold, _, _, parties, unknown) = dev_reference(args.split)
    profiles, expected, predicted, ignored = profile_keys(args.profile, gold, parties, documents, unknown)
    print(json.dumps(owner_probe(profiles, predicted, expected, ignored)))


if __name__ == "__main__":
    try:
        main()
    except (OSError, KeyError, ValueError, TypeError) as error:
        raise SystemExit(f"Cannot probe Profile events ({type(error).__name__})") from None
