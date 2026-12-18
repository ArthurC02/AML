"""Contrast one legal act with a local reading after deleting its cue. Development only."""
import argparse
from collections import defaultdict
import hashlib
import json
import os
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import owner_context as ctx
from owner_context import hybrid

PAIRS = 'f21d0bec5e23c421bdc7296e431776d6ab5363b911530b8f74a296dfede60a6e'
LOCATION_PINS = {
    'dev': '560694d35d3f3029d575d7a4a1643a8e736b9e022f8bbafce0080adb3fa459ad',
    'dev2': '385d0d0207759fac4ac7212e7dfbd55b14edbf4c791ada80d43fb0bf43dc385b',
}
# Generic trigger vocabulary for this offline probe. The event head supplies certainty.
CUES = {
    'Investigation': '偵辦|偵查(?![隊佐庭員])|調查(?![局處站官員])|立案',
    'Search': '搜索|搜查',
    'Questioning': '約談|傳喚|訊問|複訊|到案說明|通知到案',
    'Arrest': '逮捕|拘提|拘捕|緝獲|緝捕|落網',
    'Referral': '移送|函送|送辦',
    'Bail': '交保|具保|責付|限制出境|限制出海|限制住居|停止羈押|撤銷羈押|獲釋|釋放|假釋|無保請回',
    'Detention': '羈押|收押|聲押|延押',
    'AssetRestraint': '扣押|查扣|凍結|查封|禁止處分|警示帳戶|圈存',
    'NonIndictment': '不起訴|緩起訴',
    'Indictment': '提起公訴|聲請簡易判決處刑|起訴(?!書)',
    'Acquittal': '無罪',
    'Conviction': '判處|判刑|徒刑|有罪|拘役',
    'Appeal': '非常上訴|上訴|抗告|聲請再審|發回更審',
    'Confiscation': '沒收|追徵|追繳',
    'Fine': '(?<!易科)罰金|罰款',
    'RegulatoryPenalty': '罰鍰|裁罰|核處|糾正|違約金|過怠金|停止買賣|停業',
    'WantedNotice': '通緝',
    'prior': '前科|前案|曾因|曾犯|曾遭|曾被|前因|另案',
}
TRIGGER = re.compile('|'.join(f'(?P<{k}>{v})' for k, v in CUES.items()))
PART = re.compile(r'[^，,；;。！？!?\r\n]+')
GROUP = re.compile(r'等[人嫌]|等被告|全數|均遭|均經|均被|分別|共同|一併|兩人|二人|其餘')


def facts(text, line, *, asked=None, score_rows=None):
    """Return all strong question locations, and all recognized form occurrences."""
    forms, sentences = ctx.mentions(text, line)
    pos = {0: 0}
    units = 0
    for i, ch in enumerate(text):
        units += 1 + (ord(ch) > 65535)
        pos[units] = i + 1
    spans = defaultdict(set)
    for entity in line['e']:
        for q in entity['qs']:
            span = pos[q['a']], pos[q['b']]
            if score_rows is not None:
                score_rows.append((span, q))
            if asked is not None:
                asked.add(span)
            for k in q['labels']:
                spans[k].add(span)
        for table in entity['tables']:
            for k in table['labels']:
                spans[k].add(None)  # No withdrawals based on a table.
    return forms, sentences, spans


def marked(text, name):
    """Literal, non-overlapping occurrences in reader order."""
    start = 0
    while (at := text.find(name, start)) >= 0:
        yield at
        start = at + len(name)


def clear(text, interval, cue, name, person, forms):
    """Every occurrence marked by the reader must be both recorded and unambiguous."""
    a, b = interval
    x, y = cue
    own = {(u, v) for u, v, j in forms if j == person}
    for i in range(a, b):
        if not text.startswith(name, i, b):
            continue
        end = i + len(name)
        if ((i, end) not in own or (i < y and end > x) or
                any(j != person and i < v and u < end for u, v, j in forms)):
            return False
    expected = [i if i < x-a else i-(y-x) for i in marked(text[a:b], name)]
    return expected == list(marked(text[a:x] + text[y:b], name))


