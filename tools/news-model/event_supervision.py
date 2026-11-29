"""Validation shared by packaging and the reviewed event trainer (no model dependencies)."""
import hashlib
import json
import random


def entity_mask_draws(indexes, eligible=None):
    # Draw once per row even when ineligible so both experimental arms use the same random stream.
    return [random.random() < .5 and (eligible is None or eligible[i]) for i in indexes]


def inspect_supervision(rows, labels):
    index = {label: i for i, label in enumerate(labels)}
    case_heads = {label for label in labels if label.split("-")[0] in ("Investigation", "Referral")}
    flags, unknown = [], {}
    digest = hashlib.sha256()
    for number, row in enumerate(rows):
        case = row.get("caseonly", False)
        if not isinstance(case, bool):
            raise ValueError("caseonly must be boolean")
        flags.append(case)
        if "unknown_heads" not in row:
            continue
        names = row["unknown_heads"]
        if not isinstance(names, list) or not names or not all(isinstance(n, str) for n in names):
            raise ValueError("unknown_heads requires a nonempty array of label names")
        omitted = set(names)
        active = case_heads if case else index.keys()
        if len(names) != len(omitted) or not omitted <= active:
            raise ValueError("duplicate, unsupported or inactive unknown head")
        positives = set(row["labels"])
        if not positives <= active or positives & omitted or not active - omitted:
            raise ValueError("invalid positive labels or no supervised head remains")
        unknown[number] = [index[name] for name in names]
        fact = [row["doc"], row["mention"], row["sentence"], case, sorted(positives), sorted(omitted)]
        digest.update((json.dumps(fact, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf8"))
    proof = None
    if unknown:
        proof = {"rows": len(unknown), "cells": sum(map(len, unknown.values())), "sha256": digest.hexdigest()}
    return flags, unknown, proof
