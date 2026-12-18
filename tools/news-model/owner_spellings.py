"""WI-07: change only the spellings of unambiguous mentions and reread a sentence locally."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
import os
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import owner_local as local
from owner_context import hybrid, payload, read_pairs, MODELS

JOB43 = '8b88656042d194a305a4fa2f33356ddf7be9830ddb16b6f0e9ab843d988bff94'
LOCAL = 'cbd0bd930829f2faf6860a74763e8c39438af7d13c1f78a057c8a7d28a965f39'
PREFIXES = '甲乙丙丁戊己庚辛壬癸子丑寅卯辰巳午未申酉戌亥'


def unique(body, form):
    x = body.find(form)
    if form and x >= 0 and body.find(form, x + 1) < 0:
        return x, x + len(form)
    return None


def spellings(body, spans):
    """The original and two rotations of synthetic forms, aligned by position."""
    if not 2 <= len(spans) <= len(PREFIXES):
        return []
    if any(not 0 <= a < b <= len(body) or b - a < 2 or unique(body, body[a:b]) != (a, b)
           for a, b in spans) or any(y > u for (_, y), (u, _) in zip(spans, spans[1:])):
        return []
    prefixes = [c for c in PREFIXES if c + '某' not in body]
    if len(prefixes) < len(spans):
        return []
    results = [body]
    for shift in (0, 1):
        text = body
        for i, (a, b) in enumerate(spans):
            name = prefixes[(i + shift) % len(spans)] + '某' * (b - a - 1)
            text = text[:a] + name + text[b:]
        if any(unique(text, text[a:b]) != (a, b) for a, b in spans):
            return []
        results.append(text)
    return results


def prepare_dev(docs, trace, ask):
    spans = defaultdict(lambda: defaultdict(set))
    support = {}
    for i, ((doc, _, _), line) in enumerate(zip(trace['roster'], trace['lines'], strict=True)):
        forms, sentences, support[i] = local.facts(docs[doc], line)
        for a, b in sentences:
            for x, y in forms:
                if a <= x and y <= b:
                    spans[doc, a, b][i].add((x-a, y-a))
    plan = []
    for (doc, a, b), members in sorted(spans.items()):
        if len(members) < 2:
            continue
        body = docs[doc][a:b]
        selected = []
        for i, places in members.items():
            if len(places) != 1:
                continue
            x, y = next(iter(places))
            if y-x < 2 or unique(body, body[x:y]) != (x, y):
                continue
            if any(x < v and u < y for j, others in members.items() if j != i for u, v in others):
                continue
            selected.append((x, y, i))
        selected.sort()
        variants = spellings(body, [(x, y) for x, y, _ in selected])
        if variants:
            plan.append(((a, b), [(i, [ask(text[x:y], text) for text in variants]) for x, y, i in selected]))
    return plan, support


def agreed_mentions(body, rows):
    by_form = defaultdict(set)
    for row in rows:
        by_form[row['mention']].add(frozenset(row['labels']))
    return [(unique(body, form), next(iter(labels))) for form, labels in by_form.items()
            if form and len(labels) == 1]


def training_controls(root, known, ask):
    """Replay 431's unique contrast, restricting each spelling to two or more characters."""
    from build_job import base_rows, check_added, dump
    train = root.parent
    folder = train / 'data-r11'
    with (folder / 'ev-train.jsonl').open(encoding='utf8') as f:
        base = base_rows(f, known)
    if {r['doc'] for r in base} - set(json.loads((folder / 'split.json').read_bytes())['train']):
        raise ValueError('Unexpected base document')
    added = []
    for letter in 'abc':
        with (train / f'data-synth/train-{letter}.jsonl').open(encoding='utf8') as f:
            added.extend(check_added(json.loads(row), known) for row in f)
    h = hashlib.sha256()
    for row in base + added * 4:
        h.update(dump(row).encode('utf8'))
    if h.hexdigest() != JOB43:
        raise ValueError('Wrong training stream')
    groups = defaultdict(list)
    for r in base:
        groups[r['doc'], r['sentence']].append(r)
    tests = []
    for group, ((_, body), rows) in enumerate(groups.items()):
        if not any('prior' in r['labels'] for r in rows):
            continue
        present = agreed_mentions(body, rows)
        for first, yes in present:
            if not first or 'prior' not in yes:
                continue
            for second, no in present:
                shared = sorted(yes & no & hybrid.WORDS.keys())
                if not second or 'prior' in no or not shared:
                    continue
                variants = spellings(body, sorted([first, second]))
                if variants:
                    tests.append((group, shared, [[ask(t[a:b], t) for t in variants] for a, b in (first, second)]))
    return tests


