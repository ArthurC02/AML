import collections
import json
import re

from pseudo_shared import STR, trie_regex


class Replacer:
    def __init__(self, m, check=False):
        self.M, self.L, self.structural = m["map"], m["latin"], m.get("structural", set())
        self.rx = trie_regex(self.M)
        self.lrx = (
            re.compile(
                r"(?<![A-Za-z])(" + "|".join(sorted(map(re.escape, self.L), key=len, reverse=True)) + r")(?![A-Za-z])"
            )
            if self.L
            else None
        )
        self.check, self.res = check, collections.Counter()

    def plain(self, t, spans=None):
        def f(m):
            if spans is not None:
                spans.append(m.span())
            return self.M[m.group()]

        def g(m):
            if spans is not None:
                spans.append(m.span())
            return self.L[m.group()]

        t = self.rx.sub(f, t)
        return self.lrx.sub(g, t) if self.lrx else t

    def _classify_hit(self, hit, match):
        if not any(hit[match.start() : match.end()]):
            return "left unreplaced"
        return (
            "masked surname form (a pseudonym image)"
            if match.group() in self.structural
            else "beside or inside a pseudonym"
        )

    def unit(self, s):
        if not self.check:
            return self.plain(s)
        spans = []
        s2 = self.plain(s, spans)
        hit = bytearray(len(s2) + 1)
        for a, b in spans:
            hit[a:b] = bytes([1]) * (b - a)
        matches = [*self.rx.finditer(s2), *(self.lrx.finditer(s2) if self.lrx else [])]
        for y in matches:
            self.res[self._classify_hit(hit, y)] += 1
        return s2

    def text(self, t, json_like):
        if not json_like:
            return self.unit(t)

        def lit(m):
            g = m.group()
            try:
                s = json.loads(g)
            except ValueError:
                self.res["unparsable string literals (left)"] += 1
                return g
            s2 = self.unit(s)
            return g if s2 == s else json.dumps(s2, ensure_ascii="\\u" in g)

        return STR.sub(lit, t)


def _fix_sentence(eo, en, orig, pseudo, c):  # noqa: PLR0913
    s = eo.get("sentence")
    if not (isinstance(s, str) and s and s in orig):
        return False
    i = orig.find(s)
    s2 = pseudo[i : i + len(s)]
    ch = False
    if en.get("sentence") != s2:
        en["sentence"] = s2
        c["sentence"] += 1
        ch = True
    tr = eo.get("trigger")
    if isinstance(tr, str) and tr and tr in s:
        j = s.find(tr)
        t2 = s2[j : j + len(tr)]
        if en.get("trigger") != t2:
            en["trigger"] = t2
            c["trigger"] += 1
            ch = True
    return ch


def _fix_also(eo, en, orig, pseudo, c):  # noqa: PLR0913
    if not isinstance(eo.get("also"), list):
        return False
    ch = False
    for k, x in enumerate(eo["also"]):
        if isinstance(x, str) and x and x in orig and k < len(en.get("also", [])):
            i = orig.find(x)
            x2 = pseudo[i : i + len(x)]
            if en["also"][k] != x2:
                en["also"][k] = x2
                c["also"] += 1
                ch = True
    return ch


def fix_events(t, r, raw, rep, c):  # noqa: PLR0913
    try:
        o, n = json.loads(t), json.loads(r)
    except ValueError:
        return r
    if not (isinstance(o, dict) and isinstance(o.get("events"), list) and o.get("doc") in raw):
        return r
    orig = raw[o["doc"]].read_text(encoding="utf-8-sig")
    pseudo = rep.plain(orig)
    ch = False
    for eo, en in zip(o["events"], n["events"], strict=False):
        ch |= _fix_sentence(eo, en, orig, pseudo, c)
        ch |= _fix_also(eo, en, orig, pseudo, c)
    if not ch:
        return r
    c["files"] += 1
    lines = t.split("\n")
    ind = len(lines[1]) - len(lines[1].lstrip(" ")) if len(lines) > 1 and lines[1].startswith(" ") else None
    return json.dumps(n, ensure_ascii="\\u" in t, indent=ind) + ("\n" if t.endswith("\n") else "")
