"""Cross-procedure support controls over frozen development predictions."""
from collections import defaultdict
from itertools import combinations
import json
import os
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import owner_assets as asset
from owner_context import hybrid
from owner_local import facts, GROUP, CUES, PART
from owner_spellings import frozen_base, score_changes

ASSET_BITS = '1fe59305f7a661eabe906e9c1e58adc3c55576d538a68957c2cbda391416cf1a'
LOCATION_PINS = {
    'dev': '35d80eae8d79fcf6a43bb5dddc744530ff3cf4c3eeff251d919741ba4ae86024',
    'dev2': 'bee5ad07985970a4de8ea57a8715d875029aabbe2d8b420a8a2058711979dc12',
}
# Only a control. A missing term cannot disprove an event.
CONCRETE = {'Search', 'Arrest', 'Detention', 'Bail', 'Confiscation', 'Fine', 'WantedNotice'}
WORDS = dict(CUES)
WORDS.update({
    'Search': '搜索|搜查|搜捕|搜出|搜得|搜獲|搜扣|查搜|搜身|搜證',
    'prior': '前科|前案|累犯|曾|前因|前於|另案|前經|先前|過去|有案|前揭|前犯|刑滿|出獄|假釋',
    'Arrest': '逮捕|逮獲|緝捕|落網|拘提|緝獲|逮回|抓獲|查獲|拘捕|逮人|抓捕|逮到|緝拿|抓到|到案|拘獲',
    'Questioning': '傳訊|訊問|約談|訊後|複訊|詢問|偵訊|調查筆錄|傳喚|聆訊|問話|到案|偵問|應訊|問訊|傳到',
    'Detention': '收押|羈押|押人|聲押|延押|在押|羈禁|押禁|押解|看守所|禁見|裁押|羈留',
    'Bail': '交保|具保|責付|限制出境|限制出海|限制住居|停止羈押|撤銷羈押|獲釋|釋放|假釋|無保請回|保釋|請回|釋回|保證金',
    'Appeal': '上訴|抗告|申訴|再審|發回|救濟|原判決|原審|不服|更審|二審|三審|最高法院|駁回',
    'Confiscation': '沒收|追徵|追繳|沒入|追討|追償|追索|抵償',
    'Fine': '罰金|罰款|罰鍰|科罰|科處',
    'Indictment': '公訴|起訴|簡易判決|提訴|提告',
})
INTENT = {
    'Requested': '聲請|請求|請予|請法院|請依法|求處|求刑|建請|請諭知|請宣告|求判|請併|請將|應予|宜予|應依|聲明|主張|請|建議',
    'Negated': '不|毋|駁回|撤銷|拒|無|未|免|非|否|廢棄|撤回|改判|撤消|駁斥|禁止|放棄|欠缺|礙難|難以|難認',
}


def history(docs, tr, base):
    """Index sentence labels and explicit query forms. Preserve independent tables."""
    supports, actors, named = (defaultdict(set) for _ in range(3))
    tables = set()
    for (d, p, _), line in zip(tr['roster'], tr['lines'], strict=True):
        scored = []
        facts(docs[d], line, score_rows=scored)
        for entity in line['e']:
            for row in entity['tables']:
                tables.update((d, p, k) for k in row['labels'])
        for span, q in scored:
            if q['explicitForm']:
                named[d, span].add(p)
            for k in q['labels']:
                key = d, p, k
                if key in base:
                    supports[key].add(span)
                    actors[d, span, k].add(p)
    return supports, actors, named, tables


def links(actors):
    result = defaultdict(set)
    for (d, span, k), people in actors.items():
        if k == 'prior':
            continue
        for p, q in combinations(people, 2):
            result[d, frozenset((p, q))].add((span, k.partition('-')[0]))
    return result


def shared(other, span, kind):
    return any(t != kind and (b <= span[0] or span[1] <= a) for (a, b), t in other)


def propose(docs, base, actors, named):
    seen = {(d, p, k.partition('-')[0]) for d, p, k in base}
    previous = links(actors)
    plans = {m: defaultdict(set) for m in ('peer', 'linked', 'group', 'joint', 'joint_group', 'joint_word')}
    for (d, span, k), people in actors.items():
        if k not in hybrid.WORDS:
            continue
        explicit = named[d, span]
        candidates = people & explicit
        grouped = GROUP.search(docs[d], *span)
        for p in explicit - people:
            key = d, p, k
            if not candidates or key in seen:
                continue
            plans['peer'][key].update((span, q) for q in candidates)
            evidence = {(span, q) for q in candidates if shared(previous[d, frozenset((p, q))], span, k)}
            if not evidence:
                continue
            plans['linked'][key].update(evidence)
            if grouped:
                plans['group'][key].update(evidence)
            # Post hoc: explore questioning and arrest after the type breakdown.
            if k in {'Questioning', 'Arrest'}:
                plans['joint'][key].update(evidence)
                if re.search(WORDS[k], docs[d][slice(*span)]):
                    plans['joint_word'][key].update(evidence)
                if grouped:
                    plans['joint_group'][key].update(evidence)
    return plans


