import argparse
import hashlib
import json
import pathlib
import re
import shutil
import subprocess
import sys

sys.dont_write_bytecode = True
HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parents[1]
sys.path.insert(0, str(REPO / "tools" / "stage-model"))
import gold
import paths

sys.path.insert(0, str(REPO / "tools" / "colab"))
from colabjob import HOME, bash

USAGE = "Build and validate an Ollama inference job, or recheck a job before upload."
PROMPT_FILE = REPO / "src" / "Aml.Infra" / "PublicTextReading" / "Ollama" / "stage-prompt.txt"
JOBS = HERE / "jobs"
SETS = ["dev", "dev2", "v9", "accept", "accept3", "accept4", "v11", "accept5"]
FILES = {
    "run.sh": JOBS / "infer" / "run.sh",
    "infer.py": JOBS / "infer" / "infer.py",
    "inference_log.py": JOBS / "infer" / "inference_log.py",
    "reading_fold.py": REPO / "tools" / "reading_fold.py",
    "prompt.txt": PROMPT_FILE,
}
LONG = 16000
VALUE = re.compile(r"[A-Za-z0-9._:/-]+( [A-Za-z0-9._:/-]+)*")


def sha(b):
    return hashlib.sha256(b).hexdigest()


def source(s):
    return pathlib.Path(gold.COURT + s + ".jsonl" if s in gold.COURT_SETS else gold.REPORT + s + "-stage.jsonl")


def forms(p):
    ms = list(dict.fromkeys(p["mentions"]))
    return [m for m in ms if len(m) >= 2] or ms


def data_line(d):
    persons = [{"id": str(p["id"]), "forms": forms(p)} for p in gold.suspects(d)]
    return (
        json.dumps({"doc": d["doc"], "text": d["text"], "persons": persons}, ensure_ascii=False) + "\n"
        if persons
        else ""
    )


def eval_bytes(s):
    if s == "fresh1":
        return (pathlib.Path(paths.TRAIN) / "measurements/fresh1/fresh1.jsonl").read_bytes()
    with open(source(s), encoding="utf-8") as f:
        return "".join(data_line(json.loads(line)) for line in f).encode("utf-8")


def env_text(env):
    for k, v in env.items():
        assert VALUE.fullmatch(v), f"{k}: letters, digits and ._:/- only"
    return "".join(f"{k}='{v}'\n" for k, v in env.items())


def read_env(path):
    return dict(
        re.fullmatch(r"([A-Z_]+)='([^']*)'", line).groups() for line in path.read_text(encoding="utf-8").splitlines()
    )


def pick_sets(arg):
    if arg is None:
        return list(SETS)
    if arg == "fresh1":
        return ["fresh1"]
    names = [n for n in arg.split(",") if n]
    bad = sorted(set(names) - set(SETS))
    if bad or not names:
        sys.exit(f"--sets: unknown {','.join(bad) or '(none given)'} (known: {','.join(SETS)})")
    held = paths.held(names)
    if held:
        print(
            f"WARNING held-back sets {','.join(held)} in the job: answers for the evaluator's cache only, not opened or scored before the end"
        )
    return [s for s in SETS if s in names]


def job_sets(env):
    return env["SETS"].split() if "SETS" in env else list(SETS)


def build(name, env):
    job = HOME / ("job" + name)
    if job.exists():
        sys.exit(f"{job} exists: pick another name or delete it")
    text = env_text(env)
    src = PROMPT_FILE.read_text(encoding="utf-8")
    assert "{{PERSONS}}" in src and "{{TEXT}}" in src, "stage-prompt.txt lacks a placeholder"
    (job / "data").mkdir(parents=True)
    for f, s in FILES.items():
        shutil.copyfile(s, job / f)
    assert (job / "prompt.txt").read_bytes() == PROMPT_FILE.read_bytes()
    (job / "job.env").write_text(text, encoding="utf-8", newline="\n")
    for s in job_sets(env):
        b = eval_bytes(s)
        (job / "data" / (s + ".jsonl")).write_bytes(b)
        docs = [json.loads(line) for line in b.decode("utf-8").splitlines()]
        print(f"{s}: documents {len(docs)} persons {sum(len(d['persons']) for d in docs)}")


