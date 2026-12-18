"""Development-only asset restraint trace and counterfactual wording checks."""
import argparse
from collections import Counter, defaultdict
import hashlib
import json
import os
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from owner_context import hybrid, payload, read_pairs
from owner_local import CUES, PART, facts
from owner_spellings import frozen_base, score_changes

TYPE = 'AssetRestraint'
CACHE = {
    'dev': ('cache/evcache-dev.tsv', '8ba71cf1ef16f9fa91b864f14026677726ab5cdd2a1259519bc357a3a730df0c'),
    'dev2': ('cache-dev2/evcache-train.tsv', '33ade5e69815060a20ce692917ef481feadc75d5ca25e539ae0024e2ff65b7d3'),
}
PINS = {
    'dev': '82bfb3f16245198f0911c2a5d35b1a8a26a5a0cde0695c736ae60e8d98200a79',
    'dev2': 'df95dbc97104b326670dbd7c4e2f5e134126bb1bd13d3d823c3128f38f74a139',
}
NARROW = re.compile(CUES[TYPE])
# Some rewrites change meaning. This is only a sensitivity probe.
BROAD = re.compile(CUES[TYPE] + '|扣得|扣案|扣留|扣取|押收|查獲|起獲|繳獲|查得|收繳|攔阻|止付|沒收|保全|扣回')
ASSET = re.compile('現金|款項|金額|財產|資產|所得|帳戶|帳號|存款|餘額|現鈔|不動產|土地|房屋|股權|虛擬貨幣|車輛|汽車|[萬億千百0-9０-９]元')
OBJECT = re.compile('手機|電腦|毒品|槍|刀|筆記|門號|藥物|器具|印章|證物|硬碟')


def eligible_question(q, entity):
    return not q['limited'] and (not q['whole'] or entity['anchor'] and not entity['many'])


def match(candidates, forms, body, q):
    # Join on literal spelling and the seven unrounded scores, never approximate.
    hits = [(n, v[TYPE]) for n, v in candidates
            if forms.get(n) == q['same'] and (n in body) == q['explicitForm']
            and all(v[k] == x for k, x in q['scores'].items())
            and {k for k, x in v.items() if x >= 0.4} == set(q['labels'])]
    if len(hits) != 1:
        raise ValueError('No unique cache row')
    return hits[0]


def variants(name, body):
    # Do not replace the query name or change its occurrence count.
    parts = body.split(name)
    for replacement in ('扣押', ''):
        updated = [BROAD.sub(replacement, p) for p in parts]
        result = name.join(updated)
        yield result if result.strip() and result.split(name) == updated else None


def same_clause(name, body):
    return any(name in w.group() and BROAD.search(w.group().replace(name, ' '))
               for w in PART.finditer(body))


def freeze(root, inputs):
    requests, plans = {}, {}

    def ask(name, body):
        if body:
            return requests.setdefault((name, body, TYPE), len(requests))
        return None

    for s, (docs, tr, _, _) in inputs.items():
        path, pin = CACHE[s]
        cache = root / 'aml43-pair' / path
        if hybrid.digest(cache) != pin:
            raise ValueError('Wrong event cache')
        memo = defaultdict(list)
        with cache.open(encoding='utf-8-sig') as stream:
            for line in stream:
                n, text, scores = line.rstrip('\r\n').split('\t')
                memo[text].append((n, json.loads(scores)))
        rows = defaultdict(list)
        tables = set()
        for (d, p, _), line in zip(tr['roster'], tr['lines'], strict=True):
            text = docs[d]
            units = text.encode('utf-16-le')
            offsets = {0: 0}
            u = 0
            for i, ch in enumerate(text):
                u += 1 + (ord(ch) > 65535)
                offsets[u] = i+1
            key = d, p, TYPE
            for e in line['e']:
                if any(TYPE in t['labels'] for t in e['tables']):
                    tables.add(key)
                forms = {units[2*a:2*(a+f['len'])].decode('utf-16-le'): f['primary']
                         for f in e['forms'] for a in f['a'][:1]}
                for q in e['qs']:
                    span = offsets[q['a']], offsets[q['b']]
                    body = text[slice(*span)]
                    name, score = match(memo[body], forms, body, q)
                    eligible = eligible_question(q, e)
                    probe = ()
                    if BROAD.search(body) or score >= .4:
                        probe = tuple(ask(name, b) for b in (body, *variants(name, body)))
                    rows[key].append((span, score, eligible, q['explicitForm'], probe, same_clause(name, body)))
        plans[s] = rows, tables
    return requests, plans