def windows(text, sentence, forms):
    """A cue's own clause, or its immediate left neighbor together with it."""
    start, end = sentence
    previous = None
    for part in PART.finditer(text, start, end):
        a, b = part.span()
        names = [(x, y, i) for x, y, i in forms if a <= x and y <= b]
        local = names
        left = a
        if not names and previous and text[previous[1]:a] in ('，', ','):
            left, _, local = previous
        previous = (a, b, names)
        for match in TRIGGER.finditer(text, a, b):
            # Reject any spelling overlapping a peer, or the trigger itself.
            unique = {}
            for x, y, i in local:
                if y-x < 2 or (y > match.start() and x < match.end()):
                    continue
                if any(i != j and x < v and u < y for u, v, j in local):
                    continue
                if clear(text, (left, b), match.span(), text[x:y], i, forms):
                    unique.setdefault(i, text[x:y])
            yield dict(kind=match.lastgroup, act=match.span(), interval=(left, b), direct=bool(names),
                       names=unique, sole=len({i for _, _, i in local}) == 1 and not GROUP.search(text, start, end))


def bridge(text, forms, sentences, labels, rows, ask):
    """For each Profile and non-seven label take the closest disjoint cue and form clauses."""
    clauses = []
    for start, end in sentences:
        clauses.extend(m.span() for m in PART.finditer(text, start, end))
    anchors = defaultdict(list)
    cues = defaultdict(list)
    for a, b in clauses:
        for x, y, i in forms:
            if a <= x and y <= b and y - x >= 2:
                anchors[i].append((a, b, x, y))
        for m in TRIGGER.finditer(text, a, b):
            cues[m.lastgroup].append((a, b, *m.span()))
    for i, mentions in anchors.items():
        for kind, places in cues.items():
            targets = [k for k in labels if k not in hybrid.WORDS and k.split('-')[0] == kind]
            if not targets:
                continue
            candidates = []
            for a, b, x, y in places:
                for u, v, p, q in mentions:
                    if a == u or max(b, v) - min(a, u) > 460:
                        continue
                    candidates.append((max(x - q, p - y), x, y, min(a, u), max(b, v), p, q))
            for _, x, y, left, right, p, q in sorted(candidates):
                name = text[p:q]
                if not clear(text, (left, right), (x, y), name, i, forms):
                    continue
                for k in targets:
                    original = ask(name, text[left:right], k)
                    removed = ask(name, text[left:x] + text[y:right], k)
                    rows[i]['bridge'].append([k, original, removed, x, y])
                break