def _check_header(job, record):
    env = read_env(job / "job.env")
    kind, sets = env.get("KIND"), job_sets(env)
    keys = ["KIND", "MODELS", *(["SETS"] if "SETS" in env else [])]
    record(
        kind == "infer" and list(env) == keys and all(VALUE.fullmatch(v) for v in env.values()),
        "job.env: " + " ".join(f"{k}={v}" for k, v in env.items()),
    )
    fresh = kind == "infer" and sets == ["fresh1"]
    suffix = "; held-back " + ",".join(paths.held(sets)) if paths.held(sets) else ""
    record(
        fresh or (sets and sets == [s for s in SETS if s in sets]),
        f"sets {','.join(sets)}: known, unique, in the SETS order{suffix}",
    )
    return kind == "infer" and (fresh or set(sets) <= set(SETS)), sets


def _check_files(job, sets, record):
    want = set(FILES) | {"job.env"} | {f"data/{s}.jsonl" for s in sets}
    have = {p.relative_to(job).as_posix() for p in job.rglob("*") if p.is_file()}
    diff = "" if have == want else f": extra {sorted(have - want)} missing {sorted(want - have)}"
    record(have == want, f"folder holds exactly the expected {len(want)} files{diff}")
    if want - have:
        return False
    for f, s in FILES.items():
        b = (job / f).read_bytes()
        record(b == s.read_bytes(), f"{f} byte-identical to {s.relative_to(REPO).as_posix()}, sha256 {sha(b)}")
    run = (job / "run.sh").read_bytes()
    p = subprocess.run([bash(), "-n"], input=run, capture_output=True, check=False)
    record(
        b"\r" not in run and p.returncode == 0,
        "run.sh has no CR and passes bash -n " + p.stderr.decode(errors="replace").strip()[:200],
    )
    try:
        for name in ("infer.py", "inference_log.py"):
            compile((job / name).read_text(encoding="utf-8"), name, "exec")
    except SyntaxError:
        record(False, "infer.py failed to compile")
    return True


def _check_set_data(job, s, record):
    b = (job / "data" / (s + ".jsonl")).read_bytes()
    docs = [json.loads(line) for line in b.decode("utf-8").splitlines()]
    record(b == eval_bytes(s), f"data/{s}.jsonl byte-identical to the measured rows, sha256 {sha(b)}")
    ks = {k for d in docs for k in d} | {k for d in docs for p in d["persons"] for k in p}
    record(ks == {"doc", "text", "persons", "id", "forms"}, f"{s} keys {' '.join(sorted(ks))}")
    valid = len({d["doc"] for d in docs}) == len(docs) and all(
        d["persons"]
        and len({p["id"] for p in d["persons"]}) == len(d["persons"])
        and all(p["forms"] and isinstance(p["id"], str) for p in d["persons"])
        for d in docs
    )
    calls = sum(len(d["persons"]) for d in docs)
    cut = sum(len(d["text"]) > LONG for d in docs)
    record(valid, f"{s}: documents {len(docs)} persons {calls} (cut by infer.py {cut}), unique ids, forms present")
    return calls, len(docs)


def check(name):
    ok = True

    def record(cond, msg):
        nonlocal ok
        ok &= bool(cond)
        print(("ok   " if cond else "FAIL ") + msg)

    job = HOME / ("job" + name)
    valid_hdr, sets = _check_header(job, record)
    if not valid_hdr or not _check_files(job, sets, record):
        print("CHECK FAILED")
        return False
    totals = [_check_set_data(job, s, record) for s in sets]
    print(
        f"     calls (persons over the {len(sets)} sets) {sum(c for c, _ in totals)}, documents {sum(d for _, d in totals)}"
    )
    print("ALL OK" if ok else "CHECK FAILED")
    return ok


def main():
    a = argparse.ArgumentParser(description=USAGE, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = a.add_subparsers(dest="cmd", required=True)
    i = sub.add_parser("infer")
    i.add_argument("name")
    i.add_argument("--models", default="gemma4:12b-it-q4_K_M")
    i.add_argument("--sets", help="comma-separated measured sets (default all eight): " + ",".join(SETS))
    sub.add_parser("check").add_argument("name")
    args = a.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9_-]+", args.name):
        a.error("name: letters, digits, _ and - only")
    if args.cmd == "infer":
        env = {
            "KIND": "infer",
            "MODELS": " ".join(m for m in args.models.split(",") if m),
            "SETS": " ".join(pick_sets(args.sets)),
        }
        build(args.name, env)
    sys.exit(0 if check(args.name) else 1)


if __name__ == "__main__":
    main()
