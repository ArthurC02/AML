import json
import random
import sys

import torch
from transformers import AutoTokenizer

BASE, OUT = "models/bert-base-chinese", "models/ner"
ROLES = ["PER-Suspect", "PER-Victim", "PER-Official", "PER-Other", "ORG-Suspect", "ORG-Victim", "ORG-Other"]
MERGE = {"PER-Witness": "PER-Other"}
LABELS = ["O"] + [f"{p}-{r}" for r in ROLES for p in "BI"]
L2I = {label: i for i, label in enumerate(LABELS)}
torch.manual_seed(0)
random.seed(0)
torch.set_num_threads(6)
DEV = "cuda" if torch.cuda.is_available() else "cpu"
tok = AutoTokenizer.from_pretrained(BASE)


def feature_text(text, ascii_lower=False):
    return (
        text.translate(str.maketrans("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "abcdefghijklmnopqrstuvwxyz"))
        if ascii_lower
        else text
    )


def assign(lab, covered, role, label_ids):
    for n, i in enumerate(covered):
        lab[i] = label_ids[("I-" if n else "B-") + role]


def token_labels(offs, spans, label_ids, merge):
    lab = [label_ids["O"]] * len(offs)
    for s, e, role in spans:
        role = merge.get(role, role)
        covered = [i for i, (a, b) in enumerate(offs) if a >= s and b <= e and b > a]
        assign(lab, covered, role, label_ids)
    return lab


def load(split, ascii_lower=False, *, label_ids=L2I, merge=MERGE):
    docs = []
    with open(f"data/ner-{split}.jsonl", encoding="utf-8") as source:
        for d in map(json.loads, source):
            enc = tok(feature_text(d["text"], ascii_lower), add_special_tokens=False, return_offsets_mapping=True)
            ids, offs = enc["input_ids"], enc["offset_mapping"]
            docs.append((ids, token_labels(offs, d["spans"], label_ids, merge)))
    return docs


def windows(n, positions=512):
    assert positions in (512, 1024), "Profile memory on T4 before supporting larger windows"
    length, step = positions - 2, positions * 3 // 4
    starts = list(range(0, max(n - length, 0) + 1, step))
    if starts[-1] + length < n:
        starts.append(n - length)
    return [(s, min(s + length, n)) for s in starts]


def batches(docs, bs, shuffle, positions=512):
    items = [(d, s, e) for d, (ids, _) in enumerate(docs) for s, e in windows(len(ids), positions)]
    if shuffle:
        random.shuffle(items)
    for k in range(0, len(items), bs):
        chunk = items[k : k + bs]
        yield chunk, *tensors(chunk, docs)


def tensors(chunk, docs):
    L = max(e - s for _, s, e in chunk) + 2
    ids = torch.zeros(len(chunk), L, dtype=torch.long)
    att = torch.zeros_like(ids)
    lab = torch.full_like(ids, -100)
    for j, (d, s, e) in enumerate(chunk):
        x, y = docs[d]
        ids[j, : e - s + 2] = torch.tensor([tok.cls_token_id, *x[s:e], tok.sep_token_id])
        att[j, : e - s + 2] = 1
        lab[j, 1 : e - s + 1] = torch.tensor(y[s:e])
    return ids, att, lab


def advance(out, start, role, i, tag):
    if start is not None and tag.startswith("I-") and tag[2:] == role:
        return start, role
    if start is not None:
        out.add((start, i, role))
    return (i, tag[2:]) if tag.startswith(("B-", "I-")) else (None, None)


def spans(tags):
    out = set()
    start = role = None
    for i, tag in enumerate([*tags, "O"]):
        start, role = advance(out, start, role, i, tag)
    return out


def accumulate(sums, windows, chunk, logits):
    for j, (d, s, e) in enumerate(chunk):
        sums[d][s:e] += logits[j, 1 : e - s + 1]
    if windows is None:
        return
    for d, s, e in chunk:
        windows[d][s:e] += 1


def role_counts(per, gold, pred):
    for r in ROLES:
        g = {x for x in gold if x[2] == r}
        p = {x for x in pred if x[2] == r}
        a = per.setdefault(r, [0, 0, 0])
        a[0] += len(g & p)
        a[1] += len(p)
        a[2] += len(g)


@torch.no_grad()
def window_scores(model, docs, n_labels, windows=None):
    sums = [torch.zeros(len(ids), n_labels) for ids, _ in docs]
    positions = model.config.max_position_embeddings
    for chunk, ids, att, _ in batches(docs, max(1, 16 * 512**2 // positions**2), False, positions):
        logits = model(input_ids=ids.to(DEV), attention_mask=att.to(DEV)).logits.softmax(-1).cpu()
        accumulate(sums, windows, chunk, logits)
    return sums


def evaluate(model, docs):
    model.eval()
    sums = window_scores(model, docs, len(LABELS))
    model.train()
    return scores(docs, sums)


def scores(docs, sums):
    tp = fp = fn = tp_span = 0
    per = {}
    for (_ids, lab), sm in zip(docs, sums, strict=False):
        gold = spans([LABELS[i] for i in lab])
        pred = spans([LABELS[i] for i in sm.argmax(-1).tolist()])
        tp += len(gold & pred)
        fp += len(pred - gold)
        fn += len(gold - pred)
        tp_span += len({g[:2] for g in gold} & {p[:2] for p in pred})
        role_counts(per, gold, pred)

    def f(t, p, g):
        return 2 * t / (p + g) if p + g else 0

    return {
        "P": tp / max(tp + fp, 1),
        "R": tp / max(tp + fn, 1),
        "F1": f(tp, tp + fp, tp + fn),
        "span_F1(no role)": f(tp_span, tp + fp, tp + fn),
        "per_role_F1": {r: round(f(*v), 3) for r, v in per.items() if v[2]},
    }


def bio_penalty(logits, labels):
    assert logits.shape[:-1] == labels.shape and logits.shape[-1] == len(LABELS)
    probabilities = logits.softmax(-1)
    preceding_role = probabilities[:, :-1, 1::2] + probabilities[:, :-1, 2::2]
    invalid = (probabilities[:, 1:, 2::2] * (1 - preceding_role)).sum(-1)

    valid = (labels[:, :-1] != -100) & (labels[:, 1:] != -100)
    return invalid.masked_fill(~valid, 0).sum() / valid.sum().clamp_min(1)


def entity_role_loss(logits, labels):
    assert logits.shape[:-1] == labels.shape and logits.shape[-1] == len(LABELS)
    entity = labels > 0
    if not entity.any():
        return logits.sum() * 0
    roles = (labels - 1).clamp_min(0) // 2
    starts = entity.clone()
    starts[:, 1:] &= (labels[:, 1:] % 2 == 1) | ~entity[:, :-1] | (roles[:, 1:] != roles[:, :-1])
    groups = starts.flatten().long().cumsum(0)[entity.flatten()] - 1
    targets = roles[starts]

    role_logits = logits[:, :, 1:].reshape(*labels.shape, len(ROLES), 2).logsumexp(-1)
    pooled = logits.new_zeros((len(targets), len(ROLES))).index_add(0, groups, role_logits[entity])
    pooled = pooled / torch.bincount(groups, minlength=len(targets)).unsqueeze(1)
    return torch.nn.functional.cross_entropy(pooled, targets)


def resize_positions(model, positions):
    old = model.config.max_position_embeddings
    assert old in (512, 1024) and positions in (512, 1024)
    if positions == old:
        return
    embedding = model.bert.embeddings
    weight = embedding.position_embeddings.weight
    resized = torch.nn.Embedding(positions, weight.shape[1], device=weight.device, dtype=weight.dtype)
    with torch.no_grad():
        resized.weight.copy_(weight.repeat(positions // old, 1) if positions > old else weight[:positions])
    embedding.position_embeddings = resized
    embedding.register_buffer(
        "position_ids", torch.arange(positions, device=weight.device).expand((1, -1)), persistent=False
    )
    embedding.register_buffer(
        "token_type_ids", torch.zeros((1, positions), dtype=torch.long, device=weight.device), persistent=False
    )
    model.config.max_position_embeddings = positions


if __name__ == "__main__":
    import sys
    from pathlib import Path

    sys.path.insert(0, str(Path(__file__).parent))
    from ner_optimization import Training

    Training(sys.modules[__name__]).fit()
