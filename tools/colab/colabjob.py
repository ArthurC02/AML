import argparse
import hashlib
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tarfile
from typing import NamedTuple

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
from aml_paths import env_dir

HOME = pathlib.Path(env_dir("AML_COLAB_HOME", "colab/home"))
TMPL = pathlib.Path(__file__).resolve().parent
PART = 40 * 1024 * 1024
MILESTONES = r"DONE|FAIL |ONNX_|epoch |saved |versions "


class PackageSpec(NamedTuple):
    extra: list[str]
    alive: str
    milestones: str


def bash():
    if env_bash := os.environ.get("BASH"):
        return env_bash
    if os.name == "nt" and (git := shutil.which("git")):
        found = next(
            (p / "bin" / "bash.exe" for p in pathlib.Path(git).resolve().parents if (p / "bin" / "bash.exe").is_file()),
            None,
        )
        if found:
            return str(found)
    return "bash"


def fill(tmpl, **kw):
    text = (TMPL / tmpl).read_text(encoding="utf-8")
    for k, v in kw.items():
        text = text.replace(f"@{k}@", v)
    assert not re.search(r"@[A-Z]+@", text), tmpl
    return text


def package(job, name, spec):
    job = pathlib.Path(job)
    assert b"\r" not in (job / "run.sh").read_bytes(), "run.sh has CR line ends"
    HOME.mkdir(parents=True, exist_ok=True)
    archive = HOME / f"job{name}.tgz"
    with tarfile.open(archive, "w:gz") as tar:
        tar.add(job, arcname="job" + name)
    data = archive.read_bytes()
    sha = hashlib.sha256(data).hexdigest()
    for old in HOME.glob(f"j{name}.part.*"):
        old.unlink()
    parts = [data[k : k + PART] for k in range(0, len(data), PART)] or [b""]
    for n, chunk in enumerate(parts):
        (HOME / f"j{name}.part.{n:02d}").write_bytes(chunk)
    scripts = {
        "start": fill("start.py.tmpl", NAME=name, SHA=sha),
        "peek": fill("peek.py.tmpl", NAME=name, ALIVE=repr(spec.alive), MILESTONES=repr(spec.milestones)),
        "pack": fill("pack.py.tmpl", NAME=name, EXTRA=repr(spec.extra)),
    }
    for k, content in scripts.items():
        (HOME / f"{k}{name}.py").write_text(content, encoding="utf-8", newline="\n")
    count = sum(1 for p in job.rglob("*") if p.is_file())
    print(f"packaged job{name}: {count} files, {len(data)} bytes, {len(parts)} parts, sha256 {sha}, into {HOME}")


def _check_run_sh(archive, name, report):
    with tarfile.open(archive) as tar:
        try:
            run = tar.extractfile(f"job{name}/run.sh").read()
        except KeyError:
            run = None
    report(run is not None, f"archive holds job{name}/run.sh")
    if run is None:
        return
    report(b"\r" not in run, "run.sh has no CR")
    proc = subprocess.run([bash(), "-n"], input=run, capture_output=True)
    report(proc.returncode == 0, "run.sh passes bash -n " + proc.stderr.decode(errors="replace").strip()[:200])


def _check_script(path, report):
    try:
        compile(path.read_text(encoding="utf-8"), path.name, "exec")
        report(True, "compiles " + path.name)
    except SyntaxError as exc:
        report(False, f"compiles {path.name}: {exc.msg}")


def check(name):
    ok = True

    def report(cond, msg):
        nonlocal ok
        ok &= bool(cond)
        print(("ok   " if cond else "FAIL ") + msg)

    archive = HOME / f"job{name}.tgz"
    sha = hashlib.sha256(archive.read_bytes()).hexdigest()
    parts = sorted(HOME.glob(f"j{name}.part.*"))
    joined = hashlib.sha256(b"".join(p.read_bytes() for p in parts)).hexdigest()
    match = re.search(r"if got != '([0-9a-f]{64})':", (HOME / f"start{name}.py").read_text(encoding="utf-8"))
    report(match and match.group(1) == sha, f"start{name}.py sha equals job{name}.tgz sha")
    report(parts and joined == sha, f"joined parts equal the archive ({len(parts)} parts)")
    _check_run_sh(archive, name, report)
    for k in ("start", "peek", "pack"):
        _check_script(HOME / f"{k}{name}.py", report)
    print("ALL OK" if ok else "CHECK FAILED")
    return ok


def main():
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="cmd", required=True)
    pkg = sub.add_parser("package")
    pkg.add_argument("job")
    pkg.add_argument("name")
    pkg.add_argument(
        "--extra",
        default="",
        help="comma-separated files or folders of the job folder to pack besides log.txt and out/",
    )
    pkg.add_argument("--alive", default="", help="extra pgrep -f patterns, joined with |")
    pkg.add_argument("--milestones", default=MILESTONES, help="regex of log lines peek prints")
    sub.add_parser("check").add_argument("name")
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z0-9_-]+", args.name):
        parser.error("name: letters, digits, _ and - only")
    if args.cmd == "package":
        package(args.job, args.name, PackageSpec([x for x in args.extra.split(",") if x], args.alive, args.milestones))
    else:
        sys.exit(0 if check(args.name) else 1)


if __name__ == "__main__":
    main()
