import json
import random
import sys
from pathlib import Path

import torch
from transformers import AutoTokenizer

sys.path.insert(0, str(Path(__file__).parent))
from event_pooling import event_logits

BASE, OUT, MAXLEN, CROP = "models/bert-base-chinese", "models/ev", 512, 460
M_OPEN, M_CLOSE = 1, 2
O_OPEN, O_CLOSE = 6, 7
torch.manual_seed(0)
random.seed(0)
torch.set_num_threads(6)
DEV = "cuda" if torch.cuda.is_available() else "cpu"
tok = AutoTokenizer.from_pretrained(BASE)


def ENC(t):
    return tok(t, add_special_tokens=False)["input_ids"] if t else []


def mark_form(item, form, mark):
    text, done = item
    if done:
        yield item
        return
    pieces = text.split(form)
    if pieces[0]:
        yield pieces[0], None
    pairs = (((form, mark), (piece, None)) for piece in pieces[1:])
    yield from (item for pair in pairs for item in pair if item[0])


def pair_ids(m, s, mask_entity=False, others=()):
    i = max(s.find(m), 0)
    a = max(0, min(i - CROP // 2, len(s) - CROP))
    s = s[a : a + CROP]
    first = [tok.mask_token_id] if mask_entity and m else ENC(m)
    parts = [(s, None)]
    forms = [(m, (M_OPEN, M_CLOSE)), *((x, (O_OPEN, O_CLOSE)) for x in others)]
    for form, mark in filter(lambda pair: pair[0], forms):
        parts = [piece for item in parts for piece in mark_form(item, form, mark)]

    second = []
    for text, mark in parts:
        second += ENC(text) if not mark else [mark[0]] + (first if mark[0] == M_OPEN else ENC(text)) + [mark[1]]
    ids = [tok.cls_token_id, *first, tok.sep_token_id]
    seg = len(ids)
    ids += [*second[: max(0, MAXLEN - 1 - seg)], tok.sep_token_id]
    return ids, seg


def load(split, mask_entity=False, *, reviewed_training=False):
    def encode_row(r):
        if "unknown_heads" in r and (not reviewed_training or split != "train"):
            raise ValueError("unknown heads require the reviewed training loss")
        if split == "train" and r.get("caseonly") and not reviewed_training:
            raise ValueError("case-only rows require the reviewed training loss")
        ids, seg = pair_ids(r["mention"], r["sentence"], mask_entity, r.get("others", ()))
        return ids, seg, r["labels"]

    with open(f"data/ev-{split}.jsonl", encoding="utf-8") as source:
        return [encode_row(r) for r in map(json.loads, source)]


def encode(rows, labels):
    L = max(len(i) for i, _, _ in rows)
    ids = torch.zeros(len(rows), L, dtype=torch.long)
    att = torch.zeros_like(ids)
    typ = torch.zeros_like(ids)
    for j, (i, seg, _) in enumerate(rows):
        ids[j, : len(i)] = torch.tensor(i)
        att[j, : len(i)] = 1
        typ[j, seg : len(i)] = 1
    y = torch.tensor([[float(label in ls) for label in labels] for _, _, ls in rows])
    return {"input_ids": ids.to(DEV), "attention_mask": att.to(DEV), "token_type_ids": typ.to(DEV)}, y


@torch.no_grad()
def predict(model, rows, labels):
    if not rows:
        return torch.empty((0, len(labels))), torch.empty((0, len(labels)))
    training = model.training
    model.eval()
    probabilities, gold = [], []
    for k in range(0, len(rows), 64):
        enc, y = encode(rows[k : k + 64], labels)
        probabilities.append(event_logits(model, enc).sigmoid().cpu())
        gold.append(y)
    model.train(training)
    return torch.cat(probabilities), torch.cat(gold)


def score_probabilities(probabilities, gold, labels, thr=0.5, missing=0):
    assert probabilities.shape == gold.shape and probabilities.ndim == 2 and probabilities.shape[1] == len(labels)
    p, g = probabilities > thr, gold.bool()
    tp = (p & g).sum(0).tolist()
    fp = (p & ~g).sum(0).tolist()
    fn = (~p & g).sum(0).tolist()

    def f(t, p, n):
        return 2 * t / (2 * t + p + n) if t + p + n else 0

    T, P, N = sum(tp), sum(fp), sum(fn) + missing
    return {
        "P": T / max(T + P, 1),
        "R": T / max(T + N, 1),
        "F1": f(T, P, N),
        "tp": T,
        "fp": P,
        "fn": N,
        "per_label_F1": {label: round(f(tp[i], fp[i], fn[i]), 2) for i, label in enumerate(labels) if tp[i] + fn[i]},
    }
