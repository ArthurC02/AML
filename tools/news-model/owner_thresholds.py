"""Reference-dependent upper bounds for seven cached sentence scores. Counts only."""
from collections import Counter, defaultdict

from owner_hybrid import WORDS


def freeze(docs, trace, guarded, facts):
    """One score per person, type and exact sentence. Never substitute a peer's score."""
    scored = defaultdict(dict)
    peers = defaultdict(dict)
    for (d, p, _), line in zip(trace['roster'], trace['lines'], strict=True):
        rows = []
        facts(docs[d], line, score_rows=rows)
        for span, q in rows:
            if q['scores'].keys() != WORDS.keys():
                raise ValueError('Unexpected score inventory')
            for k, value in q['scores'].items():
                if not 0 <= value <= 1 or (value >= .40) != (k in q['labels']):
                    raise ValueError('Inconsistent sentence floor')
                entry = scored[d, p, k]
                entry[span] = max(entry.get(span, 0), value)
                peers[d, k, span][p] = entry[span]
    # Never introduce a new stated label against an existing alternative certainty.
    blocked = {(d, p, k.split('-')[0]) for d, p, k in guarded if '-' in k}
    groups = defaultdict(lambda: defaultdict(set))
    for key, values in scored.items():
        d, p, k = key
        if key not in guarded and key in blocked:
            continue
        stratum = k, (d, p, 'prior') in guarded, key in guarded
        groups[stratum][max(values.values())].add(key)
    return scored, peers, groups


def ceiling(expected, fixed, groups):
    """Maximize F1 exactly over one descending score prefix per disjoint group."""
    if not expected:
        raise ValueError('Empty reference')
    # At ratio n/d, maximize d*2TP - n*(|expected|+|predicted|).
    # The fixed part cancels when choosing each prefix. Equal scores cannot split.
    n, d = 0, 1
    while True:
        chosen = set(fixed)
        for tiers in groups.values():
            best, end, size, tp = 0, 0, 0, 0
            levels = sorted(tiers, reverse=True)
            for i, value in enumerate(levels, 1):
                keys = tiers[value]
                size += len(keys)
                tp += len(keys & expected)
                gain = 2 * d * tp - n * size
                if gain > best:
                    best, end = gain, i
            for value in levels[:end]:
                chosen.update(tiers[value])
        num, den = 2 * len(chosen & expected), len(expected) + len(chosen)
        if num * d == n * den:
            return chosen
        if num * d < n * den:
            raise ValueError('Non-monotone bound')
        n, d = num, den


def bucket(value):
    if value is None:
        return 'absent'
    return next(str(cut) for cut in (.40, .30, .20, .10, .01, .001, 0) if value >= cut)


def evidence(scored, peers, missing):
    maxima, aligned, comparison = Counter(), Counter(), Counter()
    for key, locations in missing.items():
        d, p, _ = key
        values = scored.get(key, {})
        maxima[bucket(max(values.values(), default=None))] += 1
        covering = [span for span in values
                    if any(span[0] <= a and b <= span[1] for a, b in locations - {None})]
        if not covering:
            aligned['absent'] += 1
            continue
        span = min(covering, key=lambda t: (-values[t], t))
        value = values[span]
        aligned[bucket(value)] += 1
        other = max((v for who, v in peers[d, key[2], span].items() if who != p), default=None)
        comparison['alone' if other is None else 'higher' if value > other else
                   'lower' if value < other else 'tie'] += 1
    return [dict(sorted(c.items())) for c in (maxima, aligned, comparison)]


def report(split, frozen, expected, pred, ignored, only, families):
    from score_role_event import counts
    scored, peers, groups = frozen
    missed = {k: v for k, v in only.items() if k not in pred and k[2] in WORDS}
    print(split, 'prior bins: max, covering, vs best peer', *evidence(scored, peers, missed))
    # Reference joins affect scoring only. Remove unresolved-only keys from every tier.
    skip = ignored - expected
    eligible = {s: {v: keys - skip for v, keys in tiers.items()} for s, tiers in groups.items()}
    for marker in (False, True):
        for cut in (.30, .20, .10):
            add = {key for (_, flag, emitted), tiers in eligible.items() if not emitted and (not marker or flag)
                   for v, keys in tiers.items() if cut <= v < .40 for key in keys}
            print(split, 'lower', 'marked' if marker else 'all', cut,
                  'correct, false, prior-only', len(add & expected), len(add - expected),
                  len(add & only.keys()), counts(expected, pred | add))
    fixed = pred - scored.keys()
    outside = {families[d][0] for d, _, _ in only.keys() - pred}
    for depth in (1, 2, 3):
        merged = defaultdict(lambda: defaultdict(set))
        for group, tiers in eligible.items():
            for score, keys in tiers.items():
                merged[group[:depth]][score].update(keys)
        bound = ceiling(expected, fixed, merged)
        extra = (bound - pred) & only.keys()
        print(split, 'oracle', depth, counts(expected, bound), 'prior recovered/lost',
              len(extra), len((pred - bound) & only.keys()),
              'families recovering prior', len({families[d][0] for d, _, _ in extra}))
    if outside:
        # A sensitivity analysis, never held-out validation. Recompute the bound on this subset.
        def keep(keys):
            return {key for key in keys if families[key[0]][0] not in outside}
        reduced = {s: {v: keep(keys) for v, keys in tiers.items()} for s, tiers in eligible.items()}
        reduced_expected = keep(expected)
        if reduced_expected:
            best = ceiling(reduced_expected, keep(fixed), reduced)
            print(split, 'excluding', len(outside), 'prior-miss families',
                  'guarded', counts(reduced_expected, keep(pred)), 'oracle 3', counts(reduced_expected, best))
