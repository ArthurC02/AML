"""Build and validate an Ollama inference job, or recheck a job before upload."""
import argparse, hashlib, json, pathlib, re, shutil, subprocess, sys
sys.dont_write_bytecode = True  # no __pycache__ in the repo folders it imports from
HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parents[1]
sys.path.insert(0, str(REPO / "tools" / "stage-model"))  # python -I leaves script folders off the path
import gold, paths
sys.path.insert(0, str(REPO / "tools" / "colab"))
from colabjob import HOME, bash

PROMPT_FILE = REPO / "src" / "Aml.Infra" / "Models" / "stage-prompt.txt"  # the runtime prompt, as measured
JOBS = HERE / "jobs"
# infer.py's order: the six development sets, then the held-back v11 and accept5 (computed, never looked at)
SETS = ["dev", "dev2", "v9", "accept", "accept3", "accept4", "v11", "accept5"]

FILES = {"run.sh": JOBS / "infer" / "run.sh", "infer.py": JOBS / "infer" / "infer.py",
         "reading_fold.py": REPO / "tools" / "reading_fold.py", "prompt.txt": PROMPT_FILE}
LONG = 16000  # truncation threshold in the runtime prompt
VALUE = re.compile(r"[A-Za-z0-9._:/-]+( [A-Za-z0-9._:/-]+)*")  # nothing the shell would expand
sha = lambda b: hashlib.sha256(b).hexdigest()


def source(s):
    """The measured file of set s (the evaluator's reference documents)."""
    return pathlib.Path(gold.COURT + s + ".jsonl" if s in gold.COURT_SETS else gold.REPORT + s + "-stage.jsonl")


def forms(p):
    """A suspect's distinct mentions of 2+ characters in first-occurrence order (all mentions if none is that long)."""
    ms = list(dict.fromkeys(p["mentions"])); long = [m for m in ms if len(m) >= 2]
    return long or ms


def data_line(d):
    """One infer.py input line for a measured document: {doc, text, persons: [{id, forms}]}; '' without a suspect.
    No stage, label or event goes in."""
    persons = [{"id": str(p["id"]), "forms": forms(p)} for p in gold.suspects(d)]
    return json.dumps({"doc": d["doc"], "text": d["text"], "persons": persons}, ensure_ascii=False) + "\n" if persons else ""


def eval_bytes(s):
    if s == "fresh1":
        return (pathlib.Path(paths.TRAIN) / "measurements/fresh1/fresh1.jsonl").read_bytes()
    return "".join(data_line(json.loads(l)) for l in open(source(s), encoding="utf-8")).encode("utf-8")

def env_text(env):
    for k, v in env.items(): assert VALUE.fullmatch(v), "%s: letters, digits and ._:/- only" % k
    return "".join("%s='%s'\n" % kv for kv in env.items())


def read_env(path):
    return dict(re.fullmatch(r"([A-Z_]+)='([^']*)'", l).groups() for l in path.read_text(encoding="utf-8").splitlines())


def pick_sets(arg):
    """--sets a,b as known set names in the SETS order; None: all eight. Unknown names exit; held-back ones warn."""
    if arg is None: return list(SETS)
    if arg == "fresh1": return ["fresh1"]
    names = [n for n in arg.split(",") if n]
    bad = sorted(set(names) - set(SETS))
    if bad or not names: sys.exit("--sets: unknown %s (known: %s)" % (",".join(bad) or "(none given)", ",".join(SETS)))
    held = paths.held(names)
    if held: print("WARNING held-back sets %s in the job: answers for the evaluator's cache only, not opened or scored before the end" % ",".join(held))
    return [s for s in SETS if s in names]


def job_sets(env):
    """The sets a job answers: SETS in job.env, all eight when absent (older inference jobs)."""
    return env["SETS"].split() if "SETS" in env else list(SETS)


def build(name, env):
    J = HOME / ("job" + name)
    if J.exists(): sys.exit("%s exists: pick another name or delete it" % J)
    text = env_text(env); src = PROMPT_FILE.read_text(encoding="utf-8")
    assert "{{PERSONS}}" in src and "{{TEXT}}" in src, "stage-prompt.txt lacks a placeholder"
    (J / "data").mkdir(parents=True)
    for f, s in FILES.items(): shutil.copyfile(s, J / f)
    assert (J / "prompt.txt").read_bytes() == PROMPT_FILE.read_bytes()
    (J / "job.env").write_text(text, encoding="utf-8", newline="\n")
    for s in job_sets(env):
        b = eval_bytes(s); (J / "data" / (s + ".jsonl")).write_bytes(b)
        docs = [json.loads(l) for l in b.decode("utf-8").splitlines()]
        print("%s: documents %d persons %d" % (s, len(docs), sum(len(d["persons"]) for d in docs)))