def prepare(inputs, labels):
    requests = {}
    def ask(form, body, label):
        return requests.setdefault((form, body, label), len(requests))

    plan = {}
    for s, (docs, trace, _, _) in inputs.items():
        profiles = defaultdict(dict)
        rows = []
        for i, ((doc, _, _), line) in enumerate(zip(trace['roster'], trace['lines'], strict=True)):
            profiles[doc][i] = facts(docs[doc], line)
            rows.append(dict(local=[], rival={}, bridge=[]))
        for doc, group in profiles.items():
            text = docs[doc]
            forms = sorted((a, b, i) for i, (parts, _, _) in group.items() for a, b in parts)
            by_span = defaultdict(list)
            sentences = next(iter(group.values()))[1]
            bridge(text, forms, sentences, labels, rows, ask)
            for sentence in sentences:
                here = [f for f in forms if sentence[0] <= f[0] and f[1] <= sentence[1]]
                for w in windows(text, sentence, here):
                    a, b = w['interval']
                    x, y = w['act']
                    w['tests'] = {}
                    for label in labels:
                        if label.split('-')[0] != w['kind']:
                            continue
                        for i, name in w['names'].items():
                            original = ask(name, text[a:b], label)
                            removed = ask(name, text[a:x] + text[y:b], label)
                            rows[i]['local'].append([label, original, removed, w['direct'], x, y])
                            w['tests'][label, i] = (original, removed)
                    by_span[sentence, w['kind']].append(w)

            # A challenge is possible only if every above-floor question unambiguously
            # names a single other Profile in this cue's own clause.
            for i, (_, _, support) in group.items():
                name, _ = hybrid.questions(text, trace['lines'][i])
                if not name:
                    continue
                for label, spans in sorted(support.items()):
                    if None in spans or label == 'prior':
                        continue
                    challenge = []
                    for span in sorted(spans):
                        candidates = by_span[span, label.split('-')[0]]
                        if len(candidates) != 1:
                            break
                        w = candidates[0]
                        if not (w['direct'] and w['sole'] and w['names']) or i in w['names']:
                            break
                        a, b = w['interval']
                        if name in text[a:b]:
                            break
                        owner = next(iter(w['names']))
                        challenge.append([*w['tests'][label, owner], ask(name, text[a:b], label)])
                    else:
                        rows[i]['rival'][label] = challenge
        plan[s] = rows
    return requests, plan


def freeze(root):
    inputs = {s: hybrid.load_split(root, s) for s in ('dev', 'dev2')}
    config = root / 'aml43-pair/ev/config.json'
    if hybrid.digest(config) != ctx.MODELS['ev/config.json']:
        raise ValueError('Event labels changed')
    labels = sorted(json.loads(config.read_bytes())['id2label'].values())
    requests, plan = prepare(inputs, labels)
    return inputs, requests, plan


def contrasts(roster, rows, answers):
    local, sensitive, direct, rival, bridge = set(), set(), set(), set(), set()
    for (doc, person, _), row in zip(roster, rows, strict=True):
        for k, original, removed, named, _, _ in row['local']:
            key = doc, person, k
            if answers[original] == '1':
                local.add(key)
                if answers[removed] == '0':
                    sensitive.add(key)
                    if named:
                        direct.add(key)
        for k, original, removed, _, _ in row['bridge']:
            if answers[original] == '1' and answers[removed] == '0':
                bridge.add((doc, person, k))
        for k, tests in row['rival'].items():
            if tests and all([answers[a], answers[b], answers[c]] == ['1', '0', '0'] for a, b, c in tests):
                rival.add((doc, person, k))
    return local, sensitive, direct, rival - local, bridge


def combine(base, union, signals):
    local, sensitive, direct, withdraw, bridge = signals
    # Keep any existing certainty. Abstain on competing new certainties.
    def unambiguous(options):
        seen = defaultdict(set)
        for d, p, k in options | union | base:
            seen[d, p, k.split('-')[0]].add(k)
        return {(d, p, k) for d, p, k in options if len(seen[d, p, k.split('-')[0]]) == 1}

    keep = base | union
    safe = unambiguous(sensitive)
    return dict(product=base, combined=keep, local=keep | unambiguous(local),
                sensitive=keep | safe, direct=keep | unambiguous(direct),
                bridge=keep | unambiguous(bridge), extended=keep | unambiguous(direct | bridge),
                withdraw=keep - (base & withdraw), both=(keep | safe) - (base & withdraw))


def indirect_keys(trace):
    """Every supporting question must be carried or limited whole, with no table."""
    flags = defaultdict(list)
    for (doc, person, _), line in zip(trace['roster'], trace['lines'], strict=True):
        for ent in line['e']:
            for q in ent['qs']:
                indirect = not q['explicitForm'] and (not q['whole'] or q['limited'])
                for k in q['labels']:
                    flags[doc, person, k].append(indirect)
            for t in ent['tables']:
                for k in t['labels']:
                    flags[doc, person, k].append(False)
    return {key for key, checks in flags.items() if all(checks)}


