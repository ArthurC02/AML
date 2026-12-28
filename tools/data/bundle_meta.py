import collections
import hashlib
import json
import pathlib
import re
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / "stage-model"))
import paths

ROOTS = {"aml-data": "AML_DATA", "aml-train": "AML_TRAIN", "aml-eval": "AML_EVAL"}
META = {"MANIFEST.json", "README.txt", "PSEUDONYM-MAP.json"}
WEIGHTS = re.compile(r".*\.(safetensors|onnx|bin|gguf|pt|pth|ckpt|npz|pyc)$")
MODELS = ("aml-train/downloads/aml47/onnx/", "aml-train/measurements/aml43-pair/")
ORIGINAL_ONLY = re.compile(r"aml-data/(?:labels/tools|product-fsc)/.*")
TEXT = {".txt", ".json", ".jsonl", ".tsv", ".md", ".csv", ".py"}
SETS8 = "(dev|dev2|v9|v11|accept|accept3|accept4|accept5)"
HELD_ROWS = {"heldout", "test"}
CLOSURE = [
    ("aml-data", "labels", r"(?!tools/)(?!.*__pycache__/).*\.(json|jsonl|tsv|md|txt)"),
    ("aml-data", "court/raw", r"[^/.]+\.(main|para)\.txt|index\.jsonl"),
    ("aml-data", "court", r"list\.jsonl"),
    ("aml-data", "judgments", r"[^/.]+\.main\.txt"),
    ("aml-data", "press", r"[^/.]+\.(main|para)\.txt"),
    ("aml-data", "news", r"[^/.]+\.main\.txt"),
    ("aml-data", "product-fsc", r"round-[0-9]+/(?:documents|attribution)\.jsonl"),
    ("aml-train", "data-r11", r"[^/]+\.(jsonl|json|txt)"),
    ("aml-train", "data-r12", r"[^/]+\.(jsonl|json|txt)"),
    ("aml-train", "data-dev2", r"[^/]+\.(jsonl|json)"),
    ("aml-train", "data-synth", r"(train-[abc]|heldout)\.jsonl"),
    ("aml-train", "data-court", r"(train|heldout|v12-rows)\.jsonl|heldout-docs\.json"),
    ("aml-train", "measurements/report", r"[^/]+\.jsonl"),
    ("aml-train", "measurements/court", r"[^/]+\.jsonl"),
    ("aml-train", "measurements/ner-ascii-validation", r"token-ids-dev\.jsonl"),
    ("aml-train", "stage-clf", r"data(17v?)?/[^/]+\.(jsonl|txt)"),
    ("aml-train", "gemma-ft", r"data/train\.jsonl"),
    ("aml-train", "downloads", r"aml[^/]+/out/[^/]+/" + SETS8 + r"\.jsonl|aml56/out/.+|answers-20261123/.+"),
    ("aml-train", "snapshots/before-review24-corrections-20261114", r"data/[^/]+\.(jsonl|json)"),
    (
        "aml-train",
        "models/bert-base-chinese",
        r"(config|tokenizer|tokenizer_config|special_tokens_map)\.json|vocab\.txt",
    ),
    ("aml-train", "downloads/aml47/onnx", r".+"),
    ("aml-train", "measurements/aml43-pair", r"(ner|ev)/.+"),
    ("aml-data", "labels/tools", r"(guideline\.md|check\.py|[^/]+-prompt\.md)"),
    ("aml-eval", "", r"(dev|train|evids-dev)\.jsonl|sg-[^/]+-r17\.tsv"),
]
README = """AML screening PoC: data bundle ({kind})

What it is: the datasets the repository's tools read (labels, raw texts of the reports, press releases, court releases
and judgments, the train / development / held-back measured sets and rows, the language-model answers that
tools/Aml.StageEval replays, the news evaluator's documents in aml-eval), the baseline stage classifier
(aml-train/downloads/aml47/onnx) and the retained news model pair (aml-train/measurements/aml43-pair, ner/ and ev/),
without the bert-base-chinese weights (only its tokenizer files; see tools/data/README.md for the download).
The models were trained on these real texts and are as sensitive as they are.
MANIFEST.json lists every file with size, sha256, role and set; check it with
    python -I -X utf8 tools/data/bundle.py verify <this folder>

Use: set AML_DATA=<this folder>/aml-data, AML_TRAIN=<this folder>/aml-train and AML_EVAL=<a copy of this folder's
aml-eval> (the news evaluator writes there); the tools then run unchanged.

Held-back sets (manifest "heldback": true: v11, accept5, the held-out rows, the test splits and their answers) are
for aggregate counts computed once at the end of a change; never open their texts or per-person rows.

{warning}
"""
SENSITIVE = """SENSITIVE PERSONAL DATA. The texts and labels hold the real names of people in criminal proceedings. Keep this
folder only inside an encrypted archive (tools/data/README.md); do not copy it unencrypted, do not upload it, record every
copy in the copies register, and delete a removed judgment from every copy (bundle.py remove)."""
_RNDS = {"data-r11": "r11", "data-r12": "r12", "data-dev2": "dev2", "snapshots": "ner20"}
_SPLIT_ROLES = {"train": "train", "dev": "dev", "test": "heldback"}
_DEEP_TOPS = ("measurements", "court", "stage-clf", "snapshots", "models")


def is_held(name):
    return bool(paths.held([name])) or name.lower() in HELD_ROWS or name.lower().startswith("heldout")


def is_model(path):
    return path.startswith(MODELS)