def contexts(inputs, plans, original):
    from owner_context import nearest, mentions
    sources = list(original)
    requests, links = {}, {}

    def ask(name, body):
        return requests.setdefault((name, body, TYPE), len(requests))

    for s, (docs, tr, _, _) in inputs.items():
        rows, _ = plans[s]
        link = defaultdict(list)
        for (d, p, _), line in zip(tr['roster'], tr['lines'], strict=True):
            body = docs[d]
            forms, sents = mentions(body, line)
            named = [(a, b) for a, b in sents if any(a <= x and y <= b for x, y in forms)]
            key = d, p, TYPE
            for span, _, eligible, explicit, ids, _ in rows[key]:
                if not ids or explicit:
                    continue
                n = nearest(span, named)
                if not n:
                    continue
                name, text, _ = sources[ids[0]]
                context = body[slice(*n)]
                if name not in context or not BROAD.search(text):
                    continue
                first, second = (body[slice(*z)] for z in sorted((span, n)))
                pair = first + '。' + second
                if len(pair.encode('utf-16-le')) // 2 > 460:
                    continue
                tests = ask(name, context), ask(name, pair), ask(name, second + '。' + first)
                link[key].append((span, n, eligible, ids[0], tests))
        links[s] = link
    return requests, links


def ledger(requests, file, pin, models, dll):
    signature = hashlib.sha256(payload(requests)).hexdigest()
    print('questions', len(requests), flush=True)
    if dll:
        answers = read_pairs(models, dll, requests)
    else:
        if hybrid.digest(file) != pin:
            raise ValueError('Wrong ledger')
        frozen = json.loads(file.read_bytes())
        if frozen['signature'] != signature:
            raise ValueError('Requests changed')
        answers = frozen['answers']
    if len(answers) != len(requests) or set(answers) - {'0', '1', '-'}:
        raise ValueError('Invalid answers')
    if dll:
        with file.open('x', encoding='ascii') as stream:
            json.dump(dict(signature=signature, answers=answers), stream)
        print('frozen', hybrid.digest(file), flush=True)
    return answers


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path)
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument('--dll', type=Path)
    group.add_argument('--verify', nargs=2)
    args = parser.parse_args()
    files = [args.directory / name for name in ('asset.json', 'context.json')]
    if any(f.resolve().is_relative_to(Path(__file__).resolve().parents[2]) for f in files):
        raise ValueError('Keep ledgers outside repository')
    root = Path(os.environ['AML_TRAIN']) / 'measurements'
    inputs = {s: hybrid.load_split(root, s) for s in CACHE}
    requests, plans = freeze(root, inputs)
    pairs, links = contexts(inputs, plans, requests)
    if args.dll:
        args.directory.mkdir(parents=True, exist_ok=True)
    if args.dll and any(f.exists() for f in files):
        raise ValueError('Use a new directory')
    pins = args.verify or (None, None)
    answers = ledger(requests, files[0], pins[0], root / 'aml43-pair', args.dll)
    for rows, _ in plans.values():
        for entries in rows.values():
            for _, score, _, _, ids, _ in entries:
                if ids and answers[ids[0]] not in ('-', str(int(score >= .4))):
                    raise ValueError('Ordinary answer changed')
    paired = ledger(pairs, files[1], pins[1], root / 'aml43-pair', args.dll)
    if args.verify:
        evaluate(root, inputs, plans, answers, links, paired)


def answer(ids, answers):
    if not ids or None in ids:
        return None
    r = tuple(answers[i] for i in ids)
    return None if '-' in r else r


