import argparse
import collections
import json
import pathlib
import secrets
import sys
from dataclasses import dataclass, field

sys.dont_write_bytecode = True
HERE = pathlib.Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE.parent)]
import bundle
from pseudo_map import build_map, inventory
from pseudo_replace import Replacer, fix_events
from pseudo_residual import Ner, cue_names, residual_raw
from pseudo_shared import PSEUDO, TEXT_SUFFIXES, common_surnames, raw_files, raw_index

__all__ = ["common_surnames", "main"]


def _parse_args():
    parser = argparse.ArgumentParser(description="Create a pseudonymised copy of a data bundle.")
    parser.add_argument("original")
    parser.add_argument("dest")
    parser.add_argument("--map", required=True)
    parser.add_argument("--ner")
    parser.add_argument("--sample", type=int, default=120)
    parser.add_argument("--extend", action="store_true")
    parser.add_argument("--seed")
    return parser.parse_args()


def _validate_paths(x):
    root, dest, mp = (pathlib.Path(v).resolve() for v in (x.original, x.dest, x.map))
    if root not in mp.parents:
        sys.exit("--map must lie inside the original root (it is encrypted with it)")
    if dest == root or root in dest.parents or dest in root.parents:
        sys.exit("dest and original must be separate folders")
    if dest.exists():
        sys.exit("dest exists")
    return root, dest, mp


@dataclass
class BundleCopier:
    root: pathlib.Path
    dest: pathlib.Path
    raw: dict
    rep: Replacer
    fixed: collections.Counter = field(default_factory=collections.Counter)

    def copy(self, f):
        if bundle.ORIGINAL_ONLY.fullmatch(f["path"]):
            return 0
        p, out = self.root / f["path"], self.dest / f["path"]
        out.parent.mkdir(parents=True, exist_ok=True)
        if p.suffix not in TEXT_SUFFIXES or bundle.is_model(f["path"]):
            out.write_bytes(p.read_bytes())
            return 0
        t, js = p.read_bytes().decode("utf-8"), p.suffix in (".json", ".jsonl")
        r = self.rep.text(t, js)
        assert len(r) == len(t) or js, "length changed"
        if p.suffix == ".json" and f["path"].startswith("aml-data/labels/") and '"events"' in t:
            r = fix_events(t, r, self.raw, self.rep, self.fixed)
        out.write_bytes(r.encode("utf-8"))
        return int(r != t)


def _extend_inventory(entries, raws, secret, vocab, x):  # noqa: PLR0913
    base, _ = build_map(entries, secret, vocab)
    rp = Replacer(base)
    ner = Ner(x.ner) if x.ner else None
    for k, v in residual_raw([rp.plain(r) for r in raws], base, ner, x.sample).items():
        print(f"residual before --extend, {k}: {v}")
    extra = [[r[s:e]] for r in raws for s, e in cue_names(r)]
    print(f"inventory: cue-detector names added {len(extra)} (distinct {len({e[0] for e in extra})})")
    return entries + extra


def _write_outputs(dest, mp, secret, tables):  # noqa: PLR0913
    m2 = bundle.manifest(dest, pseudonymised=True, note="pseudonymised copy of a bundle (pseudonymise.py)")
    (dest / "README.txt").write_text(bundle.README.format(kind="pseudonymised", warning=PSEUDO), encoding="utf-8")
    payload = {
        "format": 1,
        "warning": "real names: keep inside the encrypted original only",
        "secret": secret.hex(),
        "surnames": tables["S"],
        "given": tables["G"],
        "map": tables["map"],
        "latin": tables["latin"],
    }
    mp.write_text(json.dumps(payload, ensure_ascii=False, indent=1), encoding="utf-8")
    assert not (dest / mp.name).exists()
    return m2


def _report_residual(dest, m2, tables, ner, x):  # noqa: PLR0913
    label = " after --extend" if x.extend else ""
    raws = [p.read_text(encoding="utf-8-sig") for p in raw_files(dest, m2)]
    for k, v in residual_raw(raws, tables, ner, x.sample).items():
        print(f"residual{label}, {k}: {v}")
    print("map written inside the original root; dest holds no map")


def _load_inputs(x, root):
    with open(root / "MANIFEST.json", encoding="utf-8") as f:
        m = json.load(f)
    if m.get("pseudonymised"):
        sys.exit("the source is already pseudonymised")
    entries = inventory([root / f["path"] for f in m["files"]])
    print(f"inventory: person entries {len(entries)}")
    ner = Ner(x.ner) if x.ner else None
    vf = root / "aml-train/models/bert-base-chinese/vocab.txt"
    vocab = set(vf.read_text(encoding="utf-8").split("\n")) if vf.exists() else set()
    secret = bytes.fromhex(x.seed) if x.seed else secrets.token_bytes(32)
    return m, entries, ner, vocab, secret


def main():
    x = _parse_args()
    root, dest, mp = _validate_paths(x)
    m, entries, ner, vocab, secret = _load_inputs(x, root)
    if x.extend:
        raws = [p.read_text(encoding="utf-8-sig") for p in raw_files(root, m)]
        entries = _extend_inventory(entries, raws, secret, vocab, x)
    tables, c = build_map(entries, secret, vocab)
    print("map:", dict(c))
    copier = BundleCopier(root, dest, raw_index(root, m), Replacer(tables, check=True))
    changed = sum(copier.copy(f) for f in m["files"])
    print("label events re-cut from their document's pseudonymised text:", dict(copier.fixed))
    m2 = _write_outputs(dest, mp, secret, tables)
    print(f"files {len(m2['files'])}, changed {changed}")
    left = copier.rep.res.pop("left unreplaced", 0)
    print(
        f"residual: inventory forms left unreplaced {left} | real-form strings that are pseudonym text: {dict(copier.rep.res)}"
    )
    _report_residual(dest, m2, tables, ner, x)


if __name__ == "__main__":
    main()
