import argparse
import hashlib
import json
import os
import pathlib
import re
import shutil
import sys
import tempfile
from collections import Counter
from typing import NamedTuple

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from event_supervision import inspect_supervision

CODE = {
    "ev": [
        "train_ev.py",
        "train_ev_reviewed.py",
        "reviewed_inputs.py",
        "event_supervision.py",
        "event_pooling.py",
        "gpu_smoke_reviewed.py",
    ],
    "ner": ["train_ner.py", "ner_optimization.py", "train_ner_document.py", "ner_document.py"],
}
MODEL_FILES = ("config.json", "vocab.txt", "tokenizer.json", "tokenizer_config.json", "special_tokens_map.json")
REFERENCE_DEV_SHA256 = "37b73e56649118f0f3592cac97cc76885e3478af750875a7ca66fdaa3ae2e2c9"


def dump(row):
    return json.dumps(row, ensure_ascii=False) + "\n"


def sha(path):
    with open(path, "rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


class JobInfo(NamedTuple):
    model: str
    dev_sha: str
    case_count: int
    mask_proof: object
    cfg: dict


def base_rows(lines, known, case_only=False, training=True):
    rows = []
    for line in lines:
        r = json.loads(line)
        if "unknown_heads" in r and not training:
            raise ValueError("unknown heads are training-only")
        if "unknown_heads" in r:
            inspect_supervision([r], sorted(known))
        if bool(r.get("caseonly")) != case_only:
            continue
        r["labels"] = [label for label in r["labels"] if label in known]
        rows.append(r)
    return rows


def check_added(r, known):
    ok = set(r) - {"unknown_heads"} == {"doc", "mention", "sentence", "labels"}
    assert ok and r["mention"] in r["sentence"] and set(r["labels"]) <= known, "Invalid supplemental event row"
    return r


def copy_model(src, dst, weights):
    dst.mkdir(parents=True)
    for n in MODEL_FILES:
        if (src / n).is_file():
            shutil.copyfile(src / n, dst / n)
    if weights:
        shutil.copyfile(src / "model.safetensors", dst / "model.safetensors")


def write(path, rows):
    with open(path, "w", encoding="utf-8", newline="\n") as out:
        for r in rows:
            out.write(dump(r))


def prepare_event_dev(job_dir, args, known):
    expected = args.dev_rows_sha256 or REFERENCE_DEV_SHA256
    job_dir.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=job_dir.parent) as scratch:
        dev = pathlib.Path(scratch) / "ev-dev.jsonl"
        if args.parent:
            shutil.copyfile(args.parent / "data/ev-dev.jsonl", dev)
        else:
            with (args.rows / "ev-dev.jsonl").open(encoding="utf-8") as source:
                write(dev, base_rows(source, known, False, False))
        actual = sha(dev)
        if actual != expected:
            raise SystemExit(f"Dev rows SHA-256: expected {expected[:16]}, got {actual[:16]}")
        job_dir.mkdir()
        (job_dir / "data").mkdir()
        dev.rename(job_dir / "data/ev-dev.jsonl")
    return actual


USAGE = """Builds a Colab job folder AML_COLAB_HOME/job<name>/ for tools/colab from a data round and a start model, and checks
it the way the former chk/mk scripts did. Prints counts and hashes only.

usage: build_job.py ev <name> --start DIR --rows DIR [--parent JOBDIR] [--dev-rows-sha256 HASH] [--include-case-only] [--mask-present-only] [--add FILE ...] [--repeat N] [--epochs N] [--lr X] [--note TEXT]
       build_job.py ner <name> --start DIR --rows DIR [--parent-counts TP FP FN] [--epochs N] [--lr X] [--note TEXT]

ev:  data/ev-train.jsonl = the round's ev-train rows without the case-only rows, each row's labels cut to the start
     model's label set, then every --add file (rows {doc,mention,sentence,labels}) --repeat times (default 1).
     data/ev-dev.jsonl = the --parent job's dev rows byte for byte, else the round's ev-dev rows made the same way.
     Its hash must match the reference or the specified --dev-rows-sha256. With --parent the base train rows are compared with the parent's rows
     (same doc/mention/sentence and keys; label edits counted). Defaults: 1 epoch, lr 1e-5 (job43).
ner: data/ner-{train,dev}.jsonl copied from the round; trains the document-role head on the frozen --start encoder.
     --parent-counts are the start model's dev TP FP FN: the trainer asserts the zero head reproduces them.
     Defaults: 30 epochs, lr 0.001 (job20).
Both: code from this folder, models/bert-base-chinese and models/<model>-start, run.sh and job.json from jobs/<model>/,
job.json with the sha256 of every file. Then load every row through the job's own reader (needs transformers).
"""


