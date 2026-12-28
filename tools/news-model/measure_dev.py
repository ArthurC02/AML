"""Measure saved models on dev, or final test locked to a passing dev record. Prints counts and scores only."""

import argparse
import hashlib
import json
import sys
from collections import Counter
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("model", choices=("ner", "ev"))
parser.add_argument("directory", type=Path)
parser.add_argument("output", type=Path)
parser.add_argument("--split", choices=("dev", "test"), default="dev")
parser.add_argument("--dev-metrics", type=Path)
if __name__ == "__main__" and "--self-test" not in sys.argv:
    options = parser.parse_args()

import numpy as np
import torch
from transformers import AutoModelForSequenceClassification

sys.path.insert(0, str(Path(__file__).parent))


from ner_metrics import decode_bio, metrics, ner


def passes_target(score):
    return 2 * score["tp"] > 9 * (score["fp"] + score["fn"])


def sha256(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def check_event_config(directory):
    config = json.loads((directory / "config.json").read_text())

    if (
        config.get("aml_pooling") == "query-predicates-v1"
        or config.get("aml_event_caption_version", 0)
        or config.get("aml_event_document_context", False)
    ):
        raise ValueError("Unsupported experimental event mode")


def evaluation_sources(model, directory, split):
    sources = {
        "model_sha256": directory / "model.safetensors",
        "config_sha256": directory / "config.json",
        split + "_data_sha256": Path("data") / (model + "-" + split + ".jsonl"),
        "split_sha256": Path("data/split.json"),
        "scorer_sha256": Path(__file__),
        "metrics_sha256": Path(__file__).with_name("ner_metrics.py"),
        "reader_sha256": Path(__file__).with_name("train_ner.py" if model == "ner" else "train_ev.py"),
        "tokenizer_sha256": Path("models/bert-base-chinese/tokenizer.json"),
        "tokenizer_config_sha256": Path("models/bert-base-chinese/tokenizer_config.json"),
        "vocab_sha256": Path("models/bert-base-chinese/vocab.txt"),
    }
    if model == "ev":
        sources["pooling_reader_sha256"] = Path(__file__).with_name("event_pooling.py")
        check_event_config(directory)
    elif json.loads((directory / "config.json").read_text()).get("aml_ner_document_roles", False):
        sources["document_head_sha256"] = directory / "document-roles.safetensors"
        sources["document_reader_sha256"] = Path(__file__).with_name("ner_document.py")
    return sources


def locked_dev_threshold(record, fingerprints, model):
    if record.get("evaluation_split") != "dev" or record.get("model_type") != model:
        raise ValueError("Final test needs a dev record for the same model type")
    score = record if model == "ner" else record["best"]
    if any(type(score.get(key)) is not int or score[key] < 0 for key in ("tp", "fp", "fn")):
        raise ValueError("Invalid dev confusion counts")
    if not passes_target(score) or not record.get("meets_strict_f1_target"):
        raise ValueError("Final test requires exact dev F1 strictly greater than 0.90")
    if any(record["provenance"].get(key) != value for key, value in fingerprints.items()):
        raise ValueError("Model, scorer or dev inputs differ from the selected dev record")
    if model != "ev":
        return None
    threshold = float(score["threshold"])
    if not 0 <= threshold <= 1:
        raise ValueError("Invalid frozen event threshold")
    return threshold


@torch.no_grad()
def event(path, output, split="dev", fixed_threshold=None):
    import train_ev as te

    if split == "test" and fixed_threshold is None:
        raise ValueError("Test evaluation needs a frozen dev threshold")
    rows = te.load(split)
    model = AutoModelForSequenceClassification.from_pretrained(path).to(te.DEV).eval()
    labels = [model.config.id2label[i] for i in range(model.config.num_labels)]
    probabilities, gold = te.predict(model, rows, labels)
    p, g = probabilities.numpy(), gold.bool().numpy()
    ignored = Counter(label for _, _, ls in rows for label in ls if label not in labels)
    np.savez_compressed(
        output / ("ev-" + split + "-probabilities.npz"), probabilities=p, gold=g, labels=np.array(labels)
    )
    thresholds = []
    grid = (
        [fixed_threshold]
        if fixed_threshold is not None
        else [round(float(t), 3) for t in np.arange(0.05, 0.951, 0.025)]
    )
    for threshold in grid:
        pred = p > threshold
        score = metrics((pred & g).sum(), (pred & ~g).sum(), (~pred & g).sum() + sum(ignored.values()))
        thresholds.append({"threshold": threshold, **score})
    best = max(thresholds, key=lambda score: score["F1"])
    pred = p > best["threshold"]
    per_label = {
        label: metrics((pred[:, i] & g[:, i]).sum(), (pred[:, i] & ~g[:, i]).sum(), (~pred[:, i] & g[:, i]).sum())
        for i, label in enumerate(labels)
    }
    per_label.update({label: metrics(0, 0, count) for label, count in ignored.items()})
    return {
        "best": best,
        "per_label": per_label,
        "thresholds": thresholds,
        "unsupported_gold_labels": dict(ignored),
        "rows": len(rows),
        "threshold_selection": "frozen_dev_threshold" if fixed_threshold is not None else "dev_grid_search",
    }


def selection(args):
    if (args.split == "test") != (args.dev_metrics is not None):
        parser.error("--split test requires --dev-metrics; dev runs do not take that argument")
    dev_fingerprints = None
    dev_selection_digest = None
    threshold = None
    if args.split == "test":
        dev_sources = evaluation_sources(args.model, args.directory, "dev")
        dev_fingerprints = {name: sha256(path) for name, path in dev_sources.items()}
        try:
            selection_bytes = args.dev_metrics.read_bytes()
            dev_selection_digest = hashlib.sha256(selection_bytes).hexdigest()
            threshold = locked_dev_threshold(json.loads(selection_bytes), dev_fingerprints, args.model)
        except (ValueError, KeyError) as error:
            parser.error(str(error))
    return threshold, dev_fingerprints, dev_selection_digest, dev_sources if args.split == "test" else {}


def main(args):
    threshold, dev_fingerprints, dev_selection_digest, dev_sources = selection(args)
    args.output.mkdir(parents=True, exist_ok=True)
    sources = evaluation_sources(args.model, args.directory, args.split)
    if args.split == "test":
        sources.update(dev_sources)
        sources["dev_metrics_sha256"] = args.dev_metrics
    fingerprints = {name: sha256(path) for name, path in sources.items()}
    if dev_fingerprints is not None:
        assert all(fingerprints[key] == value for key, value in dev_fingerprints.items()), (
            "Dev selection inputs changed before final test"
        )
        assert fingerprints["dev_metrics_sha256"] == dev_selection_digest, "Dev selection changed before final test"
    result = (
        ner(args.directory, args.output, args.split)
        if args.model == "ner"
        else event(args.directory, args.output, args.split, threshold)
    )
    assert fingerprints == {name: sha256(path) for name, path in sources.items()}, (
        "Evaluation inputs changed during measurement"
    )
    result["meets_strict_f1_target"] = passes_target(result if args.model == "ner" else result["best"])
    result["evaluation_split"] = args.split
    result["model_type"] = args.model
    result["provenance"] = {
        **fingerprints,
        "scoring": "exact BIO spans including roles, greedy decoding"
        if args.model == "ner"
        else "all-label row micro F1, unsupported gold counted as misses",
    }
    (args.output / (args.model + "-" + args.split + "-metrics.json")).write_text(
        json.dumps(result, indent=2), encoding="utf-8"
    )
    print(
        json.dumps({"model": args.model, "directory": str(args.directory), args.split: result}, ensure_ascii=True),
        flush=True,
    )


def selftest():
    assert metrics(8, 2, 4)["F1"] == 16 / 22
    assert metrics(0, 0, 0)["F1"] == 0
    assert not passes_target(metrics(9, 2, 0))
    assert passes_target(metrics(10, 2, 0))
    assert not passes_target(metrics(0, 0, 0))
    assert decode_bio(np.empty((0, 3)), ["O", "B-A", "I-A"]) == []
    assert decode_bio([[0.1, 0.2, 0.7], [0.1, 0.2, 0.7]], ["O", "B-A", "I-A"]) == ["B-A", "I-A"]
    assert decode_bio(
        [[0.05, 0.30, 0.01, 0.25, 0.39], [0.01, 0.02, 0.1, 0.02, 0.85]], ["O", "B-A", "I-A", "B-B", "I-B"]
    ) == ["B-B", "I-B"]
    print("F1 boundary, invalid BIO starts, and global BIO path checks passed")


if __name__ == "__main__" and "--self-test" in sys.argv:
    selftest()
elif __name__ == "__main__":
    main(options)
