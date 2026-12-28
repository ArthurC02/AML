import argparse
import json
import re
import subprocess
import sys
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from product_labels_core import BRIEF, KIND, RELATIONS, collect_pool, digest, load, normalize, select_docs, write

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "news-model"))
from product_counts import candidates, rows

__all__ = ["BRIEF", "KIND", "RELATIONS"]

USAGE = "Prepare a product-label sample and check and merge two independent passes."


def _assign_splits(selected, pool, frequency):
    groups = {}
    for doc in selected:
        primary = min(pool[doc][1], key=lambda k: (frequency[k], k), default="NO_CANDIDATE")
        groups.setdefault(primary, []).append(doc)
    return {
        doc: ("dev" if i % 5 == 2 else "heldout" if i % 5 == 4 else "train")
        for group in groups.values()
        for i, doc in enumerate(sorted(group, key=lambda d: digest(pool[d][2])))
    }


def _write_batches(blind, selected, pool):
    batch, size, count = [], 0, 0
    for doc in sorted(selected, key=digest):
        text = pool[doc][0]
        if batch and (size + len(text) > 22000 or len(batch) >= 8):
            count += 1
            write(blind / f"{count:03}.json", batch)
            batch, size = [], 0
        batch.append({"doc": doc, "text": text})
        size += len(text)
    if batch:
        count += 1
        write(blind / f"{count:03}.json", batch)
    return count


def prepare(args):
    pool = collect_pool(args, rows, candidates)
    selected, frequency = select_docs(pool, args.limit, args.fill)
    args.out.mkdir(parents=True, exist_ok=False)
    blind = args.out / "blind"
    blind.mkdir()
    split = _assign_splits(selected, pool, frequency)
    write(args.out / "split.json", split)
    count = _write_batches(blind, selected, pool)
    print("sample", len(selected), "batches", count, "split", dict(Counter(split.values())))
    print("candidate documents by kind", dict(Counter(k for doc in selected for k in pool[doc][1])))


def label_text(model, prompt):
    if model == "codex":
        command = [
            "rtk",
            "proxy",
            "codex",
            "exec",
            "--ephemeral",
            "--sandbox",
            "read-only",
            "--skip-git-repo-check",
            "-",
        ]
        result = subprocess.run(command, input=prompt.encode(), capture_output=True, timeout=340, check=False)
        return result.returncode, result.stdout.decode("utf-8", "replace")
    command = [
        "rtk",
        "proxy",
        "claude",
        "-p",
        "--no-session-persistence",
        "--tools",
        "",
        "--model",
        "sonnet",
        "--effort",
        "medium",
        "--output-format",
        "json",
    ]
    result = subprocess.run(command, input=prompt.encode(), capture_output=True, timeout=340, check=False)
    report = json.loads(result.stdout)
    if result.returncode or report.get("is_error"):
        error = str(report.get("result", "")).lower()
        return 3 if "quota" in error or "limit reached" in error else 1, ""
    usage = report.get("modelUsage", {})
    if not usage or any(not name.startswith("claude-sonnet-5-5") for name in usage):
        return 1, ""
    return 0, report.get("result", "")


def _check_provenance(out, model):
    out.mkdir(parents=True, exist_ok=True)
    marker = out / "model.txt"
    if marker.exists() and marker.read_text(encoding="utf-8") != model:
        raise SystemExit("pass directory belongs to a different model")
    if not marker.exists():
        if any(out.iterdir()):
            raise SystemExit("pass directory has no model provenance")
        marker.write_text(model, encoding="utf-8")


def _try_label_batch(model, docs):
    prompt = BRIEF + "\n" + json.dumps(docs, ensure_ascii=False)
    for _ in range(3):
        answer = _attempt_label(model, prompt, docs)
        if answer is not None:
            return answer
    return None


def _attempt_label(model, prompt, docs):
    try:
        code, value = label_text(model, prompt)
        if code == 3:
            raise SystemExit("model quota exhausted")
        if code:
            return None
        cleaned = re.sub(r"^\s*```(?:json)?\s*|\s*```\s*$", "", value.strip(), flags=re.I)
        answer = json.loads(cleaned)
        normalize(docs, answer)
        return answer
    except (ValueError, KeyError, TypeError, AttributeError, subprocess.TimeoutExpired):
        return None