def arms(docs, guarded, plan, answers):
    rows, tables = plan
    low, very_low, rewrite, explicit = (set() for _ in range(4))
    clause, clause_low = set(), set()
    gate, evidence, no_money = set(), set(), set()
    blocked = {(d, p) for d, p, k in guarded if k.startswith(TYPE + '-')}
    for key, entries in rows.items():
        d, p, _ = key
        if (d, p) not in blocked:
            for span, score, eligible, named, ids, shared in entries:
                if not eligible:
                    continue
                if shared:
                    clause.add(key)
                if score >= .01:
                    low.add(key)
                    if shared:
                        clause_low.add(key)
                if score >= .001:
                    very_low.add(key)
                if answer(ids, answers) == ('0', '1', '0'):
                    rewrite.add(key)
                    if named and ASSET.search(docs[d][slice(*span)]):
                        explicit.add(key)
        strong = [r for r in entries if r[1] >= .4]
        if key not in guarded or key in tables or not strong:
            continue
        if not any(r[2] for r in strong):
            gate.add(key)
        bodies = [docs[d][slice(*span)] for span, *_ in strong]
        if not any(ASSET.search(body) for body in bodies):
            no_money.add(key)
            if all(OBJECT.search(body) for body in bodies):
                evidence.add(key)
    return dict(guarded=guarded, low=guarded | low, very_low=guarded | very_low,
                rewrite=guarded | rewrite, explicit=guarded | explicit,
                clause=guarded | clause, clause_low=guarded | clause_low,
                eligible=guarded - gate, asset=guarded - no_money,
                evidence=guarded - evidence, combined=guarded - (evidence | gate))


def context_positive(eligible, original, r):
    return bool(eligible and original == '0' and r and r[:2] == ('0', '1'))


def context_additions(links, answers, paired, guarded):
    direct, stable = defaultdict(set), defaultdict(set)
    blocked = {(d, p) for d, p, k in guarded if k.startswith(TYPE + '-')}
    for key, rows in links.items():
        if key[:2] in blocked:
            continue
        for span, _, eligible, i, ids in rows:
            r = answer(ids, paired)
            if context_positive(eligible, answers[i], r):
                direct[key].add(span)
                if r[2] == '1':
                    stable[key].add(span)
    return direct, stable


