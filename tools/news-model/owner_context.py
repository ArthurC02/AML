"""WI-07. Replay a second, named sentence with the frozen event head. Counts only."""
import argparse
from collections import defaultdict
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import owner_hybrid as hybrid

RANKS = '9f5822b9dac4421a50234814e8b721b3d612133d9bdb4fcce49b5268b10ac509'
MODELS = {
    'ev/model.onnx': '2a21be0c03a3db7a4b7e0cb9953299b369817a1630d997bad2bcd4697c5bd422',
    'ev/config.json': 'd3a7a339d28a27734b89f43b2ec4c9b90b89d2eb4c175a43612de2b0d2c6fed5',
    'ner/vocab.txt': '45bbac6b341c319adc98a532532882e91a9cefc0329aa57bac9ae761c27b291c',
}
ARMS = ('hybrid', 'score')


def mentions(text, line):
    pos = {0: 0}
    units = 0
    for i, ch in enumerate(text):
        units += 1 + (ord(ch) > 65535)
        pos[units] = i + 1
    forms = {(pos[a], pos[a + f['len']]) for e in line['e'] for f in e['forms'] for a in f['a']}
    return forms, [(pos[a], pos[b]) for a, b in line['s']]


def unique_sentences(text, name, unique, sentences):
    # All occurrences must be clear of peer forms, even inside a longer spelling.
    named = []
    for u, v in sentences:
        offsets = [(x, x + len(name)) for x in range(u, v) if text.startswith(name, x, v)]
        if offsets and all(span in unique for span in offsets):
            named.append((u, v))
    return named


def nearest(act, named):
    """Nearest non-overlapping sentence, measured in code points. Earlier wins a tie."""
    a, b = act
    return min(((u, v) for u, v in named if v <= a or u >= b),
               key=lambda s: (max(a - s[1], s[0] - b), s), default=None)


def prepare(inputs, ledger):
    # Each row is aligned to the frozen Profile roster, including those with no question.
    requests = {}
    plan = {}
    for split, (docs, trace, _, pins) in inputs.items():
        if ledger[split]['inputs'] != pins:
            raise ValueError('Mismatched retrieval inputs')
        profiles = []
        occupied = defaultdict(list)
        for (doc, person, _), line in zip(trace['roster'], trace['lines'], strict=True):
            text = docs[doc]
            name, scores = hybrid.questions(text, line)
            forms, sentences = mentions(text, line)
            occupied[doc].extend((a, b, person) for a, b in forms)
            profiles.append((doc, person, name, forms, sentences, scores))
        plan[split] = []
        for (doc, person, name, forms, sentences, scores), hits in zip(profiles, ledger[split]['hits'], strict=True):
            text = docs[doc]
            unique = [(x, y) for x, y in forms if text[x:y] == name and not any(
                other != person and u < y and x < v for u, v, other in occupied[doc])]
            named = unique_sentences(text, name, set(unique), sentences) if unique else []
            row = {}
            for kind, answers in hits.items():
                row[kind] = {}
                for arm in ARMS:
                    a, b, score = answers[arm]
                    if scores[a, b][kind] != score:
                        raise ValueError('Mismatched question')
                    act = text[a:b]
                    evidence = nearest((a, b), named) if name not in act else None
                    if evidence is None:
                        continue
                    u, v = evidence
                    context = text[u:v]
                    first, second = (context, act) if u < a else (act, context)
                    parts = (act, context, first + '\n' + second, second + '\n' + first)
                    row[kind][arm] = [requests.setdefault((name, part, kind), len(requests)) for part in parts]
            plan[split].append(row)
    return requests, plan


def payload(requests):
    return ''.join(json.dumps(r, ensure_ascii=True) + '\n' for r in requests).encode('ascii')


def read_pairs(models, dll, requests):
    if any(hybrid.digest(models / f) != h for f, h in MODELS.items()):
        raise ValueError('Wrong event model')
    proc = subprocess.run(['dotnet', str(dll), str(models), 'eventpairs'], input=payload(requests),
                          capture_output=True, check=True, timeout=1200)
    answers = proc.stdout.decode('ascii').splitlines()
    if len(answers) != len(requests) or set(answers) - {'0', '1', '-'}:
        raise ValueError('Invalid pipe output')
    return answers


