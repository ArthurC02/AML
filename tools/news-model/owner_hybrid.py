"""Offline WI-07 retrieval over 417's frozen, person-specific event questions."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys

WORDS = {
    'Investigation': '調查 偵查 偵辦 偵辦中',
    'Referral': '移送 函送 送辦',
    'Indictment': '起訴 提起公訴',
    'Questioning': '訊問 詢問 約談 偵訊',
    'Arrest': '逮捕 拘提 查獲 緝獲',
    'Detention': '羈押 收押 聲押',
    'Bail': '交保 具保 保釋',
}
ARMS = ('score', 'keyword', 'dense', 'hybrid')
# Frozen inputs in order of trace, Profile dump and development text.
PINS = {
    'dev': ['441f0f74042f48b2165e31554dc7d95f7b14e93b495e9244ea2a1f36184c688b',
            'e4cf6663d1631ca16e51e8a64d92aceda8252dba7651cad8a709ac9413992f44',
            'c32c5bcc726b82cd726a32e87dfec065a46a7491a19bdf5ec776879834e2e8b3'],
    'dev2': ['893b71f1b3dae56ec189552dd87ca541ac1e36bf7e43328fc09252a359de1b22',
             '9473753fd282d0a9252dce94d1d2057c6d33b9b29fc722f4c7e2a84ab45251fe',
             '2dc6122c6129e670c2e6b08d939b905dcaf8f70acbc3becc8327be76f77fc317'],
}
MODEL = {
    'onnx/model.onnx': 'ea91fd315a7c152d427d231746f0f811a1ac93beaba656abfdf2b24e091265e4',
    'onnx/model.onnx_data': 'ef835ae565d8695236652475903078e8ed794c7c35faf1164d78ec3238e8a88d',
    'tokenizer.json': '4dda02faaf32bc91031dc8c88457ac272b00c1016cc679757d1c441b248b9c47',
}


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def embed(model, texts):
    import numpy as np
    import onnxruntime as ort
    from tokenizers import Tokenizer
    if any(digest(model / name) != expected for name, expected in MODEL.items()):
        raise ValueError('Embedding model mismatch')
    options = ort.SessionOptions()
    options.intra_op_num_threads = 6
    session = ort.InferenceSession(str(model / 'onnx/model.onnx'), options, providers=['CPUExecutionProvider'])
    tokenizer = Tokenizer.from_file(str(model / 'tokenizer.json'))
    tokenizer.enable_truncation(256)
    rows = sorted(((key, tokenizer.encode(key).ids) for key in sorted(texts)), key=lambda x: len(x[1]))
    vectors = {}
    for i in range(0, len(rows), 32):
        batch = rows[i:i+32]
        ids = np.zeros((len(batch), len(batch[-1][1])), np.int64)
        mask = np.zeros_like(ids)
        for j, (_, tokens) in enumerate(batch):
            ids[j, :len(tokens)] = tokens
            mask[j, :len(tokens)] = 1
        out = session.run(['sentence_embedding'], {'input_ids': ids, 'attention_mask': mask})[0]
        norms = np.linalg.norm(out, axis=1, keepdims=True)
        if out.shape != (len(batch), 768) or not np.isfinite(norms).all() or (norms <= 0).any():
            raise ValueError('Invalid embedding')
        vectors.update((key, vec) for (key, _), vec in zip(batch, out / norms, strict=True))
        if i % 512 == 0:
            print('embedded', len(vectors), 'of', len(rows), flush=True)
    return vectors


def questions(text, line):
    # The trace uses UTF-16 units. No reference names or event annotations.
    units = 0
    pos = {0: 0}
    for i, ch in enumerate(text):
        units += 1 + (ord(ch) > 65535)
        pos[units] = i + 1
    forms, scores = set(), {}
    for entity in line['e']:
        for f in entity['forms']:
            if f['a']:
                a = f['a'][0]
                forms.add((not f['primary'], pos[a], text[pos[a]:pos[a + f['len']]]))
        for q in entity['qs'] + [dict(a=t['a'][0], b=t['a'][0]+t['len'], scores=t['scores'])
                                for t in entity['tables'] if len(t['a']) == 1]:
            span = pos[q['a']], pos[q['b']]
            if span[0] >= span[1] or not all(0 <= q['scores'][k] <= 1 for k in WORDS):
                raise ValueError('Invalid question')
            row = scores.setdefault(span, {})
            for k in WORDS:
                row[k] = max(row.get(k, 0), q['scores'][k])
    return min(forms)[2] if forms else '', scores


def ranks(values):
    # Equal scores get equal ranks so a keyword tie does not vote for early sentences.
    rank = {}
    for i, value in enumerate(sorted(values.values(), reverse=True), 1):
        rank.setdefault(value, i)
    return {s: rank[v] for s, v in values.items()}


def choose(score, keyword, dense):
    a, b = ranks(keyword), ranks(dense)
    fused = {s: 1 / (60 + a[s]) + 1 / (60 + b[s]) for s in score}
    return {arm: min(values, key=lambda s: (-values[s], s))
            for arm, values in zip(ARMS, (score, keyword, dense, fused), strict=True)}


def query(name, kind):
    return 'task: search result | query: ' + name + ' ' + WORDS[kind]


def passage(sentence):
    return 'title: none | text: ' + sentence


def search(rows, vectors):
    result = []
    for name, scores, spans in rows:
        selected = {}
        if name and spans:
            for k, words in WORDS.items():
                score = {s: v[k] for s, v in scores.items()}
                keyword = {s: int(name in t) + sum(w in t for w in words.split()) for s, t in spans.items()}
                q = vectors[query(name, k)]
                dense = {s: float(q @ vectors[passage(t)]) for s, t in spans.items()}
                selected[k] = {arm: [*s, score[s]] for arm, s in choose(score, keyword, dense).items()}
        result.append(selected)
    return result


def load_split(root, split):
    trace = root / 'wi07-417' / f'trace417-{split}.json'
    dump = root / 'wi07-280/review296' / f'revision05-profile-{split}.tsv'
    corpus = root / 'wi07-280/evaluation' / ('dev.jsonl' if split == 'dev' else 'train.jsonl')
    pins = [digest(path) for path in (trace, dump, corpus)]
    if pins != PINS[split]:
        raise ValueError('Wrong development inputs')
    tr = json.loads(trace.read_bytes())
    docs = {r['doc']: r['text'] for r in map(json.loads, corpus.read_text(encoding='utf-8-sig').splitlines())}
    rows = [line.split('\t') for line in dump.read_text(encoding='utf-8-sig').splitlines()]
    roster = [[r[0], r[1], sorted(r[7].split(','))] for r in rows if r[0] != '#']
    if roster != tr['roster'] or len(roster) != len(tr['lines']):
        raise ValueError('Wrong roster')
    return docs, tr, dump, pins


def retrieve(inputs, model):
    rows, texts = {}, set()
    for split, (docs, tr, _, _) in inputs.items():
        rows[split] = []
        for (doc, _, _), line in zip(tr['roster'], tr['lines'], strict=True):
            name, scores = questions(docs[doc], line)
            spans = {(a, b): docs[doc][a:b] for a, b in scores}
            if name and spans:
                texts.update(query(name, k) for k in WORDS)
                texts.update(map(passage, spans.values()))
            rows[split].append((name, scores, spans))
    vectors = embed(model, texts)
    return {split: dict(inputs=inputs[split][-1], hits=search(rows[split], vectors)) for split in inputs}


def score_arm(gold, raw, ignored, selected):
    excluded = ignored - gold
    base = raw - excluded
    variant = base | (selected - excluded)
    hits, false, misses = len(gold & variant), len(variant - gold), len(gold - variant)
    denom = 2 * hits + false + misses
    return dict(tp=hits, fp=false, fn=misses, f1=2 * hits / denom if denom else None,
                added_tp=len((variant - base) & gold), added_fp=len(variant - base - gold),
                ignored=len((selected - raw) & excluded))


def additions(roster, hits):
    chosen = {arm: set() for arm in ARMS}
    for (doc, person, _), row in zip(roster, hits, strict=True):
        for kind, answers in row.items():
            for arm in ARMS:
                if answers[arm][2] >= 0.40:
                    chosen[arm].add((doc, person, kind))
    return chosen


def reference_digest(expected, ignored):
    data = json.dumps([sorted(expected), sorted(ignored)], separators=(',', ':')).encode('ascii')
    return hashlib.sha256(data).hexdigest()


def evaluate(inputs, ledger):
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    from score_role_event import dev_reference, profile_keys
    baselines = {'dev': (477, 51, 68), 'dev2': (318, 25, 40)}
    references = {
        'dev': 'ecd83147676c4cd356102e1e771594b2cbfb84cc868bffd0e2a7178980d9942e',
        'dev2': '97caf871698b9e0c99252f1dd1fe3fb7293e0a2dcc69cc1d72ec9a8d5bc44ac9',
    }
    totals = Counter()
    for split, (docs, tr, dump, pins) in inputs.items():
        documents, (gold, _, _, parties, unknown) = dev_reference(split)
        profiles, expected, raw, ignored = profile_keys(dump, gold, parties, documents, unknown)
        hits = ledger[split]['hits']
        if (reference_digest(expected, ignored) != references[split] or
                pins != ledger[split]['inputs'] or set(docs) != documents or
                profiles != {(d, p) for d, p, _ in tr['roster']}):
            raise ValueError('Inputs changed')
        for (doc, _, _), line, row in zip(tr['roster'], tr['lines'], hits, strict=True):
            name, scores = questions(docs[doc], line)
            if set(row) != (set(WORDS) if name and scores else set()):
                raise ValueError('Wrong reading budget')
            for k, answers in row.items():
                if set(answers) != set(ARMS) or any(scores[a, b][k] != v for a, b, v in answers.values()):
                    raise ValueError('Invalid selected score')
        chosen = additions(tr['roster'], hits)
        print(split, 'profiles', len(profiles), 'readings per arm', sum(map(len, hits)))
        for arm, selected in {'baseline': set(), **chosen}.items():
            result = score_arm(expected, raw, ignored, selected)
            if arm == 'baseline' and tuple(result[k] for k in ('tp', 'fp', 'fn')) != baselines[split]:
                raise ValueError('Reference mismatch')
            for k in ('tp', 'fp', 'fn'):
                totals[arm, k] += result[k]
            print(split, arm, json.dumps(result))
    for arm in ('baseline', *ARMS):
        t, f, n = (totals[arm, k] for k in ('tp', 'fp', 'fn'))
        print('pooled', arm, t, f, n, 2*t / (2*t + f + n))


def main():
    import os
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('ledger', type=Path)
    parser.add_argument('--verify', help='Score a frozen ledger by its full SHA-256')
    args = parser.parse_args()
    if args.ledger.resolve().is_relative_to(Path(__file__).resolve().parents[2]):
        raise ValueError('Keep the ledger outside the repository')
    root = Path(os.environ['AML_TRAIN']) / 'measurements'
    inputs = {s: load_split(root, s) for s in ('dev', 'dev2')}
    if args.verify is None:
        ledger = retrieve(inputs, Path(os.environ['AML_EMBEDDING_DIRECTORY']))
        with args.ledger.open('x', encoding='ascii', newline='\n') as out:
            json.dump(ledger, out, sort_keys=True, separators=(',', ':'))
        print('ledger', digest(args.ledger))
        return
    if args.verify != digest(args.ledger):
        raise ValueError('Ledger mismatch')
    evaluate(inputs, json.loads(args.ledger.read_bytes()))


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Hybrid replay failed ({type(exc).__name__})') from None
