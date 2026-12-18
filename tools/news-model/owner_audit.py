"""Reproduce 421 family and trigger diagnostics alongside 422. No inference."""
from collections import defaultdict
import hashlib
import itertools
import json
from pathlib import Path
import re
import sys
import unicodedata

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from label_text import normalise, occurrences


def checksum(obj):
    packed = json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(',', ':')) + '\n'
    return hashlib.sha256(packed.encode()).hexdigest()


def families(inputs, data):
    """407 components on development texts. Check against the original source assignment."""
    roster = {s: {doc for doc, _, _ in trace['roster']} for s, (_, trace, _, _) in inputs.items()}
    text = {d: docs[d] for s, (docs, _, _, _) in inputs.items() for d in roster[s]}
    component = {d: {d} for d in text}

    def link(group):
        joined = set().union(*(component[d] for d in group))
        for d in joined:
            component[d] = joined

    for version in ('v4', 'v5'):
        for group in json.loads((data / 'labels' / version / 'neardup-groups.json').read_bytes()):
            link(text.keys() & set(group))
    signatures = {}
    pattern = r'(?<!\d)(\d{2,3})年(?:度)?([\u4e00-\u9fff]{1,8}?)字?第?\s*0*(\d{1,6})號'
    for doc, body in text.items():
        normalized = unicodedata.normalize('NFKC', body)
        refs = {(a, b, int(c)) for a, b, c in re.findall(pattern, normalized)}
        plain = ''.join(c for c in normalized if c.isalnum())
        signatures[doc] = plain, refs, {plain[i:i+8] for i in range(len(plain)-7)}
    for a, b in itertools.combinations(text, 2):
        x, ref, left = signatures[a]
        y, other, right = signatures[b]
        n = len(left & right)
        if x == y or ref & other or (n >= 18 and 100*n >= 18*min(len(left), len(right))):
            link((a, b))
    groups = {tuple(sorted(g)) for g in component.values()}
    weights = [[0, 0, 0] for _ in roster]
    result = {}
    for group in sorted(groups, key=lambda g: (-len(g), checksum(g))):
        sizes = [len(group_docs.intersection(group)) for group_docs in roster.values()]
        index = min(range(3), key=lambda i: (sum(n*w[i] for n, w in zip(sizes, weights)),
                                             sum(w[i] for w in weights), i))
        for weight, size in zip(weights, sizes):
            weight[index] += size
        for doc in group:
            result[doc] = (checksum(group), index+1)
    if checksum(result) != '61ac008b84f139366b41e79a4e851e96989e40ce5a327525a6e38727e1203007':
        raise ValueError('Family assignment differs from 407')
    return result


def located(body, sentence, trigger):
    """412 requires both an unambiguous sentence and an unambiguous cue inside it."""
    index = [i for i, c in enumerate(body) if not c.isspace()]
    normalized = normalise(''.join(body[i] for i in index))
    phrase = ''.join(normalise(sentence).split())
    trigger = ''.join(normalise(trigger).split())
    places = list(occurrences(normalized, phrase))
    cues = list(occurrences(phrase, trigger))
    if len(places) == len(cues) == 1:
        start = places[0][0]
        a, b = cues[0]
        return index[start+a], index[start+b-1]+1
    return None


def interval(table):
    import numpy as np
    values = np.array([table[k] for k in sorted(table)])
    rng = np.random.default_rng(421)
    samples = values[rng.integers(len(values), size=(10000, len(values)))].sum(axis=1)
    tp, fp, fn = samples.T
    f1 = 2*tp / np.maximum(1, 2*tp + fp + fn)
    return np.quantile(f1[1:] - f1[0], [.025, .975], axis=1).T.round(6).tolist()


