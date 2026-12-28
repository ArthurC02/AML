import collections
import hashlib
import hmac
import random
import re
from dataclasses import dataclass, field

from pseudo_inventory import Namer, inventory, is_name_like, lead, person_forms, surname_of
from pseudo_shared import CJK, COMMON, COMPOUND, GENERIC, GENERIC_MASK, LATIN_STOP, MASKS, RARE, SUFFIX, trie_regex

from label_text import normalise

__all__ = ["Namer", "build_map", "inventory", "is_name_like", "lead", "person_forms", "surname_of"]


def _normalise_entries(entries):
    return sorted(
        {tuple(dict.fromkeys(g for f in e for g in (f, normalise(f)) if len(g) >= 2)) for e in entries} - {()}
    )


def _pick_bases(entries):
    flat = [f for e in entries for f in e]
    long_b = {
        f for f in flat if is_name_like(f) and len(f) >= 3 and not all(ch in SUFFIX for ch in f[len(surname_of(f)) :])
    }
    givens = {b[len(surname_of(b)) :] for b in long_b}
    two_b = {f for f in flat if is_name_like(f) and len(f) == 2 and f[1] not in SUFFIX and f not in givens}
    return long_b | two_b


def _break_fixed(real, img):
    for _ in range(100):
        fixed = [i for i, r in enumerate(real) if img[i] == r]
        if not fixed or len(real) == 1:
            break
        for i in fixed:
            j = (i + 1) % len(real)
            img[i], img[j] = img[j], img[i]


def _map_surnames(surn, secret):
    mapping = {}
    for group in (list(COMMON), list(RARE), COMPOUND):
        real = sorted(s for s in surn if s in group)
        if not real:
            continue
        rng = random.Random(hmac.new(secret, f"surnames {len(group)}".encode(), hashlib.sha256).digest())
        free, used = [s for s in group if s not in real], list(real)
        rng.shuffle(free)
        rng.shuffle(used)
        img = (free + used)[: len(real)]
        _break_fixed(real, img)
        mapping.update(zip(real, img, strict=True))
    return mapping


def _map_givens(bases, surnames, nm):
    users = collections.defaultdict(set)
    for b in bases:
        users[b[len(surname_of(b)) :]].add(surname_of(b))
    givens, used = {}, set()
    for g in sorted(users):
        givens[g] = nm.draw(
            g,
            lambda s, g=g: (
                (len(s) < 2 or s not in used)
                and all(nm.clean(surnames[x] + s) and surnames[x] + s not in used for x in users[g])
            ),
        )
        used.update([givens[g]] * (len(g) >= 2) + [surnames[x] + givens[g] for x in users[g]])
    return givens, used


def _add_structural(mapping, surnames):
    structural = set()
    for s, v in surnames.items():
        if v == s:
            continue
        if len(s) >= 2:
            mapping.setdefault(s, v)
            structural.add(s)
        masks = GENERIC_MASK if s in COMMON or len(s) == 2 else GENERIC_MASK[:5]
        for m in masks:
            mapping.setdefault(s + m, v + m)
            structural.add(s + m)
    return structural


def _map_latin(f, latin):
    for t in re.findall(r"[A-Za-z]+", f):
        if len(t) >= 3 and t.lower() not in LATIN_STOP and not t.islower():
            latin.setdefault(t, None)