def paired_terms(text, kind, mode):
    for part in PART.finditer(text):
        for word in re.finditer(WORDS[kind], part.group()):
            if any(m.end() <= word.start() or word.end() <= m.start()
                   for m in re.finditer(INTENT[mode], part.group())):
                return True
    return False


def challenges(docs, supports, tables):
    broad, restricted, certainty = set(), set(), set()
    for key, spans in supports.items():
        d, _, k = key
        t, _, mode = k.partition('-')
        if not spans or key in tables or t not in WORDS or t == asset.TYPE:
            continue
        texts = [docs[d][slice(*span)] for span in spans]
        if not any(re.search(WORDS[t], text) for text in texts):
            broad.add(key)
            if t in CONCRETE:
                restricted.add(key)
        if mode in INTENT and not any(paired_terms(text, t, mode) for text in texts):
            certainty.add(key)
    return broad, restricted, certainty


def compare(docs, tr, base):
    supports, actors, named, tables = history(docs, tr, base)
    plans = propose(docs, base, actors, named)
    broad, restricted, certainty = challenges(docs, supports, tables)
    choices = dict(stacked=base, broad=base-broad, concrete=base-restricted,
                   certainty=base-certainty, checked=base-restricted-certainty)
    for method, spans in plans.items():
        choices[method] = base | spans.keys()
    # Removed calls cannot support another person, or be reintroduced by the same pass.
    _, retained, _, _ = history(docs, tr, choices['checked'])
    revised = propose(docs, base, retained, named)
    for method in ('group', 'joint', 'joint_group', 'joint_word'):
        tag = 'checked_' + method
        plans[tag] = revised[method]
        choices[tag] = choices['checked'] | plans[tag].keys()
    return choices, plans


def alignment(key, evidence, locations):
    d, _, k = key
    own = locations.get(key, set())
    covered = common = False
    for (a, b), peer in evidence:
        for x, y, prior in own:
            if a <= x and y <= b:
                covered = True
                common |= (x, y, prior) in locations.get((d, peer, k), set())
    return covered, common


def audit(s, docs, tr, expected, base, choices, plans):
    from owner_audit import checksum, located
    from label_text import event_label
    data = Path(os.environ['AML_DATA'])
    inventory = json.loads((data.parents[1] / 'coordinator-inventory.json').read_bytes())
    paths = {r['doc']: data / 'labels' / r['label'] for r in inventory}
    events = {d: json.loads(paths[d].read_bytes())['events'] for d in {d for d, _, _ in tr['roster']}}
    locations = defaultdict(set)
    for d, p, members in tr['roster']:
        for e in events[d]:
            if e.get('undetermined') or set(members).isdisjoint(e['persons'] + e['orgs']):
                continue
            k = event_label(e)
            if k not in hybrid.WORDS:
                continue
            position = located(docs[d], e['sentence'], e.get('trigger') or '')
            if position:
                locations[d, p, k].add((*position, bool(e.get('prior'))))
    pin = checksum([[key, sorted(v)] for key, v in sorted(locations.items())])
    if pin != LOCATION_PINS[s]:
        raise ValueError('Reference locations changed')
    print(s, 'location pin', pin)
    for method, proposed in plans.items():
        correct = (choices[method] - base) & expected
        flags = [alignment(key, proposed[key], locations) for key in correct]
        print(s, 'locations', method, 'added correct, covering, shared', len(flags),
              sum(c for c, _ in flags), sum(b for _, b in flags))
    for method in ('stacked', 'checked_joint'):
        pred = choices[method]
        # For this report count only evaluated removals and remaining misses.
        saved = (base - pred) - expected
        for group in (True, False):
            def in_scope(pool):
                return sum((k in hybrid.WORDS) == group for d, p, k in pool)
            print(s, method, 'seven' if group else 'other', 'saved FP and remaining FN',
                  in_scope(saved), in_scope(expected - pred))


def main():
    from owner_audit import checksum
    root = Path(os.environ['AML_TRAIN']) / 'measurements'
    inputs = {s: hybrid.load_split(root, s) for s in ('dev', 'dev2')}
    requests, plans = asset.freeze(root, inputs)
    bits = asset.ledger(requests, root / 'wi07-435/asset.json', ASSET_BITS, None, None)
    ranks, baseline = frozen_base(root, inputs)
    confirmed = asset.confirmed433(root, inputs, baseline)
    choices, witnesses = {}, {}
    for s, (docs, tr, _, _) in inputs.items():
        guarded = baseline[s]['guarded']
        dropped = guarded - asset.arms(docs, guarded, plans[s], bits)['combined']
        choices[s], witnesses[s] = compare(docs, tr, confirmed[s] - dropped)
    frozen = checksum([[s, m, sorted(keys)] for s, arms in choices.items() for m, keys in arms.items()])
    if frozen != '8b95fa337f7d295f4ce376c51f4d4d6e224c5447ffaaf1ce1ade41a55e0ca0b8':
        raise ValueError('Prediction mismatch')
    print('prediction pin', frozen)

    def reach(s, tr, only, expected, base):
        audit(s, inputs[s][0], tr, expected, base, choices[s], witnesses[s])
    score_changes(inputs, ranks, baseline, choices, reach, reference='stacked',
                  fold_methods={'checked_joint', 'checked_joint_word'})


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Scope audit failed ({type(exc).__name__})') from None
