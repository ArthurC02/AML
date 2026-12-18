"""Unchanged text with all, none or one occurrence of the query marked. Dev only."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import owner_local as local
from owner_context import hybrid, payload, read_pairs, MODELS
from owner_spellings import frozen_base, score_changes


def repeated(body, members):
    for i, places in sorted(members.items()):
        if len(places) < 2:
            continue
        for name in sorted({body[x:y] for x, y in places}):
            if len(name) < 2:
                continue
            hits = [(a, a + len(name)) for a in range(len(body)) if body.startswith(name, a)]
            if len(hits) < 2 or not set(hits) <= places:
                continue
            if any(y > u for (_, y), (u, _) in zip(hits, hits[1:])):
                continue
            if any(x < v and u < y for x, y in hits for j, peers in members.items() if j != i for u, v in peers):
                continue
            yield i, name


def prepare(inputs):
    requests, plans = {}, {}
    for s, (docs, tr, _, _) in inputs.items():
        spans = defaultdict(lambda: defaultdict(set))
        support = {}
        for i, ((d, _, _), line) in enumerate(zip(tr['roster'], tr['lines'], strict=True)):
            forms, sentences, support[i] = local.facts(docs[d], line)
            for a, b in sentences:
                for x, y in forms:
                    if a <= x and y <= b:
                        spans[d, a, b][i].add((x-a, y-a))
        plan = []
        for (d, a, b), members in sorted(spans.items()):
            body = docs[d][a:b]
            for i, name in repeated(body, members):
                j = requests.setdefault((name, body), len(requests))
                plan.append((i, (a, b), j))
        plans[s] = plan, support
    return requests, plans


def validate(queries, labels, rows):
    if len(rows) != len(queries):
        raise ValueError('Incomplete answers')
    for (name, text), row in zip(queries, rows, strict=True):
        if row == '-':
            continue
        parts = row.split(' ')
        if len(parts) != text.count(name) + 2 or any(len(v) != len(labels) or set(v) - {'0', '1'} for v in parts):
            raise ValueError('Wrong number of markers or labels')


def infer(models, dll, queries, labels):
    if any(hybrid.digest(models / f) != h for f, h in MODELS.items()):
        raise ValueError('Wrong event model')
    proc = subprocess.run(['dotnet', str(dll), str(models), 'eventoccurrences'], input=payload(queries),
                          capture_output=True, check=True, timeout=1200)
    rows = proc.stdout.decode('ascii').splitlines()
    validate(queries, labels, rows)
    print('checking ordinary answers', len(rows), flush=True)
    original = read_pairs(models, dll, [(n, t, k) for n, t in queries for k in labels])
    for i, row in enumerate(rows):
        reference = ''.join(original[i*len(labels):(i+1)*len(labels)])
        if (row.split(' ')[0] if row != '-' else '-' * len(labels)) != reference:
            raise ValueError('Ordinary reading changed')
    return rows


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
    models = root / 'aml43-pair'
    config = models / 'ev/config.json'
    if hybrid.digest(config) != MODELS['ev/config.json']:
        raise ValueError('Wrong label order')
    names = json.loads(config.read_bytes())['id2label']
    labels = [names[str(i)] for i in range(len(names))]
    inputs = {s: hybrid.load_split(root, s) for s in ('dev', 'dev2')}
    queries, plans = prepare(inputs)
    signature = hashlib.sha256(payload(queries)).hexdigest()
    print('distinct questions', len(queries), 'per split', [len(p) for p, _ in plans.values()], flush=True)
    if args.dll:
        rows = infer(models, args.dll, queries, labels)
        with args.file.open('x', encoding='ascii', newline='\n') as f:
            json.dump(dict(signature=signature, rows=rows), f)
        print('frozen', hybrid.digest(args.file))
        return
    if hybrid.digest(args.file) != args.verify:
        raise ValueError('Wrong ledger')
    ledger = json.loads(args.file.read_bytes())
    if ledger['signature'] != signature:
        raise ValueError('Request signature changed')
    validate(queries, labels, ledger['rows'])
    evaluate(root, inputs, plans, labels, ledger['rows'])


def comparisons(roster, plan, support, labels, rows, raw, guarded):
    spans = defaultdict(set)
    rejected = defaultdict(set)
    unavailable = defaultdict(set)
    unchallenged = defaultdict(set)
    individual_spans = defaultdict(set)
    confirmed = set()
    original, none, single, selective = set(), set(), set(), set()
    stats = Counter()
    for i, span, j in plan:
        row = rows[j]
        if row == '-':
            unavailable[i].add(span)
            stats['skip'] += 1
            continue
        all_marked, unmarked, *singles = row.split(' ')
        stats['tested'] += 1
        stats['positions'] += len(singles)
        stats['different_positions'] += len(set(singles)) > 1
        for col, k in enumerate(labels):
            key = (*roster[i][:2], k)
            spans[key].add(span)
            hits = sum(v[col] == '1' for v in singles)
            if all_marked[col] == '1':
                original.add(key)
            if all_marked[col] == '1' and not hits and unmarked[col] == '0':
                rejected[i, k].add(span)
            else:
                unchallenged[i, k].add(span)
            if unmarked[col] == '1':
                none.add(key)
            if hits:
                single.add(key)
                individual_spans[key].add(span)
                if all_marked[col] == '1':
                    confirmed.add(key)
                if hits == 1 and unmarked[col] == '0':
                    selective.add(key)
            stats['variable_labels'] += 0 < hits < len(singles)

    # Do not override certainty. Do not withdraw on a table, skipped support,
    # a competing positive single, or evidence from an untested question.
    def add(keys):
        seen = defaultdict(set)
        for doc, p, k in guarded | keys:
            seen[doc, p, k.split('-')[0]].add(k)
        return guarded | {(d, p, k) for d, p, k in keys if len(seen[d, p, k.split('-')[0]]) == 1}

    drop = set()
    for (i, k), negative in rejected.items():
        key = (*roster[i][:2], k)
        floor = support[i].get(k)
        challenged = negative - unavailable[i] - unchallenged[i, k]
        if key in raw and key in guarded and key not in single and floor and floor <= challenged:
            drop.add(key)
    arms = dict(guarded=guarded, original=add(original), unmarked=add(none),
                single=add(single), selective=add(selective), withdraw=guarded-drop,
                both=add(selective)-drop, confirmed=add(confirmed)-drop)
    return arms, stats, (spans, original, none, single, selective, individual_spans)


def evaluate(root, inputs, plans, labels, rows):
    ranks, baseline = frozen_base(root, inputs)
    choices, probes = {}, {}
    for s, (_, tr, _, _) in inputs.items():
        choices[s], stats, probes[s] = comparisons(tr['roster'], *plans[s], labels, rows,
                                                   baseline[s]['product'], baseline[s]['guarded'])
        print(s, 'markers', dict(sorted(stats.items())))

    def reach(s, tr, only, expected, base):
        spans, original, none, single, selective, individual_spans = probes[s]
        def tally(keys):
            return [len(keys), len(keys & spans.keys()), len(keys & original), len(keys & none),
                    len(keys & single), len(keys & selective)]
        prior = only.keys() - base
        def covered(index):
            return sum(any(a <= x and y <= b for a, b in index.get(key, ()) for x, y in only[key] - {None})
                       for key in prior)
        print(s, 'reach FN, FP, prior FN, prior covered',
              tally(expected - base), tally(base - expected), tally(prior), covered(spans), 'prior single covering trigger', covered(individual_spans))
    score_changes(inputs, ranks, baseline, choices, reach)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Occurrence audit failed ({type(exc).__name__})') from None