def union_answers(root, inputs):
    # Reproduce 424 before joining reference. Frozen rankings and event answers only.
    ranks = root / 'wi07-421/ranks.json'
    pairs = root / 'wi07-422/pairs.json'
    if hybrid.digest(ranks) != ctx.RANKS or hybrid.digest(pairs) != PAIRS:
        raise ValueError('Prior ledger changed')
    ranks, pairs = json.loads(ranks.read_bytes()), json.loads(pairs.read_bytes())
    result, negative, fusion = {}, {}, {}
    for s, (_, trace, _, _) in inputs.items():
        roster = trace['roster']
        hits = ranks[s]['hits']
        picks = ctx.variants(hits, pairs['plan'][s], pairs['answers'], 'score')
        paired = ctx.variants(hits, pairs['plan'][s], pairs['answers'], 'hybrid')['confirmed']
        fusion[s] = {(*roster[i][:2], k) for i, k in paired}
        confirmed = picks['confirmed']
        rejected = picks['paired'] - picks['source'] - picks['reverse']
        negative[s] = {(*roster[i][:2], k) for i, k in rejected}
        result[s] = hybrid.additions(roster, hits)['hybrid'] | {(*roster[i][:2], k) for i, k in confirmed}
    return ranks, result, negative, fusion


def audit_locations(data, docs, roster, rows, answers, expected, arms):
    """Only evaluated after predictions are fixed. A prior marker is not an occurrence."""
    from owner_audit import located
    from label_text import event_label
    inventory = json.loads((data.parents[1] / 'coordinator-inventory.json').read_bytes())
    paths = {r['doc']: data / 'labels' / r['label'] for r in inventory}
    index = {(d, p): (set(m), row) for (d, p, m), row in zip(roster, rows, strict=True)}
    totals = defaultdict(int)
    pinned = []
    for doc, person, k in sorted(expected - arms['combined']):
        members, row = index[doc, person]
        scope = 'seven' if k in hybrid.WORDS else 'other'
        totals[scope + '_missed'] += 1
        local = [(a, b) for label, i, j, direct, a, b in row['local']
                 if label == k and '-' not in (answers[i], answers[j])]
        bridge = [(a, b) for label, i, j, a, b in row['bridge']
                  if label == k and '-' not in (answers[i], answers[j])]
        totals[scope + '_local_available'] += bool(local)
        totals[scope + '_bridge_only_available'] += bool(bridge and not local)
        if k == 'prior':
            totals['prior_missed'] += 1
            continue
        events = json.loads(paths[doc].read_bytes())['events']
        locations = {located(docs[doc], e['sentence'], e.get('trigger') or '') for e in events
                     if not e.get('undetermined') and event_label(e) == k
                     and not members.isdisjoint(e['persons'] + e['orgs'])}
        pinned.append([doc, person, k, None in locations, sorted(locations - {None})])
        locations.discard(None)
        if not locations:
            continue
        totals[scope + '_located'] += 1
        totals[scope + '_exact_available'] += bool(locations.intersection(local + bridge))
        def overlaps(hits):
            return any(a < y and x < b for a, b in hits for x, y in locations)
        totals[scope + '_overlap_available'] += overlaps(local + bridge)
        for method in ('direct', 'bridge'):
            if (doc, person, k) not in arms[method]:
                continue
            candidates = row['local'] if method == 'direct' else row['bridge']
            credited = {(r[-2], r[-1]) for r in candidates if r[0] == k and (method != 'direct' or r[3])
                        and answers[r[1]] == '1' and answers[r[2]] == '0'}
            totals[scope + '_' + method + '_located_gain'] += 1
            totals[scope + '_' + method + '_exact_gain'] += bool(credited & locations)
            totals[scope + '_' + method + '_overlap_gain'] += overlaps(credited)
    return dict(sorted(totals.items())), hashlib.sha256(json.dumps(pinned).encode('ascii')).hexdigest()