def variants(hits, plan, answers, arm):
    """Row-index and type only. Never read labels before freezing the variants."""
    choices = {v: set() for v in ('paired', 'cached', 'eligible', 'single', 'source', 'reverse', 'both',
                                 'name_only', 'controlled', 'confirmed', 'order_flip')}
    for i, (row, pairs) in enumerate(zip(hits, plan, strict=True)):
        for k, record in row.items():
            key = i, k
            cached = record[arm][2] >= .40
            if cached:
                choices['cached'].add(key)
            if arm not in pairs[k]:
                continue
            values = [answers[j] for j in pairs[k][arm]]
            if '-' in values:
                continue
            choices['paired'].add(key)
            single, name, source, reverse = (v == '1' for v in values)
            controlled = source and reverse and not name
            for label, flag in [('eligible', cached), ('single', single), ('source', source),
                                ('reverse', reverse), ('both', source and reverse), ('name_only', name),
                                ('order_flip', source != reverse), ('controlled', controlled),
                                ('confirmed', controlled and cached)]:
                if flag:
                    choices[label].add(key)
    return choices


def evaluate(inputs, ranks, plan, answers, audit=False):
    from score_role_event import dev_reference, profile_keys
    # Reuse all of 421's pins, roster and baseline checks.
    hybrid.evaluate(inputs, ranks)
    choices, references, paired = {}, {}, {}
    for split, (_, trace, dump, _) in inputs.items():
        docs, (gold, _, _, parties, unknown) = dev_reference(split)
        _, expected, raw, ignored = profile_keys(dump, gold, parties, docs, unknown)
        roster = trace['roster']
        references[split] = expected, raw, ignored
        choices[split] = hybrid.additions(roster, ranks[split]['hits'])
        paired[split] = {}
        for arm in ARMS:
            picked = variants(ranks[split]['hits'], plan[split], answers, arm)
            available = [idx for row in plan[split] for pair in row.values() if (idx := pair.get(arm))]
            # Raw emissions and cached scores alone can skip most confirmation reads.
            hits = ranks[split]['hits']
            pending = [pair[arm][1:] for i, row in enumerate(plan[split]) for k, pair in row.items()
                       if arm in pair and hits[i][k][arm][2] >= .4 and (*roster[i][:2], k) not in raw]
            print(split, arm, 'confirmation candidates', len(pending), 'unique additional queries',
                  len({idx for group in pending for idx in group}))
            print(split, arm, 'pairs', len(available), 'skipped for length or folding',
                  sum(any(answers[j] == '-' for j in idx) for idx in available))
            for label, keys in picked.items():
                selected = {(*roster[i][:2], kind) for i, kind in keys}
                if label == 'paired':
                    paired[split][arm] = selected
                    continue
                if label in ('source', 'controlled', 'confirmed'):
                    choices[split][arm + '.' + label] = selected
                print(split, arm, label, len(keys), json.dumps(hybrid.score_arm(expected, raw, ignored, selected)))
    if audit:
        from owner_audit import audit as report
        report(inputs, ranks, choices, references, paired, Path(os.environ['AML_DATA']))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--dll', type=Path)
    mode.add_argument('--verify')
    parser.add_argument('--audit', action='store_true', help='Run 407 family and 412 trigger checks with --verify')
    args = parser.parse_args()
    if args.audit and args.verify is None:
        parser.error('--audit needs --verify')
    if args.output.resolve().is_relative_to(Path(__file__).resolve().parents[2]):
        raise ValueError('Keep the ledger outside Git')
    root = Path(os.environ['AML_TRAIN']) / 'measurements'
    ledger = root / 'wi07-421/ranks.json'
    if hybrid.digest(ledger) != RANKS:
        raise ValueError('Wrong rankings')
    inputs = {s: hybrid.load_split(root, s) for s in ('dev', 'dev2')}
    ranks = json.loads(ledger.read_bytes())
    requests, plan = prepare(inputs, ranks)
    signature = hashlib.sha256(payload(requests)).hexdigest()
    print('unique event queries', len(requests), flush=True)
    if args.dll is not None:
        answers = read_pairs(root / 'aml43-pair', args.dll, requests)
        with args.output.open('x', encoding='ascii', newline='\n') as f:
            json.dump(dict(plan=plan, requests=signature, answers=answers), f, sort_keys=True, separators=(',', ':'))
        print('ledger', hybrid.digest(args.output))
    else:
        if hybrid.digest(args.output) != args.verify:
            raise ValueError('Wrong answer ledger')
        result = json.loads(args.output.read_bytes())
        answers = result['answers']
        if (result['requests'] != signature or result['plan'] != plan or
                len(answers) != len(requests) or set(answers) - {'0', '1', '-'}):
            raise ValueError('Invalid answer ledger')
        evaluate(inputs, ranks, plan, answers, args.audit)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Context replay failed ({type(exc).__name__})') from None