def check(name):
    ok = True
    def c(cond, msg):
        nonlocal ok; ok &= bool(cond); print(("ok   " if cond else "FAIL ") + msg)
    J = HOME / ("job" + name)
    env = read_env(J / "job.env"); kind = env.get("KIND"); sets = job_sets(env)
    keys = ["KIND", "MODELS"] + (["SETS"] if "SETS" in env else [])
    c(kind == "infer" and list(env) == keys and all(VALUE.fullmatch(v) for v in env.values()), "job.env: " + " ".join("%s=%s" % kv for kv in env.items()))
    fresh = kind == "infer" and sets == ["fresh1"]
    c(fresh or (sets and sets == [s for s in SETS if s in sets]), "sets %s: known, unique, in the SETS order%s"
      % (",".join(sets), "; held-back " + ",".join(paths.held(sets)) if paths.held(sets) else ""))
    if kind != "infer" or (not fresh and not set(sets) <= set(SETS)): print("CHECK FAILED"); return False
    want = set(FILES) | {"job.env"} | {"data/%s.jsonl" % s for s in sets}
    have = {p.relative_to(J).as_posix() for p in J.rglob("*") if p.is_file()}
    c(have == want, "folder holds exactly the expected %d files%s" % (len(want), "" if have == want else ": extra %s missing %s" % (sorted(have - want), sorted(want - have))))
    if want - have:
        print("CHECK FAILED"); return False
    for f, s in FILES.items():
        b = (J / f).read_bytes(); c(b == s.read_bytes(), "%s byte-identical to %s, sha256 %s" % (f, s.relative_to(REPO).as_posix(), sha(b)))
    run = (J / "run.sh").read_bytes(); p = subprocess.run([bash(), "-n"], input=run, capture_output=True)
    c(b"\r" not in run and p.returncode == 0, "run.sh has no CR and passes bash -n " + p.stderr.decode(errors="replace").strip()[:200])

    try:
        compile((J / "infer.py").read_text(encoding="utf-8"), "infer.py", "exec")
    except SyntaxError:
        c(False, "infer.py failed to compile")

    documents, calls = 0, 0
    for s in sets:
        b = (J / "data" / (s + ".jsonl")).read_bytes(); docs = [json.loads(l) for l in b.decode("utf-8").splitlines()]; documents += len(docs)
        c(b == eval_bytes(s), "data/%s.jsonl byte-identical to the measured rows, sha256 %s" % (s, sha(b)))
        ks = {k for d in docs for k in d} | {k for d in docs for p in d["persons"] for k in p}
        c(ks == {"doc", "text", "persons", "id", "forms"}, "%s keys %s" % (s, " ".join(sorted(ks))))
        c(len({d["doc"] for d in docs}) == len(docs) and all(d["persons"] and len({p["id"] for p in d["persons"]}) == len(d["persons"])
                                                            and all(p["forms"] and isinstance(p["id"], str) for p in d["persons"]) for d in docs),
          "%s: documents %d persons %d (cut by infer.py %d), unique ids, forms present"
          % (s, len(docs), sum(len(d["persons"]) for d in docs), sum(len(d["text"]) > LONG for d in docs)))
        calls += sum(len(d["persons"]) for d in docs)
    print("     calls (persons over the %d sets) %d, documents %d" % (len(sets), calls, documents))

    print("ALL OK" if ok else "CHECK FAILED")
    return ok


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = a.add_subparsers(dest="cmd", required=True)
    i = sub.add_parser("infer"); i.add_argument("name"); i.add_argument("--models", default="gemma4:12b-it-q4_K_M")
    i.add_argument("--sets", help="comma-separated measured sets (default all eight): " + ",".join(SETS))
    k = sub.add_parser("check"); k.add_argument("name")
    args = a.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9_-]+", args.name): a.error("name: letters, digits, _ and - only")
    if args.cmd == "infer":
        env = {"KIND": "infer", "MODELS": " ".join(m for m in args.models.split(",") if m), "SETS": " ".join(pick_sets(args.sets))}
        build(args.name, env)
    sys.exit(0 if check(args.name) else 1)


if __name__ == "__main__":
    main()
