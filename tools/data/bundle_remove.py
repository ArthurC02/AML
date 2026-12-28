import collections
import hashlib
import json
import pathlib
import re

from bundle_meta import TEXT, manifest


def _drop_list(items, doc):
    out, changed = [], False
    for v in items:
        if v == doc or (isinstance(v, dict) and v.get("doc") == doc):
            changed = True
            continue
        v2, c2 = _drop(v, doc)
        out.append(v2)
        changed |= c2
    return out, changed


def _drop_dict(mapping, doc):
    out, changed = {}, False
    for k, v in mapping.items():
        if k == doc:
            changed = True
            continue
        v2, c2 = _drop(v, doc)
        out[k] = v2
        changed |= c2
    return out, changed


def _drop(x, doc):
    if isinstance(x, list):
        return _drop_list(x, doc)
    if isinstance(x, dict):
        return _drop_dict(x, doc)
    return x, False


def _strings(x):
    if isinstance(x, str):
        return x
    if isinstance(x, list):
        return "\n".join(_strings(v) for v in x)
    if isinstance(x, dict):
        return "\n".join(_strings(v) for v in x.values())
    return ""


def _all_text(p):
    t = p.read_text(encoding="utf-8-sig", errors="replace")
    if p.suffix == ".json":
        try:
            return _strings(json.loads(t))
        except ValueError:
            return t
    if p.suffix == ".jsonl":
        try:
            return "\n".join(_strings(json.loads(line)) for line in t.splitlines() if line.strip())
        except ValueError:
            return t
    return t


def _write_like(p, s, like):
    if like.endswith(b"\n") and not s.endswith("\n"):
        s += "\n"
    if b"\r\n" in like:
        s = s.replace("\n", "\r\n")
    p.write_text(s, encoding="utf-8-sig" if like.startswith(b"\xef\xbb\xbf") else "utf-8", newline="")


def _jsonl_texts(files, doc):
    marker = f'"{doc}"'
    out = []
    for p in (q for q in files if q.suffix == ".jsonl"):
        with open(p, encoding="utf-8") as f:
            rows = (json.loads(line) for line in f if marker in line)
            out += [r["text"] for r in rows if r.get("doc") == doc and isinstance(r.get("text"), str)]
    return out


def _pieces_for_text(t):
    if len(t) >= 400:
        mid = len(t) // 2
        return [t[100:300], t[mid - 100 : mid + 100]]
    return [t] if len(t) >= 50 else []


def _unique_pieces(files, doc, own):
    texts = [p.read_text(encoding="utf-8-sig") for p in own if p.name.endswith(".txt")]
    texts += _jsonl_texts(files, doc)
    pieces = {x for t in texts for x in _pieces_for_text(t)}
    for p in (q for q in files if q.suffix == ".jsonl"):
        if not pieces:
            break
        pieces = _prune_pieces(p, doc, pieces)
    return pieces


def _prune_pieces(p, doc, pieces):
    with open(p, encoding="utf-8") as f:
        for line in f:
            r = json.loads(line) if line.strip() else {}
            if isinstance(r, dict) and r.get("doc") not in (None, doc):
                hay = _strings(r)
                pieces = {x for x in pieces if x not in hay}
    return pieces


def _row_matches(line, doc, pieces):
    r = json.loads(line) if line.strip() else {}
    if isinstance(r, dict) and "doc" in r:
        return r.get("doc") == doc
    if isinstance(r, dict) and r.get("id") == doc:
        return True
    return bool(pieces) and any(x in _strings(r) for x in pieces)


def _rewrite_jsonl(p, doc, pieces, c):  # noqa: PLR0913
    with open(p, encoding="utf-8", newline="") as f:
        lines = f.readlines()
    keep = [line for line in lines if not _row_matches(line, doc, pieces)]
    dropped = len(lines) - len(keep)
    if not dropped:
        return
    with open(p, "w", encoding="utf-8", newline="") as f:
        f.write("".join(keep))
    c["jsonl lines dropped"] += dropped
    c["jsonl files changed"] += 1


def _rewrite_json(p, doc, c):
    raw = p.read_text(encoding="utf-8-sig")
    if doc not in raw:
        return
    j, changed = _drop(json.loads(raw), doc)
    if not changed:
        return
    _write_like(p, json.dumps(j, ensure_ascii=False, indent=1 if "\n " in raw else None), p.read_bytes())
    c["json files changed"] += 1


def _rewrite_tsv(p, doc, c):
    with open(p, encoding="utf-8", newline="") as f:
        lines = f.readlines()
    keep = [line for line in lines if line.split("\t")[0] != doc]
    if len(keep) == len(lines):
        return
    with open(p, "w", encoding="utf-8", newline="") as f:
        f.write("".join(keep))
    c["tsv lines dropped"] += len(lines) - len(keep)


def _rewrite_file(p, doc, pieces, c):  # noqa: PLR0913
    if p.suffix == ".jsonl":
        _rewrite_jsonl(p, doc, pieces, c)
    elif p.suffix == ".json":
        _rewrite_json(p, doc, c)
    elif p.suffix == ".tsv":
        _rewrite_tsv(p, doc, c)


def _drop_unused_map(root, files, c):
    mp = root / "PSEUDONYM-MAP.json"
    if not mp.exists():
        return
    with open(mp, encoding="utf-8") as f:
        mm = json.load(f)
    body = "".join(_all_text(p) for p in files if p.exists() and p.suffix in TEXT)
    gone = [k for k in mm["map"] if k not in body]
    for k in gone:
        del mm["map"][k]
    _write_like(mp, json.dumps(mm, ensure_ascii=False, indent=1), mp.read_bytes())
    c["map entries dropped"] += len(gone)


def _finish_remove(root, doc, m, files, c):  # noqa: PLR0913
    like_manifest = (root / "MANIFEST.json").read_bytes()
    left = [
        p
        for p in files
        if p.exists() and p.suffix in TEXT and doc in p.read_text(encoding="utf-8-sig", errors="replace")
    ]
    if left:
        c["files still naming the id (not edited)"] = len(left)
    _drop_unused_map(root, files, c)
    m2 = manifest(root, m["pseudonymised"], m.get("note", ""))
    m2["removed"] = [*m.get("removed", []), hashlib.sha256(doc.encode()).hexdigest()]
    _write_like(root / "MANIFEST.json", json.dumps(m2, ensure_ascii=False, indent=1) + "\n", like_manifest)
    print("removed 1 document:", dict(c))
    if left:
        print(
            f"NOT FULLY REMOVED: {len(left)} file(s) still name the id; check them by hand (tools/data/README.md, Remove)"
        )


def remove(doc, root):
    if not re.fullmatch(r"[A-Za-z0-9_.-]+", doc):
        raise SystemExit("not a document id")
    root = pathlib.Path(root)
    with open(root / "MANIFEST.json", encoding="utf-8") as f:
        m = json.load(f)
    files = [root / f["path"] for f in m["files"]]
    own = [p for p in files if p.name.split(".")[0] == doc]
    pieces = _unique_pieces(files, doc, own)
    c = collections.Counter()
    for p in own:
        p.unlink()
        c["files deleted"] += 1
    for p in (q for q in files if q not in own):
        _rewrite_file(p, doc, pieces, c)
    _finish_remove(root, doc, m, files, c)
    return c