@dataclass
class MapBuilder:
    mapping: dict
    surnames: dict
    structural: set
    known: re.Pattern
    shared: object
    nm: Namer
    used: set
    c: collections.Counter
    latin: dict = field(default_factory=dict)

    def _match_derived(self, f, eb):
        if b := next((b for b in eb if f in b), None):
            self.mapping[f] = self.mapping[b][b.find(f) : b.find(f) + len(f)]
            self.c["form inside a full name"] += 1
            return True
        sur = lead(f)
        if (
            sur
            and self.surnames.get(sur, sur) != sur
            and len(f) > len(sur)
            and all(ch in SUFFIX for ch in f[len(sur) :])
        ):
            self.mapping[f] = self.surnames[sur] + f[len(sur) :]
            self.structural.add(f)
            self.c["surname + suffix"] += 1
            return True
        if b := next(
            (b for b in eb if len(b) == len(f) and all(x == y or x in MASKS for x, y in zip(f, b, strict=True))), None
        ):
            self.mapping[f] = "".join(x if x in MASKS else self.mapping[b][i] for i, x in enumerate(f))
            self.c["partly masked"] += 1
            return True
        return False

    def map_other(self, f, eb):
        if f in self.mapping or self._match_derived(f, eb):
            return
        if self.known.search(f):
            self.c["holds a mapped form (replaced inside)"] += 1
        elif re.search(r"[A-Za-z]", f):
            _map_latin(f, self.latin)
            self.c["latin"] += 1
        elif any(w in f for w in GENERIC) or self.shared(f) or len(CJK.findall(f)) < 2:
            self.c["left: role word, shared or too short"] += 1
        else:
            self.mapping[f] = self.nm.draw(f, lambda s: s not in self.used)
            self.used.add(self.mapping[f])
            self.c["alias"] += 1

    def finish(self, banned):
        toks = set(self.latin)
        for t in sorted(self.latin):
            self.latin[t] = self.nm.draw(
                t, lambda s: s not in toks and s.lower() not in LATIN_STOP and s not in self.latin.values()
            )
        for k in list(self.mapping):
            nk = normalise(k)
            if nk == k:
                continue
            self.mapping.setdefault(nk, self.mapping[k])
            if k in self.structural:
                self.structural.add(nk)
        assert all(len(k) == len(v) and k != v for k, v in self.mapping.items()), "a pseudonym of another length"
        self.c["latin tokens"] = len(self.latin)
        self.c["forms mapped"] = len(self.mapping)
        self.c["non-surname pseudonyms equal to a real form"] = sum(
            v in banned for k, v in self.mapping.items() if k not in self.structural
        )
        owner = collections.defaultdict(set)
        for k, v in self.mapping.items():
            owner[v].add(normalise(k))
        self.c["pseudonyms shared by two real forms"] = sum(len(o) > 1 for o in owner.values())


def _build_owners(entries, bases):
    owners = collections.defaultdict(list)
    for e in entries:
        for f in e:
            owners[f].append(frozenset(x for x in e if x in bases))
    return lambda f: len(set(owners[f])) > 1 or (len(owners[f]) >= 4 and not any(owners[f]))


def _seed_tables(entries, bases, secret, nm, c):  # noqa: PLR0913
    surn = {surname_of(b) for b in bases} | {
        s for e in entries for f in e if (s := lead(f)) and len(f) > len(s) and all(ch in SUFFIX for ch in f[len(s) :])
    }
    surnames = _map_surnames(surn, secret)
    givens, used = _map_givens(bases, surnames, nm)
    c.update({"surnames": len(surnames), "given names": len(givens), "full names": len(bases)})
    mapping = {b: surnames[surname_of(b)] + givens[b[len(surname_of(b)) :]] for b in bases}
    for g, v in givens.items():
        if len(g) >= 2:
            mapping.setdefault(g, v)
    return surnames, givens, mapping, used


def build_map(entries, secret, vocab):
    c = collections.Counter()
    entries = _normalise_entries(entries)
    bases = _pick_bases(entries)
    banned = (
        {f for e in entries for f in e}
        | bases
        | {b[len(surname_of(b)) :] for b in bases if len(b) - len(surname_of(b)) >= 2}
    )
    nm = Namer(secret, vocab, banned)
    surnames, givens, mapping, used = _seed_tables(entries, bases, secret, nm, c)
    builder = MapBuilder(
        mapping,
        surnames,
        _add_structural(mapping, surnames),
        trie_regex(mapping),
        _build_owners(entries, bases),
        nm,
        used,
        c,
    )
    for e in entries:
        eb = [x for x in e if x in bases]
        for f in e:
            builder.map_other(f, eb)
    builder.finish(banned)
    return {"S": surnames, "G": givens, "map": mapping, "latin": builder.latin, "structural": builder.structural}, c