def gate_gap(tp, fp, fn):
    """Fewest perfect changes of one kind to pass strict 0.95, or None if insufficient."""
    short = 19 * (fp + fn) - 2 * tp
    remove = max(0, short // 19 + 1)
    recover = max(0, short // 21 + 1)
    return dict(remove_fp=remove if remove <= fp else None, recover_fn=recover if recover <= fn else None)


def frontier(arms, gold, base, excluded, steps):
    """Bound add-only changes. Reference answers are used only for the bounds and counts."""
    from score_role_event import counts
    left = arms['hybrid'] - base - excluded
    right = arms['score.confirmed'] - base - excluded
    combined = left | right
    cached = arms['score'] - base - excluded
    if not combined <= cached:
        raise ValueError('Addition outside the raw floor')

    def partition(keys):
        return [len(keys & gold), len(keys - gold)]

    def perfect(keys):
        result = counts(gold, base | (gold & keys))
        return result | gate_gap(result['tp'], result['fp'], result['fn'])

    seven = {key for key in gold if key[2] in steps}
    return dict(hybrid_only=partition(left - right), common=partition(left & right),
                confirmed_only=partition(right - left), combined=counts(gold, base | combined),
                new_after_confirming_both=partition(arms['hybrid.confirmed'] - base - excluded - right),
                oracle_combined=perfect(combined), oracle_floor=perfect(cached), oracle_seven=perfect(seven))


def audit(inputs, rank_rows, choices, references, paired, data):
    import numpy as np
    from owner_hybrid import WORDS
    pins = {'dev': 'cd2cb78a2507e8c138bc6f8b717654af7fff7f4529057255e315f68aef39970f',
            'dev2': '8996c457ee574fac383af35efcbc9a13634b736386da8729505087bc50602c49'}
    fam = families(inputs, data.parents[3])
    inventory = data.parents[1] / 'coordinator-inventory.json'
    labels = {r['doc']: data / 'labels' / r['label'] for r in json.loads(inventory.read_bytes())}
    pooled = {}
    for split, (docs, trace, _, _) in inputs.items():
        roster = trace['roster']
        gold, raw, ignored = references[split]
        base = raw - (ignored - gold)
        original = choices[split]
        arms = original | {'combined': original['hybrid'] | original['score.confirmed']}
        print(split, 'frontier', json.dumps(frontier(arms, gold, base, ignored - gold, WORDS)))
        members = {(d, p): set(m) for d, p, m in roster}
        events = {d: json.loads(labels[d].read_bytes())['events'] for d in {doc for doc, _ in members}}
        spans = {(d, p, k): v for (d, p, _), row in zip(roster, rank_rows[split]['hits'], strict=True)
                 for k, v in row.items()}
        missed = []
        for doc, person, kind in sorted(gold - base):
            if kind not in WORDS:
                continue
            for e in events[doc]:
                if (e['certainty'] != 'Stated' or e['type'] != kind or e.get('prior') or e.get('undetermined')
                        or members[doc, person].isdisjoint(e['persons'] + e['orgs'])):
                    continue
                loc = located(docs[doc], e['sentence'], e.get('trigger') or '')
                if loc:
                    missed.append(((doc, person, kind), loc))
        if checksum(sorted(missed)) != pins[split]:
            raise ValueError('Missed locations changed')
        table = {fam[d][0]: np.zeros((1 + len(arms), 3), dtype=np.int64) for d, _ in members}
        print(split, 'families', len(table), 'located missed current records', len(missed))
        hybrid_added = arms['hybrid'] - base - (ignored - gold)
        exact = {key for key, (a, b) in missed if key in spans and
                 spans[key]['hybrid'][0] <= a < b <= spans[key]['hybrid'][1]}
        strata = (hybrid_added & gold & exact, (hybrid_added & gold) - exact, hybrid_added - gold)
        for i, (name, selected) in enumerate({'base': set(), **arms}.items()):
            predicted = base | (selected - (ignored - gold))
            for j, keys in enumerate((gold & predicted, predicted - gold, gold - predicted)):
                for key in keys:
                    table[fam[key[0]][0]][i, j] += 1
            if i and name != 'combined':
                added = predicted - base
                method = name.split('.')[0]
                found = [key for key, (a, b) in missed if key in spans and
                         ('.' not in name or key in paired[split][method]) and
                         spans[key][method][0] <= a < b <= spans[key][method][1]]
                folds = [[sum(fam[key[0]][1] == f for key in keys) for keys in (added & gold, added - gold)]
                         for f in (1, 2, 3)]
                print(split, name, 'selected/recovered records', len(found), sum(k in added for k in found),
                      'added TP/FP by fold', folds)
                if name in ('hybrid', 'hybrid.confirmed', 'score.confirmed'):
                    print(split, name, '421 hybrid exact/other/unlisted retained',
                          [len(added & group) for group in strata])
        if pooled.keys() & table.keys():
            raise ValueError('Unexpected cross-split family')
        pooled.update(table)
        print(split, 'delta vs baseline', dict(zip(arms, interval(table), strict=True)))
    print('pooled delta vs baseline', dict(zip(arms, interval(pooled), strict=True)))
    labels = ['base', *arms]
    for label, (tp, fp, fn) in zip(labels, np.array(list(pooled.values())).sum(axis=0), strict=True):
        print('all families', label, tp, fp, fn, 2*tp / (2*tp + fp + fn))
    for before, after in [('dense', 'hybrid'), ('hybrid', 'score.confirmed'), ('score', 'score.confirmed'),
                          ('score.confirmed', 'combined')]:
        pair = {k: v[[labels.index(before), labels.index(after)]] for k, v in pooled.items()}
        print('pooled', after, 'minus', before, interval(pair))