def sha(p):
    with open(p, "rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def sources():
    return {"aml-data": paths.DATA, "aml-train": paths.TRAIN, "aml-eval": paths.EVAL}


def _classify_round(parts, name, stem):
    rnd = _RNDS[parts[0]]
    split = stem.split("-")[-1] if "-" in stem else stem
    if parts[0] == "data-dev2" and name != "split.json":
        return "dev", "dev2:" + stem
    if stem == "split":
        return "split", rnd + ":" + stem
    if name.endswith(".txt"):
        return "stats", rnd + ":" + stem
    return _SPLIT_ROLES.get(split, "train"), rnd + ":" + stem


def _classify_train(parts, name, stem):
    head = parts[0]
    if head == "models":
        return "tokenizer", "bert-base-chinese"
    if head == "downloads":
        return "answers", f"{parts[1]}/{parts[-2]}:{stem}"
    if head in _RNDS:
        return _classify_round(parts, name, stem)
    if head in ("data-synth", "data-court"):
        return ("heldback" if is_held(stem) else "train"), f"{head}:{stem}"
    if head == "measurements":
        st = stem.split("-")[0]
        return ("heldback" if is_held(st) else "raw" if stem == "unseen" else "dev"), f"{parts[1]}:{stem}"
    if head == "stage-clf":
        role = (
            "stats" if name.endswith(".txt") else "train" if stem == "train" else "heldback" if is_held(stem) else "dev"
        )
        return role, f"{parts[1]}:{stem}"
    if head == "gemma-ft":
        return "train", "gemma-ft:sft"
    return "other", head


def _classify_pair(root, rel):
    parts = rel.split("/")
    name, stem = parts[-1], parts[-1].split(".")[0].lower()
    if is_model(root + "/" + rel):
        return "model", parts[1] if parts[0] == "measurements" else parts[1] + "/" + parts[2], stem
    if root == "aml-eval":
        role = "heldback" if is_held(stem.split("-")[1] if stem.startswith("sg-") else stem) else "dev"
        return role, "eval:" + stem, stem
    if root == "aml-data":
        if parts[0] == "labels" and parts[1] == "tools":
            return "guideline", "labels/tools", stem
        if parts[0] == "labels":
            return "labels", parts[1] if len(parts) > 2 else "labels", stem
        return "raw", parts[0], stem
    role, s = _classify_train(parts, name, stem)
    return role, s, stem


def classify(root, rel):
    role, s, stem = _classify_pair(root, rel)
    held = role == "heldback" or (role == "answers" and is_held(stem))
    return role, s, held


def _read_items(p):
    with open(p, encoding="utf-8-sig") as f:
        if p.suffix == ".jsonl":
            return [json.loads(line) for line in f if line.strip()]
        return [json.load(f)]


def _count_record(c, r, is_jsonl):
    if not isinstance(r, dict):
        return
    if is_jsonl:
        c["rows"] += 1
    if isinstance(r.get("people"), list):
        per = [x for x in r["people"] if isinstance(x, dict) and str(x.get("role", "")).startswith("PER-")]
        c["persons"] += len(per)
        c["suspects"] += sum(x.get("party") == "Suspect" for x in per)
    elif isinstance(r.get("persons"), list):
        c["persons"] += len(r["persons"])
    elif "person" in r and "stage" in r:
        c["persons"] += 1


def counts(p):
    if p.suffix not in (".jsonl", ".json"):
        return {}
    try:
        items = _read_items(p)
    except (ValueError, UnicodeDecodeError):
        return {"unparsable": 1}
    c = collections.Counter()
    for r in items:
        _count_record(c, r, p.suffix == ".jsonl")
    return dict(c)


def _manifest_entry(dest, root, p, sets):  # noqa: PLR0913
    rel = p.relative_to(dest / root).as_posix()
    role, s, held = classify(root, rel)
    size = p.stat().st_size
    k = sets[role + " " + s]
    k["files"] += 1
    k["bytes"] += size
    k.update(counts(p))
    return {
        "path": root + "/" + rel,
        "size": size,
        "sha256": sha(p),
        "role": role,
        "set": s,
        **({"heldback": True} if held else {}),
    }


def manifest(dest, pseudonymised=False, note=""):
    sets = collections.defaultdict(collections.Counter)
    files = [
        _manifest_entry(dest, root, p, sets) for root in ROOTS for p in sorted((dest / root).rglob("*")) if p.is_file()
    ]
    m = {
        "format": 1,
        "pseudonymised": pseudonymised,
        "roots": ROOTS,
        "note": note,
        "files": files,
        "sets": {k: dict(v) for k, v in sorted(sets.items())},
    }
    (dest / "MANIFEST.json").write_text(json.dumps(m, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    return m


def summary(m):
    by = collections.defaultdict(collections.Counter)
    for f in m["files"]:
        parts = f["path"].split("/")
        depth = 3 if parts[1] in _DEEP_TOPS else 2
        key = parts[0] + "/" + "/".join(parts[1:depth])
        by[key]["files"] += 1
        by[key]["bytes"] += f["size"]
    for k, v in sorted(by.items()):
        print(f"{k:<58} files {v['files']:6d}  {v['bytes'] / 1e6:8.1f} MB")
    for r in ROOTS:
        fs = [f for f in m["files"] if f["path"].startswith(r + "/")]
        print(f"{r}: files {len(fs)}, {sum(f['size'] for f in fs) / 1e6:.1f} MB")
    print(f"heldback files {sum(f.get('heldback', False) for f in m['files'])}")
