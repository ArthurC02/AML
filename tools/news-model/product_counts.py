import argparse
import json
import re
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path

GLOSSARY = {
    "FUND": r"基金|ETF|fund",
    "DEBT": r"結構型票券|結構型商品|連動債|公司債|公債|債券|債|票券|bond|note",
    "EQUITY": r"普通股|特別股|存託憑證|股票|shares?|ADR|GDR",
    "INSURANCE": r"人壽保險|年金保險|保險|保單|insurance",
    "DERIVATIVE": r"期貨|選擇權|權證|交換契約|futures?|options?|swap",
    "BANKING": r"定期存款|存款|房貸|貸款|信貸|deposit|loan",
    "VIRTUAL_ASSET": r"代幣|虛擬資產|加密貨幣|token",
    "SCHEME": r"投資方案|投資計畫|投資計劃|investment scheme",
    "OTHER": r"金融商品|投資商品",
}
QUOTED = re.compile(r"「([^」\n]{2,64})」|『([^』\n]{2,64})』|“([^”\n]{2,64})”")
KIND = {k: re.compile(v, re.I) for k, v in GLOSSARY.items()}
CODES = {
    "EQUITY": re.compile(r"(?:股票代[號碼]|證券代[號碼]|股票編號|ticker)\s*[:：]?\s*([A-Z0-9]{2,8})(?![A-Z0-9])", re.I),
    "FUND": re.compile(
        r"(?:基金代[號碼]|ETF\s*代[號碼]|fund code)\s*[:：]?\s*([A-Z0-9]{2,10})(?![A-Z0-9])|(?<![A-Z0-9])([0-9]{4,6}[A-Z]?)\s*(?=ETF)",
        re.I,
    ),
}
ISIN = re.compile(r"(?<![A-Z0-9])[A-Z]{2}[A-Z0-9]{9}[0-9](?![A-Z0-9])")
TOKENS = re.compile(r"比特幣|以太幣|泰達幣|(?<![A-Za-z0-9])(?:Bitcoin|BTC|ETH|USDT)(?![A-Za-z0-9])", re.I)
GENERIC = re.compile(
    r"(?:[一二三四五六七八九十數多各某\d]+[檔支項種張筆個]?)?(?:" + "|".join(GLOSSARY.values()) + r")", re.I
)


def valid_isin(code):
    digits = "".join(c if c.isdigit() else str(ord(c) - 55) for c in code)
    checksum = sum(sum(divmod(int(c) * (1 + i % 2), 10)) for i, c in enumerate(reversed(digits)))
    return checksum % 10 == 0


def _match_quoted(text, found):
    for match in QUOTED.finditer(text):
        start, end = match.span(match.lastindex)
        raw_name = text[start:end]
        name = raw_name.strip()
        if not name or GENERIC.fullmatch(name):
            continue
        context = text[match.end() : match.end() + 10].lstrip()
        kind = next((k for k, p in KIND.items() if p.search(name) or p.match(context)), None)
        if kind:
            offset = len(raw_name) - len(raw_name.lstrip())
            found.add((kind, start + offset, start + offset + len(name)))


def candidates(text):
    found = set()
    _match_quoted(text, found)
    for kind, pattern in CODES.items():
        for match in pattern.finditer(text):
            code = match[match.lastindex]
            if any(c.isdigit() for c in code) or code.isupper():
                found.add((kind, *match.span(match.lastindex)))
    found.update(("OTHER", *m.span()) for m in ISIN.finditer(text) if valid_isin(m[0]))
    for match in TOKENS.finditer(text):
        if not any(s <= match.start() and e >= match.end() for _, s, e in found):
            found.add(("VIRTUAL_ASSET", *match.span()))
    by_span = {}
    for kind, start, end in sorted(found, key=lambda item: (item[0] == "OTHER", item[0])):
        by_span.setdefault((start, end), kind)
    return {(kind, start, end) for (start, end), kind in by_span.items()}


def rows(path):
    with path.open(encoding="utf-8-sig") as stream:
        for line in stream:
            yield json.loads(line)


def _load_cache(pairs):
    cache = {}
    for documents, tags in pairs:
        texts = {row["doc"]: row["text"] for row in rows(documents)}
        for row in rows(tags):
            if row["Doc"] in texts:
                cache[row["Doc"], texts[row["Doc"]]] = row
    return cache


@dataclass
class DocCounter:
    cache: dict
    docs: dict = field(default_factory=dict)
    product_docs: set = field(default_factory=set)
    by_kind: dict = field(default_factory=lambda: {kind: set() for kind in KIND})
    spans: Counter = field(default_factory=Counter)
    tags: Counter = field(default_factory=Counter)

    def add(self, row, parser):
        doc, text = row["doc"], row["text"]
        if doc in self.docs:
            if self.docs[doc] != text:
                parser.error("a document ID has different text across input rows")
            return
        self.docs[doc] = text
        matches = candidates(text)
        if matches:
            self.product_docs.add(doc)
        tagged = self.cache.get((doc, text))
        for kind, start, end in matches:
            self.by_kind[kind].add(doc)
            self.spans[kind] += 1
            self.tags[kind, _tag_label(text, start, end, tagged)] += 1


def _tag_label(text, start, end, tagged):  # noqa: PLR0913
    if tagged is None:
        return "unavailable"
    left = len(text[:start].encode("utf-16-le")) // 2
    right = left + len(text[start:end].encode("utf-16-le")) // 2
    overlaps = [(a, a + n, tagged["Roles"][i]) for a, n, i in tagged["Spans"] if a < right and a + n > left]
    if not overlaps:
        return "O"
    if len(overlaps) == 1 and overlaps[0][:2] == (left, right):
        return "ORG" if overlaps[0][2].startswith("ORG-") else "PER"
    return "split"


def main():
    parser = argparse.ArgumentParser(description="Count financial product candidates in labelled rows.")
    parser.add_argument("--rows", type=Path, nargs="+", required=True)
    parser.add_argument("--cache", type=Path, nargs=2, action="append", default=[], metavar=("DOCUMENTS", "TAGS"))
    args = parser.parse_args()
    tally = DocCounter(_load_cache(args.cache))
    for path in args.rows:
        for row in rows(path):
            tally.add(row, parser)
    print(f"documents={len(tally.docs)} product_candidate_documents={len(tally.product_docs)}")
    keys = ("ORG", "O", "split", "PER", "unavailable")
    print("kind documents spans", *keys)
    for kind in KIND:
        print(kind, len(tally.by_kind[kind]), tally.spans[kind], *(tally.tags[kind, key] for key in keys))
    print(
        "TOTAL",
        len(tally.product_docs),
        sum(tally.spans.values()),
        *(sum(tally.tags[kind, key] for kind in KIND) for key in keys),
    )


if __name__ == "__main__":
    main()
