import json
import os
import pathlib
import re
import shutil
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from bundle_meta import (
    CLOSURE,
    META,
    MODELS,
    ORIGINAL_ONLY,
    README,
    ROOTS,
    SENSITIVE,
    WEIGHTS,
    classify,
    counts,
    is_held,
    is_model,
    manifest,
    sha,
    sources,
    summary,
)
from bundle_remove import remove

__all__ = [
    "CLOSURE",
    "META",
    "MODELS",
    "ORIGINAL_ONLY",
    "README",
    "ROOTS",
    "SENSITIVE",
    "WEIGHTS",
    "build",
    "classify",
    "closure",
    "counts",
    "is_held",
    "is_model",
    "manifest",
    "remove",
    "sha",
    "sources",
    "summary",
    "verify",
]

USAGE = """usage: bundle.py build <dest>
       bundle.py verify <root>
       bundle.py remove <doc id> <root>"""


def _walk_entry(src, root, folder, pat, out):  # noqa: PLR0913
    rx = re.compile(pat)
    base = pathlib.Path(src[root]) / folder
    for dp, dn, fn in os.walk(base):
        dn[:] = [d for d in dn if d != "__pycache__" and ".bak-" not in d]
        for f in fn:
            p = pathlib.Path(dp) / f
            inner = p.relative_to(base).as_posix()
            rel = (folder + "/" + inner).lstrip("/")
            if rx.fullmatch(inner) and (is_model(root + "/" + rel) or not WEIGHTS.fullmatch(f)) and ".bak-" not in rel:
                out[(root, rel)] = p


def closure(src):
    out = {}
    for root, folder, pat in CLOSURE:
        _walk_entry(src, root, folder, pat, out)
    return out


def build(dest):
    dest = pathlib.Path(dest)
    if dest.exists():
        sys.exit(f"{dest} exists")
    files = closure(sources())
    for need in (*MODELS, "aml-eval/"):
        if not any((r + "/" + rel).startswith(need) for r, rel in files):
            print(f"MISSING (not in this bundle): {need}")
    for (root, rel), p in sorted(files.items()):
        out = dest / root / rel
        out.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(p, out)
    m = manifest(dest, note="built from AML_DATA / AML_TRAIN")
    (dest / "README.txt").write_text(README.format(kind="original", warning=SENSITIVE), encoding="utf-8")
    summary(m)


def _count_mismatches(root, want, have):
    return sum(
        (root / k).stat().st_size != want[k]["size"] or sha(root / k) != want[k]["sha256"]
        for k in sorted(set(want) & have)
    )


def verify(root):
    root = pathlib.Path(root)
    with open(root / "MANIFEST.json", encoding="utf-8") as f:
        m = json.load(f)
    want = {f["path"]: f for f in m["files"]}
    have = {p.relative_to(root).as_posix() for r in ROOTS for p in (root / r).rglob("*") if p.is_file()}
    extra, missing = have - set(want), set(want) - have
    top = {p.name for p in root.iterdir() if p.is_file()}
    stray = (top - META - {"MANIFEST.json"}) | ({p.name for p in root.iterdir() if p.is_dir()} - set(ROOTS))
    mapped = "PSEUDONYM-MAP.json" in top
    bad = _count_mismatches(root, want, have)
    print(
        f"files {len(want)} | sha mismatches {bad} | missing {len(missing)} | extra {len(extra)} "
        f"| stray top-level entries {len(stray)} | pseudonymised {m['pseudonymised']} | map file present {mapped}"
    )
    leak = m["pseudonymised"] and mapped
    if leak:
        print("FAIL: a pseudonymised root must not hold the map")
    ok = not (bad or missing or extra or stray or leak)
    print("VERIFY OK" if ok else "VERIFY FAILED")
    return ok


def main(argv):
    if len(argv) == 2 and argv[0] == "build":
        build(argv[1])
    elif len(argv) == 2 and argv[0] == "verify":
        sys.exit(0 if verify(argv[1]) else 1)
    elif len(argv) == 3 and argv[0] == "remove":
        remove(argv[1], argv[2])
    else:
        sys.exit(USAGE)


if __name__ == "__main__":
    main(sys.argv[1:])