def label(args):
    _check_provenance(args.out, args.model)

    def one_batch(batch):
        target = args.out / batch.name
        if target.exists():
            return
        docs = load(batch)
        answer = _try_label_batch(args.model, docs)
        if answer is None:
            print("unavailable or invalid batch", batch.stem, flush=True)
            return
        write(target, answer)
        print("checked batch", batch.stem, "documents", len(docs), flush=True)

    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        list(pool.map(one_batch, sorted(args.blind.glob("*.json"))))


@dataclass
class MergeLedger:
    splits: dict
    merged: dict = field(default_factory=dict)
    stats: Counter = field(default_factory=Counter)
    by_kind: Counter = field(default_factory=Counter)
    complete_kind: Counter = field(default_factory=Counter)

    def merge_doc(self, doc, checks):
        (sa, la), (sb, lb) = (c[doc] for c in checks)
        intersection, links = sa & sb, la & lb
        attached = {right for _, right, _ in links}
        keep = {s for s in intersection if s[2] == "PRODUCT" or s in attached}
        agreed = (sa, la) == (sb, lb)
        self.stats.update(
            {
                "documents": 1,
                "exact document agreement": agreed,
                "A spans": len(sa),
                "B spans": len(sb),
                "agreed spans": len(intersection),
                "A links": len(la),
                "B links": len(lb),
                "agreed links": len(links),
            }
        )
        kinds = {kind for _, _, kind_label, kind in keep if kind_label == "PRODUCT"}
        self.by_kind.update(kinds)
        if agreed:
            self.complete_kind.update(kinds)
        self.merged[doc] = {
            "split": self.splits[doc],
            "spans": sorted(keep),
            "links": sorted(links),
            "complete_agreement": agreed,
        }

    def merge_batch(self, path, args):
        a, b = args.a / path.name, args.b / path.name
        if not a.is_file() or not b.is_file():
            self.stats["unpaired batches"] += 1
            return
        docs = load(path)
        try:
            checks = [normalize(docs, load(p)) for p in (a, b)]
        except (ValueError, KeyError, TypeError, AttributeError):
            raise SystemExit(f"invalid labels in batch {path.stem}") from None
        for row in docs:
            self.merge_doc(row["doc"], checks)


def merge(args):
    families = {(p / "model.txt").read_text(encoding="utf-8") for p in (args.a, args.b)}
    if args.a.resolve() == args.b.resolve() or families != {"codex", "claude-sonnet-5-5-medium"}:
        raise SystemExit("two distinct model-family passes are required")
    ledger = MergeLedger(load(args.blind.parent / "split.json"))
    for path in sorted(args.blind.glob("*.json")):
        ledger.merge_batch(path, args)
    print(dict(ledger.stats))
    print("agreed product documents by kind", dict(ledger.by_kind))
    print("complete-agreement product documents by kind", dict(ledger.complete_kind))
    if len(ledger.merged) != len(ledger.splits):
        raise SystemExit("blind passes incomplete")
    write(args.out, ledger.merged)


def _parse_args():
    parser = argparse.ArgumentParser(description=USAGE)
    sub = parser.add_subparsers(dest="action", required=True)
    p = sub.add_parser("prepare")
    p.add_argument("--rows", type=Path, nargs="+", required=True)
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--limit", type=int, default=120)
    p.add_argument("--fill", action="store_true", help="fill remaining slots from non-candidates by document hash")
    p.add_argument("--exclude", type=Path, nargs="*", default=[])
    p = sub.add_parser("label")
    p.add_argument("blind", type=Path)
    p.add_argument("out", type=Path)
    p.add_argument("model", choices=["codex", "claude-sonnet-5-5-medium"])
    p.add_argument("--workers", type=int, default=2)
    p = sub.add_parser("merge")
    for name in ("blind", "a", "b", "out"):
        p.add_argument(name, type=Path)
    args = parser.parse_args()
    if args.action == "prepare" and args.limit < 1:
        parser.error("sample limit must be positive")
    return args


if __name__ == "__main__":
    parsed = _parse_args()
    {"prepare": prepare, "label": label, "merge": merge}[parsed.action](parsed)