def prepare(root):
    config = root / 'aml43-pair/ev/config.json'
    if hybrid.digest(config) != MODELS['ev/config.json']:
        raise ValueError('Wrong event labels')
    labels = sorted(json.loads(config.read_bytes())['id2label'].values())
    requests = {}
    def ask(mention, text):
        return requests.setdefault((mention, text), len(requests))
    controls = training_controls(root, set(labels), ask)
    inputs = {s: hybrid.load_split(root, s) for s in ('dev', 'dev2')}
    plans = {s: prepare_dev(docs, tr, ask) for s, (docs, tr, _, _) in inputs.items()}
    queries = [(m, t, k) for m, t in requests for k in labels]
    return inputs, labels, queries, controls, plans


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('file', type=Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--dll', type=Path)
    mode.add_argument('--verify')
    args = parser.parse_args()
    if args.file.resolve().is_relative_to(Path(__file__).resolve().parents[2]):
        raise ValueError('Keep data outside Git')
    root = Path(os.environ['AML_TRAIN']) / 'measurements'
    inputs, labels, queries, controls, plans = prepare(root)
    signature = hashlib.sha256(payload(queries)).hexdigest()
    print('questions', len(queries)//len(labels), 'controls', len(controls),
          'sentences', [len(p) for p, _ in plans.values()], flush=True)
    if args.dll:
        answers = read_pairs(root / 'aml43-pair', args.dll, queries)
        with args.file.open('x', encoding='ascii', newline='\n') as f:
            json.dump(dict(signature=signature, bits=''.join(answers)), f)
        print('frozen', hybrid.digest(args.file))
        return
    if hybrid.digest(args.file) != args.verify:
        raise ValueError('Wrong ledger')
    ledger = json.loads(args.file.read_bytes())
    bits = ledger['bits']
    if ledger['signature'] != signature or len(bits) != len(queries) or set(bits) - {'0', '1', '-'}:
        raise ValueError('Mismatched inputs')
    answers = [dict(zip(labels, bits[i:i+len(labels)], strict=True)) for i in range(0, len(bits), len(labels))]
    evaluate(root, inputs, controls, plans, answers)


def controls_report(controls, answers):
    # Training controls describe the retained head's behavior on seen rows only.
    totals = Counter()
    per_group = defaultdict(Counter)
    for group, common, (yes, no) in controls:
        flags = []
        for a, b in zip(yes, no, strict=True):
            bits = [(answers[a][k], answers[b][k]) for k in ['prior', *common]]
            flags.append(None if any('-' in pair for pair in bits) else
                         (bits[0] == ('1', '0'), all(pair == ('1', '1') for pair in bits[1:])))
        counts = per_group[group]
        counts['pairs'] += 1
        if None in flags:
            counts['skipped'] += 1
            continue
        counts['original_marker'] += flags[0][0]
        counts['original_shared'] += flags[0][1]
        counts['original_both'] += all(flags[0])
        counts['rotated_marker'] += all(flag[0] for flag in flags[1:])
        counts['rotated_shared'] += all(flag[1] for flag in flags[1:])
        counts['all_exact'] += all(all(flag) for flag in flags)
    for counts in per_group.values():
        totals.update(counts)
    print('training', dict(totals), 'groups (pairs, original exact, always exact)',
          sorted([c['pairs'], c['original_both'], c['all_exact']] for c in per_group.values()))


def challenge(roster, plan, support, answers, raw, guarded):
    """Fix decisions and sentence comparisons before opening development references."""
    counts = Counter()
    original, stable, rotated = set(), set(), set()
    retained = raw & guarded
    changes = defaultdict(set)
    peer = defaultdict(set)
    for span, group in plan:
        for i, indexes in group:
            rows = [answers[index] for index in indexes]
            counts['questions'] += 1
            if any('-' in row.values() for row in rows):
                counts['skipped'] += 1
                continue
            counts['changed_query'] += rows[0] != rows[1] or rows[1] != rows[2]
            counts['rotation_changed_query'] += rows[1] != rows[2]
            for k in rows[0]:
                key = (*roster[i][:2], k)
                bits = ''.join(row[k] for row in rows)
                if bits != '000':
                    counts[bits] += 1
                if bits[0] == '1':
                    original.add(key)
                if bits == '111':
                    stable.add(key)
                if bits[1:] == '11':
                    rotated.add(key)
                if bits == '100':
                    changes[i, k].add(span)
                    if any(i != j and all(answers[t][k] == '1' for t in js) for j, js in group):
                        peer[i, k].add(span)

    def remove(challenged):
        drop = set()
        for (i, k), spans in challenged.items():
            key = (*roster[i][:2], k)
            floor = support[i].get(k)
            if key in retained and key not in rotated and floor and floor <= spans:
                drop.add(key)
        return drop

    def add(keys):
        seen = defaultdict(set)
        for d, p, k in guarded | keys:
            seen[d, p, k.split('-')[0]].add(k)
        return guarded | {(d, p, k) for d, p, k in keys if len(seen[d, p, k.split('-')[0]]) == 1}

    return counts, dict(guarded=guarded, original=add(original), stable=add(stable),
                        rotated=add(rotated), withdraw=guarded - remove(changes),
                        peer=guarded - remove(peer), both=add(stable) - remove(peer))


def opportunities(roster, plan, answers, only, expected, base):
    """Count reach even if a positive would have conflicted with a different certainty."""
    tested, any_yes, changed = defaultdict(set), set(), set()
    for span, group in plan:
        for i, indexes in group:
            rows = [answers[j] for j in indexes]
            if any('-' in row.values() for row in rows):
                continue
            for k in rows[0]:
                key = (*roster[i][:2], k)
                tested[key].add(span)
                values = {r[k] for r in rows}
                if '1' in values:
                    any_yes.add(key)
                if len(values) > 1:
                    changed.add(key)

    def tally(keys):
        return [len(keys), len(keys & tested.keys()), len(keys & any_yes), len(keys & changed)]
    prior = only.keys() - base
    covered = sum(any(a <= x and y <= b for a, b in tested.get(k, ()) for x, y in only[k] - {None})
                  for k in prior)
    return tally(expected - base), tally(base - expected), tally(prior), covered


def frozen_base(root, inputs):
    previous = root / 'wi07-426/local.json'
    if hybrid.digest(previous) != LOCAL:
        raise ValueError('Wrong local ledger')
    ledger = json.loads(previous.read_bytes())
    return local.predictions(root, inputs, ledger['plan'], ledger['answers'])


def evaluate(root, inputs, controls, plans, answers):
    ranks, baseline = frozen_base(root, inputs)
    choices = {}
    for s, (_, tr, _, _) in inputs.items():
        stats, choices[s] = challenge(tr['roster'], *plans[s], answers,
                                      baseline[s]['product'], baseline[s]['guarded'])
        print(s, 'spellings', dict(sorted(stats.items())))
    controls_report(controls, answers)

    def reach(s, tr, only, expected, base):
        print(s, 'reach FN, FP, prior FN, prior covered',
              opportunities(tr['roster'], plans[s][0], answers, only, expected, base))
    score_changes(inputs, ranks, baseline, choices, reach)


def score_changes(inputs, ranks, baseline, choices, reach, reference='guarded', fold_methods=()):
    import numpy as np
    from owner_audit import families, interval
    from owner_prior import checked_locations
    from score_role_event import dev_reference, profile_keys, counts
    hybrid.evaluate(inputs, ranks)
    data = Path(os.environ['AML_DATA'])
    fam = families(inputs, data.parents[3])
    pooled = {}
    for s, (docs, tr, dump, _) in inputs.items():
        documents, (gold, _, _, parties, unknown) = dev_reference(s)
        _, expected, raw, ignored = profile_keys(dump, gold, parties, documents, unknown)
        if raw != baseline[s]['product']:
            raise ValueError('Product changed')
        only, _ = checked_locations(s, data, docs, tr['roster'], expected)
        arms = {k: v - (ignored - expected) for k, v in choices[s].items()}
        if next(iter(arms)) != reference:
            raise ValueError('Paired baseline must be first')
        base = arms[reference]
        reach(s, tr, only, expected, base)
        table = {fam[d][0]: np.zeros((len(arms), 3), dtype=np.int64) for d, _, _ in tr['roster']}
        if table.keys() & pooled.keys():
            raise ValueError('Overlapping families')
        for i, (method, pred) in enumerate(arms.items()):
            for j, keys in enumerate((pred & expected, pred - expected, expected - pred)):
                for doc, _, _ in keys:
                    table[fam[doc][0]][i, j] += 1
            add, drop = pred - base, base - pred
            print(s, 'probe', method, counts(expected, pred), 'correct/false added, lost/saved',
                  len(add & expected), len(add - expected), len(drop & expected), len(drop - expected),
                  'prior-only added/lost', len(add & only.keys()), len(drop & only.keys()),
                  'families changed', len({fam[d][0] for d, _, _ in add | drop}))
            if method in fold_methods:
                changes = (add & expected, add - expected, drop & expected, drop - expected)
                print(s, method, 'by fold, correct/false added, lost/saved',
                      [[sum(fam[d][1] == fold for d, _, _ in keys) for keys in changes] for fold in (1, 2, 3)])
        pooled.update(table)
    for method, (t, f, n) in zip(arms, np.array(list(pooled.values())).sum(axis=0), strict=True):
        print('all', method, t, f, n, 2*t/(2*t+f+n))
    print('paired vs', reference, dict(zip(list(arms)[1:], interval(pooled), strict=True)))


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Spelling audit failed ({type(exc).__name__})') from None
