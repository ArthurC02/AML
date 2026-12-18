"""WI-07 prior-case controls for the frozen local contrast. No training or inference."""
from collections import Counter, defaultdict
import json


PINS = {
    'dev': '342f345e9e2306b2076cb99a11b730b5a1978dee474884a1174138cc97bf0d21',
    'dev2': '25e131b8abfddd15e7965024491b56c2f39c4c894d0485f47dbe8addd1afb723',
}


def marker_controls(body, forms, support, emitted, trigger):
    """Controls that would drop the marker. Never drop on absent support or a table."""
    spans = support.get('prior', set())
    if not spans or None in spans:
        return set()
    named = any(a <= x and y <= b for a, b in spans for x, y in forms)
    cue = any(m.lastgroup == 'prior' for a, b in spans for m in trigger.finditer(body, a, b))
    joint = any(k != 'prior' and spans & support.get(k, set()) for k in emitted)
    return {method for method, keep in [('named', named), ('cue', cue), ('joint', joint),
                                        ('named_or_cue', named or cue)] if not keep}


def freeze(docs, trace, pred, facts, trigger):
    by_person = defaultdict(set)
    for d, p, k in pred:
        by_person[d, p].add(k)
    drops = {k: set() for k in ('named', 'cue', 'joint', 'named_or_cue')}
    own, asked = {}, {}
    any_floor = defaultdict(set)
    for (d, p, _), line in zip(trace['roster'], trace['lines'], strict=True):
        body = docs[d]
        asked[d, p] = set()
        forms, _, support = facts(body, line, asked=asked[d, p])
        own[d, p] = support
        for k, spans in support.items():
            any_floor[d, k].update(spans)
        if 'prior' in by_person[d, p]:
            for method in marker_controls(body, forms, support, by_person[d, p], trigger):
                drops[method].add((d, p, 'prior'))
    return drops, own, asked, any_floor


def prior_locations(data, docs, roster):
    from owner_audit import located
    from label_text import event_label
    inventory = json.loads((data.parents[1] / 'coordinator-inventory.json').read_bytes())
    paths = {r['doc']: data / 'labels' / r['label'] for r in inventory}
    events = {d: json.loads(paths[d].read_bytes())['events'] for d in {d for d, _, _ in roster}}
    current, prior = set(), defaultdict(set)
    for d, p, members in roster:
        for e in events[d]:
            if e.get('undetermined') or set(members).isdisjoint(e['persons'] + e['orgs']):
                continue
            key = d, p, event_label(e)
            if e.get('prior'):
                prior[key].add(located(docs[d], e['sentence'], e.get('trigger') or ''))
            else:
                current.add(key)
    return {k: v for k, v in prior.items() if k not in current}, current, set(prior)


def checked_locations(split, data, docs, roster, expected):
    from owner_audit import checksum
    only, current, prior = prior_locations(data, docs, roster)
    markers = {(d, p, 'prior') for d, p, _ in prior}
    if current | prior | markers != expected:
        raise ValueError('Prior partition mismatch')
    pin = checksum([[k, None in v, sorted(v - {None})] for k, v in sorted(only.items())])
    if pin != PINS[split]:
        raise ValueError('Prior-only locations changed')
    return only, markers


def report(split, data, docs, roster, frozen, expected, pred, families):
    from score_role_event import counts
    drops, own, asked, any_floor = frozen
    only, markers = checked_locations(split, data, docs, roster, expected)
    missing = set(only) - pred
    concentration = Counter(families[d][0] for d, _, _ in missing)
    summary = Counter()
    for d, p, k in missing:
        places = only[d, p, k] - {None}
        def covers(spans):
            return any(a <= x and y <= b for a, b in spans for x, y in places)
        summary['marker_present'] += (d, p, 'prior') in pred
        summary['own_floor'] += bool(own[d, p].get(k))
        summary['any_floor'] += bool(any_floor[d, k])
        summary['located'] += bool(places)
        summary['own_asked_here'] += covers(asked[d, p])
        summary['any_floor_here'] += covers(any_floor[d, k] - {None})
    flags = {k for k in pred if k[2] == 'prior'}
    print(split, 'guarded marker', counts(markers, flags), 'prior-only typed', len(only),
          'misses', len(missing), 'families', len(concentration),
          'without largest', len(missing) - max(concentration.values(), default=0), dict(sorted(summary.items())))
    for method, drop in drops.items():
        removed = drop & pred
        changes = defaultdict(lambda: [0, 0])
        for key in removed:
            changes[families[key[0]][0]][int(key not in expected)] += 1
        print(split, 'marker', method, 'lost', len(removed & expected), 'saved', len(removed - expected),
              'full', counts(expected, pred - removed), 'lost/saved per family', sorted(changes.values()))
    return only
