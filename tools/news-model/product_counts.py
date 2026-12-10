"""Count financial product candidates in existing labelled rows. Outputs aggregate counts only."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re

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
QUOTED = re.compile(r'「([^」\n]{2,64})」|『([^』\n]{2,64})』|“([^”\n]{2,64})”')
KIND = {k: re.compile(v, re.I) for k,v in GLOSSARY.items()}
CODES = {
    "EQUITY": re.compile(r"(?:股票代[號碼]|證券代[號碼]|股票編號|ticker)\s*[:：]?\s*([A-Z0-9]{2,8})(?![A-Z0-9])", re.I),
    "FUND": re.compile(r"(?:基金代[號碼]|ETF\s*代[號碼]|fund code)\s*[:：]?\s*([A-Z0-9]{2,10})(?![A-Z0-9])|(?<![A-Z0-9])([0-9]{4,6}[A-Z]?)\s*(?=ETF)", re.I),
}
ISIN = re.compile(r"(?<![A-Z0-9])[A-Z]{2}[A-Z0-9]{9}[0-9](?![A-Z0-9])")


def valid_isin(code):
    digits = "".join(c if c.isdigit() else str(ord(c)-55) for c in code)
    checksum = sum(sum(divmod(int(c) * (1+i%2), 10)) for i,c in enumerate(reversed(digits)))
    return checksum % 10 == 0


TOKENS = re.compile(r"比特幣|以太幣|泰達幣|(?<![A-Za-z0-9])(?:Bitcoin|BTC|ETH|USDT)(?![A-Za-z0-9])", re.I)
GENERIC = re.compile(r"(?:[一二三四五六七八九十數多各某\d]+[檔支項種張筆個]?)?(?:" + "|".join(GLOSSARY.values()) + r")", re.I)


def candidates(text):
    """Return kind and character range for each distinct candidate span."""
    found = set()
    for match in QUOTED.finditer(text):
        start, end = match.span(match.lastindex)
        name = text[start:end].strip()
        if not name or GENERIC.fullmatch(name):
            continue
        context = text[match.end():match.end()+10]
        for kind, pattern in KIND.items():
            if pattern.search(name) or pattern.match(context.lstrip()):
                start += len(text[start:end]) - len(text[start:end].lstrip())
                found.add((kind, start, start+len(name)))
                break
    for kind, pattern in CODES.items():
        for match in pattern.finditer(text):
            code = match[match.lastindex]
            if any(c.isdigit() for c in code) or code.isupper():
                found.add((kind, *match.span(match.lastindex)))
    for match in ISIN.finditer(text):
        if valid_isin(match[0]):
            found.add(("OTHER", *match.span()))
    for match in TOKENS.finditer(text):
        if not any(start <= match.start() and end >= match.end() for _,start,end in found):
            found.add(("VIRTUAL_ASSET", *match.span()))
    by_span = {}
    for kind, start, end in sorted(found, key=lambda item: (item[0] == "OTHER", item[0])):
        by_span.setdefault((start, end), kind)
    return {(kind, start, end) for (start, end), kind in by_span.items()}


def rows(path):
    with path.open(encoding="utf-8-sig") as stream:
        for line in stream:
            yield json.loads(line)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rows", type=Path, nargs="+", required=True)
    parser.add_argument("--cache", type=Path, nargs=2, action="append", default=[],
                        metavar=("DOCUMENTS", "TAGS"))
    args = parser.parse_args()
    cache = {}
    for documents, tags in args.cache:
        texts = {row["doc"]: row["text"] for row in rows(documents)}
        for row in rows(tags):
            if row["Doc"] in texts:
                cache[row["Doc"], texts[row["Doc"]]] = row
    docs = {}
    product_docs = set()
    by_kind = {kind: set() for kind in KIND}
    spans = Counter()
    tags = Counter()
    for path in args.rows:
        for row in rows(path):
            doc, text = row["doc"], row["text"]
            if doc in docs:
                if docs[doc] != text:
                    parser.error("a document ID has different text across input rows")
                continue
            docs[doc] = text
            matches = candidates(text)
            if matches:
                product_docs.add(doc)
            tagged = cache.get((doc, text))
            for kind, start, end in matches:
                by_kind[kind].add(doc)
                spans[kind] += 1
                if tagged is None:
                    tags[kind, "unavailable"] += 1
                    continue
                left = len(text[:start].encode("utf-16-le")) // 2
                right = left + len(text[start:end].encode("utf-16-le")) // 2
                overlaps = [(a, a+n, tagged["Roles"][i]) for a,n,i in tagged["Spans"] if a < right and a+n > left]
                label = "O"
                if overlaps:
                    label = "split"
                    if len(overlaps) == 1 and overlaps[0][:2] == (left, right):
                        label = "ORG" if overlaps[0][2].startswith("ORG-") else "PER"
                tags[kind, label] += 1
    print(f"documents={len(docs)} product_candidate_documents={len(product_docs)}")
    keys = ("ORG", "O", "split", "PER", "unavailable")
    print("kind documents spans", *keys)
    for kind in KIND:
        print(kind, len(by_kind[kind]), spans[kind], *(tags[kind, key] for key in keys))
    print("TOTAL", len(product_docs), sum(spans.values()), *(sum(tags[kind, key] for kind in KIND) for key in keys))


if __name__ == "__main__":
    main()
