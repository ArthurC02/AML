import json
from collections import Counter
from pathlib import Path

import numpy as np
import torch
from transformers import AutoModelForTokenClassification


def metrics(tp, fp, fn):
    return {
        "tp": int(tp),
        "fp": int(fp),
        "fn": int(fn),
        "P": float(tp / max(tp + fp, 1)),
        "R": float(tp / max(tp + fn, 1)),
        "F1": float(2 * tp / max(2 * tp + fp + fn, 1)),
    }


def decode_bio(probabilities, labels):
    p = np.asarray(probabilities, dtype=np.float64)
    assert p.ndim == 2 and p.shape[1] == len(labels)
    if not len(p):
        return []
    transition = np.zeros((len(labels), len(labels)))
    initial = np.zeros(len(labels))
    for to, label in ((i, tag) for i, tag in enumerate(labels) if tag.startswith("I-")):
        initial[to] = -np.inf
        transition[:, to] = [0 if previous != "O" and previous[2:] == label[2:] else -np.inf for previous in labels]
    logp = np.log(np.maximum(p, 1e-9))
    score = logp[0] + initial
    back = np.zeros(p.shape, dtype=np.int32)
    for index in range(1, len(p)):
        choices = score[:, None] + transition
        back[index] = choices.argmax(axis=0)
        score = choices[back[index], np.arange(len(labels))] + logp[index]
    last = int(score.argmax())
    path = []
    for index in range(len(p) - 1, -1, -1):
        path.append(labels[last])
        last = int(back[index, last])
    return path[::-1]


def token_scores(model, path, docs, source, predicted_labels):
    import train_ner as tn

    if not model.config.to_dict().get("aml_ner_document_roles", False):
        windows = [torch.zeros(len(ids)) for ids, _ in docs]
        return tn.window_scores(model, docs, len(predicted_labels), windows), windows
    import ner_document

    head = ner_document.load_head(path, tn.DEV)
    records = ner_document.extract(model, docs, source)
    sums = [ner_document.apply(record, head) for record in records]
    return sums, [torch.ones(len(ids)) for ids, _ in docs]


def role_counts(per_role, roles, gold, pred):
    for role in roles:
        gs, ps = {g for g in gold if g[2] == role}, {p for p in pred if p[2] == role}
        counts = per_role.setdefault(role, [0, 0, 0])
        counts[0] += len(gs & ps)
        counts[1] += len(ps - gs)
        counts[2] += len(gs - ps)


class NerErrors:
    def __init__(self):
        self.errors, self.confusion, self.kinds = [], Counter(), Counter()

    def record(self, doc, gold, pred):
        errors, confusion, kinds = self.errors, self.confusion, self.kinds
        for span in gold - pred:
            same = [p for p in pred if p[:2] == span[:2]]
            overlap = [p for p in pred if max(p[0], span[0]) < min(p[1], span[1])]
            kind = "wrong_role" if same else "boundary" if overlap else "missed"
            kinds[kind] += 1
            confusion.update([span[2] + " -> " + same[0][2]] if same else [])
            errors.append({"doc": doc, "kind": kind, "gold_token_span": span, "pred_token_spans": same or overlap})
        kinds["extra"] += sum(not any(max(p[0], g[0]) < min(p[1], g[1]) for g in gold) for p in pred - gold)

    def save(self, output, split):
        errors = self.errors
        (output / ("ner-errors.json" if split == "dev" else "ner-test-errors.json")).write_text(
            json.dumps(errors), encoding="utf-8"
        )
        return {"error_kinds": dict(self.kinds), "role_confusion": dict(self.confusion)}


def ner_counts(rows, gold_labels, predicted_labels, diagnostics):
    import train_ner as tn

    per_role = {}
    tp = fp = fn = tp_boundary = 0
    constrained_counts = [0, 0, 0]
    for row, (_, labels), scores, count in rows:
        gold = tn.spans([gold_labels[i] for i in labels])
        pred = tn.spans([predicted_labels[i] for i in scores.argmax(-1).tolist()])
        constrained = tn.spans(decode_bio((scores / count[:, None]).numpy(), predicted_labels))
        constrained_counts[0] += len(gold & constrained)
        constrained_counts[1] += len(constrained - gold)
        constrained_counts[2] += len(gold - constrained)
        tp += len(gold & pred)
        fp += len(pred - gold)
        fn += len(gold - pred)
        tp_boundary += len({g[:2] for g in gold} & {p[:2] for p in pred})
        role_counts(per_role, (label[2:] for label in gold_labels[1::2]), gold, pred)
        diagnostics.record(row["doc"], gold, pred)
    return {
        **metrics(tp, fp, fn),
        "span_F1(no role)": 2 * tp_boundary / max(2 * tp + fp + fn, 1),
        "per_role": {role: metrics(*counts) for role, counts in per_role.items()},
        "bio_constrained_diagnostic": metrics(*constrained_counts),
    }


def ner_inputs(path, split):
    import train_ner as tn

    config = json.loads((path / "config.json").read_text(encoding="utf-8"))
    ascii_lower = config.get("aml_ner_ascii_lower", False)
    assert type(ascii_lower) is bool, "NER ASCII input flag must be boolean"
    gold_labels = [*tn.LABELS, "B-PER-Witness", "I-PER-Witness"]
    gold_ids = {name: i for i, name in enumerate(gold_labels)}
    predicted_labels = [config["id2label"][str(i)] for i in range(len(config["id2label"]))]
    if predicted_labels not in (tn.LABELS, gold_labels) or config["label2id"] != {
        name: i for i, name in enumerate(predicted_labels)
    }:
        raise ValueError("Unsupported NER checkpoint label order")
    docs = tn.load(split, ascii_lower, label_ids=gold_ids, merge={})
    source = [
        json.loads(line) for line in Path("data/ner-" + split + ".jsonl").read_text(encoding="utf-8").splitlines()
    ]
    return config, gold_labels, predicted_labels, docs, source


@torch.no_grad()
def ner(path, output, split="dev"):
    import train_ner as tn

    config, gold_labels, predicted_labels, docs, source = ner_inputs(path, split)
    model = AutoModelForTokenClassification.from_pretrained(path).to(tn.DEV).eval()
    assert model.config.label2id == config["label2id"]
    sums, windows = token_scores(model, path, docs, source, predicted_labels)
    diagnostics = NerErrors()
    result = ner_counts(zip(source, docs, sums, windows, strict=False), gold_labels, predicted_labels, diagnostics)
    span = result.pop("span_F1(no role)")
    roles = result.pop("per_role")
    bio = result.pop("bio_constrained_diagnostic")
    return {
        **result,
        "input_ascii_lower": config.get("aml_ner_ascii_lower", False),
        "document_roles": config.get("aml_ner_document_roles", False),
        "span_F1(no role)": span,
        "per_role": roles,
        **diagnostics.save(output, split),
        "bio_constrained_diagnostic": bio,
    }
