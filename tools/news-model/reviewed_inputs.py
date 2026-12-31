import hashlib
import json
from collections import Counter
from pathlib import Path

import torch
import train_ev as ev
from event_supervision import inspect_supervision


def sha(path):
    with Path(path).open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def training_loss(logits, targets, case_only, case_heads, unknown=None):
    if case_only is None and unknown is None:
        return torch.nn.functional.binary_cross_entropy_with_logits(logits, targets)
    cells = ~case_only[:, None] | case_heads if case_only is not None else None
    if unknown is not None:
        cells = ~unknown if cells is None else cells & ~unknown
    return torch.nn.functional.binary_cross_entropy_with_logits(logits[cells], targets[cells])


def verify_supervision(metadata, flags, proof, train_path):
    if sum(flags) != metadata.get("case_only_train_rows", 0):
        raise ValueError("case-only supervision differs from job metadata")
    if proof != metadata.get("unknown_head_supervision"):
        raise ValueError("unknown-head supervision differs from job metadata")
    if proof and sha(train_path) != metadata.get("sha256", {}).get("data/ev-train.jsonl"):
        raise ValueError("unknown-head training rows differ from the packaged input")


def vocabulary(start, original):
    config = json.loads((Path(start) / "config.json").read_text())
    labels = [config["id2label"][str(i)] for i in range(len(config["id2label"]))]
    support = Counter(label for _, _, values in original for label in values)
    assert labels == sorted(label for label, count in support.items() if count >= 5)
    assert config.get("aml_pooling", "cls") in (None, "cls") and not config.get("aml_event_document_context", False)
    return labels


def reviewed_data(metadata):
    if metadata.get("event_reviewed_gold"):
        proof = json.loads(Path("review-data-impact.json").read_text())
        assert (
            sha("data/ev-train.jsonl")
            == proof["training_data"]["ev"]["after_sha256"]
            == metadata["sha256"]["data/ev-train.jsonl"]
        )
        assert sha("data/ev-dev.jsonl") == metadata["sha256"]["data/ev-dev.jsonl"]
        assert proof["held_out_and_split_bytes_and_mtimes_unchanged"] and not proof["performance_claimed"]


def masking(metadata, train_path):
    mask_present_only = metadata.get("mask_present_only", False)
    if not isinstance(mask_present_only, bool):
        raise ValueError("mask_present_only must be boolean")
    eligible = None
    if mask_present_only:
        with train_path.open(encoding="utf-8") as source:
            eligible = [bool(r["mention"]) and r["mention"] in r["sentence"] for r in map(json.loads, source)]
    return eligible


def unknown_mask(flags, labels, unknown):
    unknown_cells = torch.zeros((len(flags), len(labels)), dtype=torch.bool)
    for row, heads in unknown.items():
        unknown_cells[row, heads] = True
    unknown_cells = unknown_cells.to(ev.DEV)
    return unknown_cells


def masks(metadata, labels, size):
    case_only = case_heads = unknown_cells = None
    train_path = Path("data/ev-train.jsonl")
    with train_path.open(encoding="utf-8") as source:
        flags, unknown, proof = inspect_supervision((json.loads(line) for line in source), labels)
    if len(flags) != size:
        raise ValueError("supervision row count differs from tokenized rows")
    verify_supervision(metadata, flags, proof, train_path)
    if proof:
        unknown_cells = unknown_mask(flags, labels, unknown)
    if any(flags):
        case_only = torch.tensor(flags, dtype=torch.bool, device=ev.DEV)
        case_heads = torch.tensor(
            [label.split("-")[0] in ("Investigation", "Referral") for label in labels], device=ev.DEV
        )
        assert case_heads.any()
    return case_only, case_heads, unknown_cells


def evaluate(model, rows, labels):
    probabilities, gold = ev.predict(model, rows, labels)
    missing = sum(label not in labels for _, _, values in rows for label in values)
    scores = [
        dict(
            threshold=round(0.05 + i * 0.025, 3),
            **ev.score_probabilities(probabilities, gold, labels, round(0.05 + i * 0.025, 3), missing),
        )
        for i in range(37)
    ]
    return max(scores, key=lambda r: r["F1"]), probabilities, gold
