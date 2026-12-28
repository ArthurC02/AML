import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path
from typing import NamedTuple

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from stage_sources import STAGE, source

REPO = str(Path(__file__).resolve().parents[2])
DEV = ["dev", "dev2", "v9", "accept", "accept3", "accept4"]
ENTRY = re.compile(r"yield return \(StageBasis\.(\w+), [^;]+\);\s*")
USAGE = (
    "usage: prune.py <llm answers report> <llm answers court> [only=X,Y] [onnx=<dir>] [sets=<dir>]\n"
    "       prune.py --selfcheck\n"
    "       prune.py --dry-run <unit>"
)
COPY_DIRS = ("src", "build", "tests", "tools/Aml.StageEval", "licenses")
COPY_FILES = (
    "Directory.Build.props",
    "Directory.Packages.props",
    "global.json",
    "nuget.config",
    ".editorconfig",
    "THIRD-PARTY-NOTICES.md",
)
EXTRA = {
    "Keyword": (
        "ReportText.cs",
        "(theirs ? Keyword(clause, own) : null)",
        "(theirs && clause is null ? Keyword(clause, own) : null)",
    ),
    "UnderInvestigation": (
        "ReportText.cs",
        "!bystander && UnderInvestigation()",
        "news is null && UnderInvestigation()",
    ),
    "Bystander": (
        "LegalStageReading.cs",
        "var bystander = ruling is { Defendant: false };",
        "var bystander = false;",
    ),
    "Subjectless": (
        "ReportText.cs",
        "(!bystander || (own && mine))",
        "own && (!bystander || mine)",
    ),
}


class Patch(NamedTuple):
    path: Path
    old: str
    new: str


def units(copy):
    required = {"RulingText.cs"} | {f for f, _, _ in EXTRA.values()}
    paths = {f: source(copy, f) for f in sorted(required)}
    files = sorted((p for p in (Path(copy) / STAGE).rglob("*.cs") if p.is_file()), key=lambda p: p.name)
    found = {}
    for path, m in ((p, m) for p in files for m in ENTRY.finditer(p.read_bytes().decode("utf-8"))):
        paths.setdefault(path.name, source(copy, path.name))
        found[m.group(1)] = Patch(path, m.group(0), "if (subjects is null) " + m.group(0))
    for unit, (f, old, new) in EXTRA.items():
        found[unit] = Patch(paths[f], old, new)
    return found


def apply(patch):
    text = patch.path.read_bytes().decode("utf-8")
    if text.count(patch.old) != 1:
        return None
    patch.path.write_bytes(text.replace(patch.old, patch.new).encode("utf-8"))
    return text


def build(proj):
    cmd = ["dotnet", "build", proj, "-c", "Release", "-nologo", "-v", "q", "-p:TreatWarningsAsErrors=false"]
    b = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if b.returncode != 0:
        return "build failed: " + "; ".join(
            sorted({line.strip() for line in b.stdout.splitlines() if " error " in line})[:3]
        )
    return None


def measure(copy, args):
    proj = copy + "tools/Aml.StageEval/Aml.StageEval.csproj"
    if error := build(proj):
        return error
    cmd = ["dotnet", "run", "--no-build", "-c", "Release", "--project", proj, "--", *args, "out=" + copy + "eval-out"]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode != 0:
        return f"evaluator failed (exit {r.returncode})"
    rows = [line.split() for line in r.stdout.splitlines()]
    res = {
        f[0]: (int(f[1]), int(f[2]), int(f[9]), int(f[10]))
        for f in rows
        if len(f) == 11 and f[0] in DEV and all(x.isdigit() for x in f[1:])
    }
    return res if set(res) == set(DEV) else "evaluator printed no table"


def falls(base, now):
    (_, _, d0, r0), (_, _, d1, r1) = base, now
    return d1 > 0 and r1 * d0 < r0 * d1


def verdict(base, now):
    if any(falls(base[s], now[s]) for s in DEV):
        return "precision falls"
    return "no effect" if all(now[s][1:] == base[s][1:] for s in DEV) else "may go"


def report(name, base, now):
    if isinstance(now, str):
        print(f"{name:<22} {now}")
        return
    cells = [
        f"{s} {now[s][2] - base[s][2]:+d}/{now[s][3] - base[s][3]:+d}{'!' if falls(base[s], now[s]) else ''} rules {now[s][1] - base[s][1]:+d}"
        for s in DEV
    ]
    print(f"{name:<22} {verdict(base, now):<16} " + " | ".join(cells), flush=True)


def _expect_error(root, *parts):
    try:
        units(root)
    except SystemExit as error:
        assert all(str(part) in str(error) for part in parts), error
        return
    raise AssertionError(parts)