def other_candidates(trace, keep):
    """Post-hoc controls for proposals outside the seven steps. No reference input."""
    seen = {(d, p, k.split('-')[0]) for d, p, k in keep}
    support = defaultdict(list)
    for (doc, person, _), line in zip(trace['roster'], trace['lines'], strict=True):
        for ent in line['e']:
            for q in ent['qs']:
                for k in q['labels']:
                    if k in hybrid.WORDS or '-' in k or k == 'prior':
                        continue
                    key = doc, person, k
                    if key not in seen:
                        support[key].append(q['whole'] and not (q['limited'] or ent['anchor'] or ent['many']))
    return set(support), {key for key, flags in support.items() if all(flags)}


def predictions(root, inputs, plan, answers):
    ranks, union, negative, fusion = union_answers(root, inputs)
    choices = {}
    for s, (_, tr, dump, _) in inputs.items():
        raw = set()
        for line in dump.read_text(encoding='utf-8-sig').splitlines():
            fields = line.split('\t')
            if fields[0] != '#':
                raw.update((fields[0], fields[1], k) for k in fields[6].split(',') if k)
        signals = contrasts(tr['roster'], plan[s], answers)
        choices[s] = combine(raw, union[s], signals)
        keep = choices[s]['combined']
        broad, narrow = other_candidates(tr, keep)
        drop = raw & negative[s]
        limited = (drop & indirect_keys(tr)) - signals[0]
        direct = choices[s]['direct']
        _, stacked = other_candidates(tr, direct)
        conservative = combine(raw, fusion[s], signals)['direct'] - limited
        choices[s].update(conservative=conservative, other_floor=keep | broad, other_unanchored=keep | narrow,
                          blanket=keep - drop, indirect=keep - limited,
                          direct_indirect=direct - limited, guarded=(direct | stacked) - limited)
    return ranks, choices