def audit(s, docs, tr, plan, answers, expected, base, links, paired, choices):
    from owner_audit import located, checksum
    from label_text import event_label
    data = Path(os.environ['AML_DATA'])
    inventory = json.loads((data.parents[1] / 'coordinator-inventory.json').read_bytes())
    paths = {r['doc']: data / 'labels' / r['label'] for r in inventory}
    rows, _ = plan
    pins, missing_docs, missing_locs = [], set(), set()
    stats = defaultdict(Counter)
    for (d, p, members), line in zip(tr['roster'], tr['lines'], strict=True):
        key = d, p, TYPE
        if key not in expected | base:
            continue
        group = 'FP' if key not in expected else 'FN' if key not in base else 'TP'
        c = stats[group]
        c['keys'] += 1
        events = json.loads(paths[d].read_bytes())['events']
        locs = {located(docs[d], e['sentence'], e.get('trigger') or '') for e in events
                if not e.get('undetermined') and event_label(e) == TYPE
                and not set(members).isdisjoint(e['persons'] + e['orgs'])}
        pins.append([key, None in locs, sorted(locs - {None})])
        locs.discard(None)
        if group == 'FN':
            missing_docs.add(d)
            missing_locs.update((d, x, y) for x, y in locs)
        # For false calls inspect above-floor supports instead of reference triggers.
        hits = [r for r in rows[key] if (r[1] >= .4 if group == 'FP' else
                any(r[0][0] <= x and y <= r[0][1] for x, y in locs))]
        c['questions'] += len(hits)
        if not hits:
            continue
        if group == 'FN':
            c['any_table'] += any(e['tables'] for e in line['e'])
            spans = {r[0] for r in hits}
            for span, name_span, eligible, i, ids in links.get(key, []):
                r = answer(ids, paired)
                if key in choices['context'] and context_positive(eligible, answers[i], r):
                    c['context_hit'] += 1
                    c['context_hit_on_trigger'] += any(a <= x and y <= b for a, b in (span, name_span)
                                                        for x, y in locs)
                if span in spans:
                    c['context_' + (''.join(r) if r else 'unavailable')] += 1
                    c['context_eligible'] += eligible
            for floor, arm in ((.01, 'low'), (.001, 'very_low')):
                c[f'cover_eligible_{floor}'] += key in choices[arm] and any(r[1] >= floor and r[2] for r in hits)
            c['cover_rewrite'] += key in choices['rewrite'] and any(
                r[2] and answer(r[4], answers) == ('0', '1', '0') for r in hits)
        forms, sentences, _ = facts(docs[d], line)
        named = {i for i, (a, b) in enumerate(sentences) if any(a <= x and y <= b for x, y in forms)}
        for span, score, eligible, explicit, ids, shared in hits:
            c['clause'] += shared
            body = docs[d][slice(*span)]
            c['explicit'] += explicit
            c['eligible'] += eligible
            c['narrow'] += bool(NARROW.search(body))
            c['broad'] += bool(BROAD.search(body))
            c['asset'] += bool(ASSET.search(body))
            c['object'] += bool(OBJECT.search(body))
            c['below_001' if score < .001 else 'below_01' if score < .01 else
              'below_10' if score < .10 else 'below_floor' if score < .40 else 'strong'] += 1
            r = answer(ids, answers)
            c['probe_' + (''.join(r) if r else 'unavailable')] += 1
            if named:
                i = sentences.index(span)
                gap = min(abs(i - j) for j in named)
                c['same' if not gap else 'near' if gap <= 2 else 'far'] += 1
    if checksum(pins) != PINS[s]:
        raise ValueError('Asset reference locations changed')
    print(s, 'questions joined', sum(map(len, rows.values())),
          'missed documents and triggers', len(missing_docs), len(missing_locs),
          'location pin', checksum(pins))
    for group, counts in sorted(stats.items()):
        print(s, group, dict(sorted(counts.items())))


def confirmed433(root, inputs, baseline):
    # Replay the post-hoc arm to measure overlap, with the original question order.
    import owner_occurrences as occ
    from owner_context import MODELS
    file = root / 'wi07-433/occurrences.json'
    config = root / 'aml43-pair/ev/config.json'
    if (hybrid.digest(file) != 'e5894560e640753ad5023802d7a508af2cb457bbd015968be54887f15ca4a7b6' or
            hybrid.digest(config) != MODELS['ev/config.json']):
        raise ValueError('Wrong occurrence inputs')
    requests, plans = occ.prepare(inputs)
    ledger = json.loads(file.read_bytes())
    if hashlib.sha256(payload(requests)).hexdigest() != ledger['signature']:
        raise ValueError('Wrong occurrence order')
    names = json.loads(config.read_bytes())['id2label']
    labels = [names[str(i)] for i in range(len(names))]
    occ.validate(requests, labels, ledger['rows'])
    return {s: occ.comparisons(tr['roster'], *plans[s], labels, ledger['rows'],
                               baseline[s]['product'], baseline[s]['guarded'])[0]['confirmed']
            for s, (_, tr, _, _) in inputs.items()}


def evaluate(root, inputs, plans, answers, links, paired):
    ranks, baseline = frozen_base(root, inputs)
    choices = {s: arms(inputs[s][0], baseline[s]['guarded'], plans[s], answers) for s in inputs}

    for s, prior in confirmed433(root, inputs, baseline).items():
        dropped = choices[s]['guarded'] - choices[s]['combined']
        base = choices[s]['guarded']
        direct, stable = context_additions(links[s], answers, paired, base)
        choices[s].update(context=base | direct.keys(), stable=base | stable.keys(),
                          confirmed433=prior, stacked=prior - dropped)

    def reach(s, tr, only, expected, base):
        audit(s, inputs[s][0], tr, plans[s], answers, expected, base, links[s], paired, choices[s])
    score_changes(inputs, ranks, baseline, choices, reach)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Asset audit failed ({type(exc).__name__})') from None
