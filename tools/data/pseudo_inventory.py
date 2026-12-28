import hashlib
import hmac
import json
import random

from pseudo_shared import CJK, COMMON, COMPOUND, GIVEN_POOL, RARE, trie_regex

_UPPER = "ABCDEFGHIJKLMNOPRSTUVWY"
_LOWER = "abcdefghiklmnoprstuvwy"


def _collect_dict_forms(x, out, parent):
    fs = x.get("mentions", x.get("forms"))
    is_person = parent in ("persons", "people") and fs is not None
    if is_person and (parent == "persons" or str(x.get("role", "")).startswith("PER-")):
        vals = [fs] if isinstance(fs, str) else [f for f in fs if isinstance(f, str)]
        if vals:
            out.append(vals)
    for k, v in x.items():
        person_forms(v, out, k)


def person_forms(x, out, parent=None):
    if isinstance(x, dict):
        _collect_dict_forms(x, out, parent)
    elif isinstance(x, list):
        for v in x:
            person_forms(v, out, parent)


def _inventory_jsonl_line(line, entries):
    if not line.strip():
        return
    try:
        r = json.loads(line)
    except ValueError:
        return
    person_forms(r, entries)
    if isinstance(r, dict) and isinstance(r.get("spans"), list) and isinstance(r.get("text"), str):
        entries += [[r["text"][s:e]] for s, e, lab in r["spans"] if str(lab).startswith("PER")]
    if isinstance(r, dict) and "person" in r and isinstance(r.get("name"), str):
        entries.append([r["name"]])


def _inventory_file(p, entries):
    if p.suffix == ".json":
        try:
            person_forms(json.loads(p.read_text(encoding="utf-8-sig")), entries)
        except ValueError:
            return
    elif p.suffix == ".jsonl":
        with open(p, encoding="utf-8") as f:
            for line in f:
                _inventory_jsonl_line(line, entries)
    elif p.name == "persons.tsv":
        with open(p, encoding="utf-8") as f:
            entries += [line.rstrip("\n").split("\t")[2].split("|") for line in f if line.count("\t") >= 2]


def inventory(files):
    entries = []
    for p in files:
        _inventory_file(p, entries)
    return entries


class Namer:
    def __init__(self, secret, vocab, banned):
        self.secret, self.banned = secret, banned
        self.pool = "".join(c for c in GIVEN_POOL if not vocab or c in vocab)
        self.ban_rx = trie_regex(banned)

    def rng(self, real, k):
        return random.Random(hmac.new(self.secret, f"{real}#{k}".encode(), hashlib.sha256).digest())

    def clean(self, s):
        return s not in self.banned and not self.ban_rx.search(s)

    def _pick_char(self, rng, c):
        if CJK.match(c):
            return rng.choice(self.pool)
        if c.isascii() and c.isalpha():
            return rng.choice(_UPPER if c.isupper() else _LOWER)
        return c

    def draw(self, real, ok=lambda _s: True):
        for k in range(500):
            rng = self.rng(real, k)
            s = "".join(self._pick_char(rng, c) for c in real)
            if s != real and self.clean(s) and ok(s):
                return s
        raise SystemExit("no pseudonym found within 500 draws (counts only: one form)")


def surname_of(b):
    return b[:2] if b[:2] in COMPOUND and len(b) >= 3 else b[0]


def lead(f):
    return f[:2] if f[:2] in COMPOUND else f[0] if f and (f[0] in COMMON or f[0] in RARE) else ""


def is_name_like(f):
    return 2 <= len(f) <= 4 and all(CJK.match(c) for c in f) and (f[:2] in COMPOUND or f[0] in COMMON or f[0] in RARE)