def _parse_args():
    a = argparse.ArgumentParser(description=USAGE, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("model", choices=("ev", "ner"))
    a.add_argument("name")
    a.add_argument("--start", required=True, type=pathlib.Path)
    a.add_argument("--rows", required=True, type=pathlib.Path)
    a.add_argument("--parent", type=pathlib.Path)
    a.add_argument("--add", nargs="*", default=[])
    a.add_argument("--repeat", type=int, default=1)
    a.add_argument("--parent-counts", nargs=3, type=int)
    a.add_argument("--epochs", type=int)
    a.add_argument("--lr", type=float)
    a.add_argument(
        "--include-case-only",
        action="store_true",
        help="append unnamed case-only training rows with loss on the case-step heads",
    )
    a.add_argument(
        "--mask-present-only",
        action="store_true",
        help="allow entity masking only when the query form occurs in the training sentence",
    )
    a.add_argument("--dev-rows-sha256", type=str.lower, help="event dev rows SHA-256 for a deliberate revision")
    a.add_argument("--note", default="")
    x = a.parse_args()
    if x.dev_rows_sha256 is not None and (x.model != "ev" or not re.fullmatch(r"[0-9a-f]{64}", x.dev_rows_sha256)):
        a.error("--dev-rows-sha256 requires ev and a 64-digit hexadecimal hash")
    return x


def _check_parent_rows(parent, rows):
    with open(parent / "data/ev-train.jsonl", encoding="utf-8") as f:
        old = [json.loads(line) for line in f]
    assert len(old) >= len(rows), (len(old), len(rows))
    for p, q in zip(rows, old, strict=False):
        same = (p["doc"], p["mention"], p["sentence"]) == (q["doc"], q["mention"], q["sentence"])
        assert same and set(p) - {"unknown_heads"} == set(q) - {"unknown_heads"}, "Base rows differ from parent"
    edits = sum(p["labels"] != q["labels"] for p, q in zip(rows, old, strict=False))
    print("base rows equal the parent's first", len(rows), "rows | label edits vs parent", edits)


def _prepare_ev_train(job_dir, x, cfg):
    known = set(cfg["id2label"].values())
    with open(x.rows / "ev-train.jsonl", encoding="utf-8") as f:
        rows = base_rows(f, known)
    added = []
    for path in x.add:
        with open(path, encoding="utf-8") as f:
            added.extend(check_added(json.loads(line), known) for line in f)
    case_rows = []
    if x.include_case_only:
        with (x.rows / "ev-train.jsonl").open(encoding="utf-8") as src:
            case_rows = base_rows(src, known, True, True)
        assert case_rows, "no case-only training rows in the supplied round"
    train_rows = rows + added * x.repeat + case_rows
    _, _, mask_proof = inspect_supervision(train_rows, sorted(known))
    write(job_dir / "data/ev-train.jsonl", train_rows)
    print(
        "base rows",
        len(rows),
        "added rows",
        len(added),
        "x",
        x.repeat,
        "| dev from",
        "parent job" if x.parent else "round",
    )
    if x.parent:
        _check_parent_rows(x.parent, rows)
    support = Counter(label for r in rows + added * x.repeat for label in r["labels"])
    labels = [cfg["id2label"][str(i)] for i in range(len(cfg["id2label"]))]
    assert labels == sorted(label for label, cnt in support.items() if cnt >= 5), (
        "Checkpoint labels differ from supported labels"
    )
    return len(case_rows), mask_proof


def _apply_ev_job_fields(job, info, x):
    if info.model == "ev":
        job["dev_rows_differ_from_reference"] = info.dev_sha != REFERENCE_DEV_SHA256
    if x.mask_present_only:
        job["mask_present_only"] = True
    if info.model == "ev" and x.include_case_only:
        job["case_only_train_rows"] = info.case_count
    if info.model == "ev" and info.mask_proof:
        job["unknown_head_supervision"] = info.mask_proof


def _write_run_and_job(job_dir, x, info):
    m = info.model
    tmpl = HERE / "jobs" / m
    defaults = {"ev": (1, 1e-05), "ner": (30, 0.001)}[m]
    epochs, lr = x.epochs or defaults[0], x.lr if x.lr is not None else defaults[1]
    run = (
        (tmpl / "run.sh")
        .read_text(encoding="utf-8")
        .replace("@NAME@", x.name)
        .replace("@EPOCHS@", str(epochs))
        .replace("@LR@", str(lr))
    )
    (job_dir / "run.sh").write_text(run, encoding="utf-8", newline="\n")
    job = json.loads((tmpl / "job.json").read_text(encoding="utf-8"))
    job.update(epochs=epochs, lr=lr, initial=x.start.as_posix())
    _apply_ev_job_fields(job, info, x)
    if m == "ner":
        job["ner_ascii_lower"] = info.cfg.get("aml_ner_ascii_lower", False)
        if x.parent_counts:
            job["document_parent_dev_counts"] = x.parent_counts
        else:
            del job["document_parent_dev_counts"]
    return job


def _write_job_manifest(job_dir, x, info):
    job = _write_run_and_job(job_dir, x, info)
    job["sha256"] = {p.relative_to(job_dir).as_posix(): sha(p) for p in sorted(job_dir.rglob("*")) if p.is_file()}
    if x.note:
        job["note"] = x.note
    (job_dir / "job.json").write_text(json.dumps(job, indent=1), encoding="utf-8")
    assert not any(k.endswith("-test.jsonl") for k in job["sha256"]), "test rows never go into a job"
    assert all(job["sha256"][k] == sha(HERE / k) for k in CODE[info.model])
    return job


def _verify_loaded(job_dir, m, cfg):
    os.chdir(job_dir)
    sys.path.insert(0, str(job_dir))
    sys.dont_write_bytecode = True
    if m == "ev":
        import train_ev as trainer

        tr, dv = trainer.load("train", reviewed_training=True), trainer.load("dev")
        pos = sum(bool(r[2]) for r in tr)
        longest = max(len(r[0]) for r in tr + dv)
        over = sum(len(r[0]) > 512 for r in tr + dv)
        print("loaded train", len(tr), "dev", len(dv), "positive train", pos, "longest", longest, "over 512", over)
    else:
        import train_ner as trainer

        flag = cfg.get("aml_ner_ascii_lower", False)
        tr, dv = trainer.load("train", flag), trainer.load("dev", flag)
        print("loaded train docs", len(tr), "dev docs", len(dv), "ascii lower", flag)


def _prepare_job_dir(job_dir, x, m, cfg, bert):
    dev_sha = prepare_event_dev(job_dir, x, set(cfg["id2label"].values())) if m == "ev" else ""
    if m == "ner":
        job_dir.mkdir(parents=True, exist_ok=False)
        (job_dir / "data").mkdir()
    for n in CODE[m]:
        shutil.copyfile(HERE / n, job_dir / n)
    copy_model(pathlib.Path(bert), job_dir / "models/bert-base-chinese", False)
    copy_model(x.start, job_dir / "models" / (m + "-start"), True)
    return dev_sha


def main():
    import paths

    x = _parse_args()
    m = x.model
    assert x.name.replace("_", "").replace("-", "").isalnum(), "name: letters, digits, _ and - only"
    assert m == "ev" or not (x.parent or x.add or x.include_case_only or x.mask_present_only), (
        "event training options require ev"
    )
    assert m == "ner" or not x.parent_counts, "--parent-counts is for ner"
    job_dir = pathlib.Path(paths.COLAB_HOME) / ("job" + x.name)
    cfg = json.loads((x.start / "config.json").read_text(encoding="utf-8"))
    dev_sha = _prepare_job_dir(job_dir, x, m, cfg, paths.BERT)
    if m == "ev":
        case_count, mask_proof = _prepare_ev_train(job_dir, x, cfg)
    else:
        assert not cfg.get("aml_ner_document_roles", False) and cfg["max_position_embeddings"] == 512
        for s in ("train", "dev"):
            shutil.copyfile(x.rows / f"ner-{s}.jsonl", job_dir / f"data/ner-{s}.jsonl")
        case_count, mask_proof = 0, None
    job = _write_job_manifest(job_dir, x, JobInfo(m, dev_sha, case_count, mask_proof, cfg))
    _verify_loaded(job_dir, m, cfg)
    for k in (f"data/{m}-train.jsonl", f"data/{m}-dev.jsonl", f"models/{m}-start/model.safetensors"):
        print(k, job["sha256"][k])
    print(f"ok job{x.name}: {len(job['sha256'])} files in {job_dir}")


if __name__ == "__main__":
    try:
        main()
    except (OSError, KeyError, ValueError, TypeError, AssertionError) as error:
        raise SystemExit(f"Cannot build job ({type(error).__name__})") from None