def _check_temp_tree(tmp, expected):
    folder = Path(tmp) / STAGE
    folder.mkdir(parents=True)
    for path in (p for p in (Path(REPO) / STAGE).rglob("*.cs") if p.is_file()):
        shutil.copyfile(path, folder / path.name)
    assert [(k, p.path.name, p.old, p.new) for k, p in units(tmp).items()] == expected
    moves = (
        ("ReportText.cs", "Rules"),
        ("RulingText.cs", "Rules"),
        ("LegalStageReading.cs", "Rules"),
    )
    for name, sub in moves:
        (folder / sub).mkdir(exist_ok=True)
        (folder / name).rename(folder / sub / name)
    assert [(k, p.path.name, p.old, p.new) for k, p in units(tmp).items()] == expected
    for unit, patch in units(tmp).items():
        original = apply(patch)
        assert original is not None, unit
        patch.path.write_bytes(original.encode("utf-8"))
    report_text, other = folder / "Rules/ReportText.cs", folder / "ReportText.cs"
    shutil.copyfile(report_text, other)
    _expect_error(tmp, "ambiguous", report_text, other)
    other.unlink()
    report_text.unlink()
    _expect_error(tmp, "missing", "ReportText.cs")


def selfcheck():
    expected = [(k, p.path.name, p.old, p.new) for k, p in units(REPO).items()]
    assert {"Keyword", "OrderUnderHeading"} <= {k for k, *_ in expected}
    with tempfile.TemporaryDirectory() as tmp:
        _check_temp_tree(tmp, expected)
    print(f"flat and nested: {len(expected)} units")
    assert falls((10, 0, 10, 10), (10, 0, 11, 10)) and falls((10, 0, 10, 9), (10, 0, 9, 8))
    assert not falls((10, 0, 10, 9), (10, 0, 9, 9)) and not falls((10, 0, 5, 5), (10, 0, 0, 0))
    m = ENTRY.findall(
        "yield return (StageBasis.OrderUnderHeading, Outcome(Order)); yield return (StageBasis.MadeUp, Release ? MadeUp() : null);"
    )
    assert m == ["OrderUnderHeading", "MadeUp"], m
    base = dict.fromkeys(DEV, (10, 4, 8, 7))
    assert verdict(base, dict(base)) == "no effect" and verdict(base, {**base, "v9": (10, 3, 8, 7)}) == "may go"
    assert (
        verdict(base, {**base, "dev": (10, 4, 7, 7)}) == "may go"
        and verdict(base, {**base, "dev": (10, 4, 8, 6)}) == "precision falls"
    )
    print("selfcheck OK")


def _stage_copy(tmp):
    copy = tmp.replace("\\", "/") + "/repo/"
    skip = shutil.ignore_patterns("bin", "obj")
    for d in COPY_DIRS:
        shutil.copytree(REPO + "/" + d, copy + d, ignore=skip)
    for f in (f for f in COPY_FILES if os.path.exists(REPO + "/" + f)):
        shutil.copy(REPO + "/" + f, copy + f)
    return copy


def _run_pruning(copy, todo, args):
    base = measure(copy, args)
    if isinstance(base, str):
        sys.exit("baseline: " + base)
    print(
        "baseline "
        + " | ".join(f"{s} n {base[s][0]} rules {base[s][1]} decided {base[s][2]} right {base[s][3]}" for s in DEV)
    )
    print("per unit, set: DECIDED/RIGHT delta ('!' = unanimous precision falls), rules-alone delta", flush=True)
    for name, patch in todo.items():
        text = apply(patch)
        if text is None:
            report(name, base, f"patch does not apply to {patch.path}")
            continue
        try:
            report(name, base, measure(copy, args))
        finally:
            patch.path.write_bytes(text.encode("utf-8"))


def _parse_argv(argv):
    if argv[:1] == ["--dry-run"]:
        if len(argv) != 2 or not argv[1].isidentifier():
            sys.exit(USAGE)
        return True, [argv[1]], []
    only = next((a[5:].split(",") for a in argv if a.startswith("only=")), None)
    args = [a for a in argv if not a.startswith("only=")]
    if len([a for a in args if "=" not in a]) != 2 or "--heldback" in args:
        sys.exit(USAGE)
    if any(a.startswith("out=") for a in args):
        sys.exit("out= is prune.py's own (a folder in its temporary copy, removed at the end)")
    return False, only, args


def _select_units(todo, only):
    if not only:
        return todo
    if missing := sorted(set(only) - set(todo)):
        sys.exit("no such unit: " + ", ".join(missing) + "; units: " + ", ".join(todo))
    return {k: v for k, v in todo.items() if k in only}


def _dry_run(copy, name, patch):
    if apply(patch) is None:
        sys.exit(f"patch does not apply to {patch.path}")
    if error := build(copy + "tools/Aml.StageEval/Aml.StageEval.csproj"):
        sys.exit(error)
    print(f"dry-run {name} OK")


def main(argv):
    if argv == ["--help"]:
        print(USAGE)
        sys.exit(0)
    if argv == ["--selfcheck"]:
        return selfcheck()
    dry, only, args = _parse_argv(argv)
    tmp = tempfile.mkdtemp(prefix="stage-prune-")
    try:
        copy = _stage_copy(tmp)
        todo = _select_units(units(copy), only)
        if dry:
            _dry_run(copy, only[0], todo[only[0]])
        else:
            _run_pruning(copy, todo, args)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main(sys.argv[1:])