def evaluate(root, inputs, plan, answers, prior=False, limits=False):
    import numpy as np
    from score_role_event import dev_reference, profile_keys, counts
    from owner_audit import families, interval
    ranks, choices = predictions(root, inputs, plan, answers)
    if prior or limits:
        import owner_prior
        frozen = {s: owner_prior.freeze(docs, tr, choices[s]['guarded'], facts, TRIGGER)
                  for s, (docs, tr, _, _) in inputs.items()}
    if limits:
        import owner_thresholds
        scores = {s: owner_thresholds.freeze(docs, tr, choices[s]['guarded'], facts)
                  for s, (docs, tr, _, _) in inputs.items()}
    hybrid.evaluate(inputs, ranks)
    fam = families(inputs, Path(os.environ['AML_DATA']).parents[3])
    pooled = {}
    for s, (_, tr, dump, _) in inputs.items():
        docs, (gold, _, _, parties, unknown) = dev_reference(s)
        _, expected, raw, ignored = profile_keys(dump, gold, parties, docs, unknown)
        if raw != choices[s]['product']:
            raise ValueError('Raw output mismatch')
        arms = {k: keys - (ignored - expected) for k, keys in choices[s].items()}
        if prior or limits:
            only = owner_prior.report(s, Path(os.environ['AML_DATA']), inputs[s][0], tr['roster'],
                                      frozen[s], expected, arms['guarded'], fam)
            if limits:
                owner_thresholds.report(s, scores[s], expected, arms['guarded'], ignored, only, fam)
        table = {fam[d][0]: np.zeros((len(arms), 3), dtype=np.int64) for d, _, _ in tr['roster']}
        if table.keys() & pooled.keys():
            raise ValueError('Overlapping families')
        for i, (method, pred) in enumerate(arms.items()):
            result = counts(expected, pred)
            for j, keys in enumerate((pred & expected, pred - expected, expected - pred)):
                for doc, _, _ in keys:
                    table[fam[doc][0]][i, j] += 1
            add = pred - arms['combined']
            drop = arms['combined'] - pred
            def changes(items):
                return [sum(k[2] in hybrid.WORDS for k in items), sum(k[2] not in hybrid.WORDS for k in items)]
            print(s, method, json.dumps(result), 'delta vs combined [seven, other]',
                  changes(add & expected), changes(add - expected), changes(drop & expected), changes(drop - expected))
        locations, pin = audit_locations(Path(os.environ['AML_DATA']), inputs[s][0], tr['roster'],
                                         plan[s], answers, expected, arms)
        if pin != LOCATION_PINS[s]:
            raise ValueError('Reference locations changed')
        print(s, 'locations', locations)
        for method in ('direct', 'bridge', 'other_unanchored', 'indirect', 'guarded'):
            changes_by_family = defaultdict(lambda: [0, 0, 0, 0])
            for key in arms[method] ^ arms['combined']:
                index = 2 * int(key in arms['combined']) + int(key not in expected)
                changes_by_family[fam[key[0]][0]][index] += 1
            print(s, method, 'changes per family', sorted(changes_by_family.values()))
        by_family = np.array(list(table.values()))
        combined, guarded = (list(arms).index(k) for k in ('combined', 'guarded'))
        totals = by_family.sum(axis=0)
        without = totals - by_family
        f1 = 2 * without[:, :, 0] / (without[:, :, 0] + without.sum(axis=2))
        diffs = f1[:, guarded] - f1[:, combined]
        print(s, 'guarded vs combined leaving one of', len(table), 'families out',
              float(diffs.min()), float(diffs.max()))
        tp, fp, fn = map(int, totals[guarded])
        gap = 19 * (fp + fn) - 2 * tp
        recover = max(0, min(fn, gap // 21 + 1))
        remove = max(0, (gap - 21 * recover) // 19 + 1)
        print(s, 'guarded minimum error corrections to exceed .95', recover + remove)
        pooled.update(table)
        print(s, 'delta vs product', dict(zip(list(arms)[1:], interval(table), strict=True)))
    for label, (t, f, n) in zip(arms, np.array(list(pooled.values())).sum(axis=0), strict=True):
        print('all', label, t, f, n, 2*t/(2*t+f+n))
    print('pooled vs combined', dict(zip(list(arms)[2:], interval({k: v[1:] for k, v in pooled.items()}), strict=True)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('file', type=Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--dll', type=Path)
    mode.add_argument('--verify')
    parser.add_argument('--prior', action='store_true', help='audit prior events on verification')
    parser.add_argument('--limits', action='store_true', help='include prior audit and score ceilings')
    args = parser.parse_args()
    if (args.prior or args.limits) and args.dll:
        parser.error('--prior and --limits require --verify')
    if args.file.resolve().is_relative_to(Path(__file__).resolve().parents[2]):
        raise ValueError('Keep data outside Git')
    root = Path(os.environ['AML_TRAIN']) / 'measurements'
    inputs, requests, plan = freeze(root)
    signature = hashlib.sha256(ctx.payload(requests)).hexdigest()
    print('event queries', len(requests), flush=True)
    if args.dll is not None:
        answers = ctx.read_pairs(root / 'aml43-pair', args.dll, requests)
        with args.file.open('x', encoding='ascii', newline='\n') as f:
            json.dump(dict(requests=signature, plan=plan, answers=answers), f, sort_keys=True, separators=(',', ':'))
        print('frozen', hybrid.digest(args.file))
        return
    if hybrid.digest(args.file) != args.verify:
        raise ValueError('Wrong ledger')
    result = json.loads(args.file.read_bytes())
    answers = result['answers']
    if (result['requests'] != signature or result['plan'] != plan or
            len(answers) != len(requests) or set(answers) - {'0', '1', '-'}):
        raise ValueError('Invalid ledger')
    evaluate(root, inputs, plan, answers, args.prior, args.limits)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Local contrast failed ({type(exc).__name__})') from None
