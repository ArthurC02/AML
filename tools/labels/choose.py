import glob
import json
import os
import random
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "stage-model"))
import paths

USAGE = """Choose the documents of a new label round -> labels/<round>/batches.json.
usage: choose.py <round> <n> <seed> [candidates.txt] [batches=4]
"""


def _read_lines(path):
    with open(path, encoding="utf-8") as f:
        return [line.strip() for line in f if line.strip()]


def _read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def _batch_ids():
    files = glob.glob(paths.LABELS + "**/batches.json", recursive=True)
    loaded = (_read_json(f) for f in files)
    return {d for data in loaded for b in data if isinstance(b, list) for d in b if isinstance(d, str)}


def _jsonl_doc_ids():
    files = glob.glob(paths.COURT + "*.jsonl") + glob.glob(paths.REPORT + "*.jsonl")
    return {json.loads(line)["doc"] for f in files for line in _read_lines(f)}


def taken():
    ids = {os.path.basename(f)[:-5] for f in glob.glob(paths.LABELS + "**/jy-*.json", recursive=True)}
    ids |= _batch_ids()
    tsv_files = glob.glob(paths.LABELS + "**/persons.tsv", recursive=True)
    ids |= {line.split("\t")[0] for f in tsv_files for line in _read_lines(f)}
    return ids | _jsonl_doc_ids()


def batches(docs, k):
    s = sorted(docs)
    return [s[i::k] for i in range(k)]


def _pool(argv):
    if len(argv) == 4:
        return _read_lines(argv[3])
    return [os.path.basename(f)[:-9] for f in glob.glob(paths.COURT_RAW + "jy-*.main.txt")]


def main(argv):
    if argv == ["--selfcheck"]:
        assert batches(["d3", "d1", "d2", "d5", "d4"], 2) == [["d1", "d3", "d5"], ["d2", "d4"]]
        return print("selfcheck OK")
    k = next((int(a[8:]) for a in argv if a.startswith("batches=")), 4)
    argv = [a for a in argv if not a.startswith("batches=")]
    if len(argv) not in (3, 4):
        sys.exit(USAGE)
    out = paths.LABELS + argv[0] + "/batches.json"
    if os.path.exists(out):
        sys.exit("exists: " + out)
    pool = _pool(argv)
    free = sorted(set(pool) - taken())
    docs = random.Random(int(argv[2])).sample(free, min(int(argv[1]), len(free)))
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(batches(docs, k), f)
    print("candidates", len(pool), "free", len(free), "chosen", len(docs), "batches", k, "left", len(free) - len(docs))


if __name__ == "__main__":
    main(sys.argv[1:])
