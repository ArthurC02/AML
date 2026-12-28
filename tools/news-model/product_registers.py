import argparse
import csv
import hashlib
import io
import json
import re
import subprocess
import sys
import unicodedata
from collections import Counter, defaultdict
from datetime import UTC, datetime
from pathlib import Path
from urllib.parse import quote, urlsplit

sys.path.insert(0, str(Path(__file__).resolve().parent))
from product_counts import GLOSSARY, ISIN, valid_isin

COMPANY = ("EQUITY", "公司名稱 公司簡稱 英文簡稱", "公司代號")
WARRANT = ("DERIVATIVE", "權證簡稱", "權證代號")
FUTURE = ("DERIVATIVE", "股票期貨中文簡稱", "股票期貨英文代碼")
INSURANCE = ("INSURANCE", "專案名稱", "")
SOURCES = {
    11639: ("FUND", "基金名稱 基金英文名稱", "基金代碼 基金ISIN_CODE"),
    157399: ("FUND", "基金簡稱 基金中文名稱 基金英文名稱", "基金代號"),
    43476: ("FUND", "基金名稱", "基金ISINCode"),
    11650: ("FUND", "基金中文名稱 基金英文名稱", "基金代碼"),
    18419: COMPANY,
    25036: COMPANY,
    11425: ("EQUITY", "證券名稱", "證券代號"),
    32444: WARRANT,
    52794: WARRANT,
    11644: ("DEBT", "商品名稱", "商品代號 ISIN_CommonCode"),
    30829: ("DEBT", "商品名稱", "商品代號"),
    11643: ("DEBT", "境外結構型商品名稱", ""),
    11455: ("DEBT", "債券名稱 債券簡稱", "債券代號 ISINCode"),
    11412: ("DEBT", "債券名稱", "債券代碼"),
    11605: FUTURE,
    11606: FUTURE,
    136559: INSURANCE,
    136560: INSURANCE,
}
API = "https://data.gov.tw/api/v2/rest/dataset/"
HOSTS = {
    "opendata.tdcc.com.tw",
    "mopsfin.twse.com.tw",
    "www.sitca.org.tw",
    "www.tpex.org.tw",
    "www.taifex.com.tw",
    "www.landbank.com.tw",
}
LIMIT = 32 * 1024 * 1024
PROVIDERS = {
    "3bdc8b3d0e5b7df87f070d1f971638d1792e74c78985b98473a1e92bdd22fa7d": "金融監督管理委員會證券期貨局",
    "c78cb16c2af0daa3c22bdb16f481aeabe316cac4fe301c8a8927fe29ec3a3dca": "臺灣土地銀行股份有限公司",
}
FOLD = {
    point: normalized
    for start, end in (("０", "９"), ("Ａ", "Ｚ"), ("ａ", "ｚ"), ("\uf900", "\ufaff"))
    for point in range(ord(start), ord(end) + 1)
    if len(normalized := unicodedata.normalize("NFKC", chr(point))) == 1 and ord(normalized) <= 0xFFFF
}
UPPER = str.maketrans("abcdefghijklmnopqrstuvwxyz", "ABCDEFGHIJKLMNOPQRSTUVWXYZ")


def get(url):
    redirects = ["--location", "--max-redirs", "1"] if url.startswith("https://www.landbank.com.tw/Url/") else []
    cmd = [
        "curl.exe",
        "-q",
        "-fsS",
        *redirects,
        "--globoff",
        "--max-time",
        "45",
        "--max-filesize",
        str(LIMIT),
        "--proto",
        "=https",
        "-w",
        "%{http_code}",
        quote(url, safe=":/?&=%"),
    ]
    response = subprocess.run(cmd, capture_output=True, check=True).stdout
    if response[-3:] != b"200" or len(response) > LIMIT + 3:
        raise ValueError("unexpected response")
    return response[:-3]


def _extract_value(row, index, key, role, aliases):  # noqa: PLR0913
    value = row[index].strip()
    if not value or value in {"-", "--", "N/A"}:
        return 0
    if role == "code":
        value = unicodedata.normalize("NFKC", value).upper()
        common = key == "ISIN_CommonCode" and value.isascii() and value.isdigit()
        if (("ISIN" in key and not common) or ISIN.fullmatch(value)) and (
            not ISIN.fullmatch(value) or not valid_isin(value)
        ):
            return 1
    aliases.add((role, value))
    return 0


def project(raw, source):
    try:
        text = raw.decode("utf-8-sig")
    except UnicodeDecodeError:
        text = raw.decode("cp950")
    rows = csv.reader(io.StringIO(text, newline=""), strict=True)
    header = [re.sub(r"\s+", "", field) for field in next(rows)]
    _, names, codes = SOURCES[source]
    columns = [
        (header.index(key), key, role) for role, keys in (("name", names), ("code", codes)) for key in keys.split()
    ]
    aliases, rejected = set(), 0
    for row in rows:
        if not row:
            continue
        if len(row) != len(header):
            raise ValueError("inconsistent CSV")
        rejected += sum(_extract_value(row, index, key, role, aliases) for index, key, role in columns)
    return sorted(aliases), rejected


def _fetch_source(source, directory, resume):
    target = directory / f"{source}.json"
    if resume and target.exists():
        return True
    try:
        data = json.loads(get(API + str(source)))["result"]
        provider = PROVIDERS[hashlib.sha256(data["dataProvider"].encode()).hexdigest()]
        resource = data["distribution"][0]
        url = resource["resourceDownloadUrl"]
        if (
            str(data["license"]) != "1"
            or resource["resourceFormat"].upper() != "CSV"
            or urlsplit(url).hostname not in HOSTS
        ):
            raise ValueError("distribution changed")
        aliases, rejected = project(get(url), source)
    except (ValueError, KeyError, StopIteration, IndexError, csv.Error, subprocess.CalledProcessError) as error:
        print(source, type(error).__name__, getattr(error, "returncode", 0), flush=True)
        return False
    record = {
        "datasetId": source,
        "title": data["title"],
        "provider": provider,
        "license": "Open Government Data License 1.0",
        "licenseUrl": "https://data.gov.tw/license",
        "url": url,
        "fetched": datetime.now(UTC).isoformat(),
        "aliases": aliases,
    }
    temporary = target.with_suffix(".tmp")
    temporary.write_text(json.dumps(record, ensure_ascii=False), encoding="utf8")
    temporary.replace(target)
    print(source, len(aliases), rejected, flush=True)
    return True


def download(directory, resume=False):
    directory.mkdir(parents=True, exist_ok=resume)
    if sum(not _fetch_source(source, directory, resume) for source in SOURCES):
        raise SystemExit("incomplete download")


def fold(text):
    chars, offsets = [], []
    for index, char in enumerate(text.translate(FOLD).translate(UPPER)):
        if char.isspace() and (not chars or chars[-1] == " "):
            continue
        chars.append(" " if char.isspace() else char)
        offsets.append(index)
    return "".join(chars).rstrip(), offsets


def word(char):
    return char.isascii() and (char.isalnum() or char == "_")


class Register:
    def __init__(self):
        self.entries, self.lengths, self.kinds = defaultdict(set), defaultdict(set), set()

    def add(self, source, role, value):
        key, _ = fold(value)
        if not key:
            return
        kind = SOURCES[source][0]
        self.entries[key].add((kind, source, role))
        self.kinds.add(kind)
        if len(key.replace(" ", "")) >= 2:
            self.lengths[key[0]].add(len(key))

    def _candidates(self, folded):
        found = []
        for start, char in enumerate(folded):
            if start and word(char) and word(folded[start - 1]):
                continue
            found.extend(
                (-size, start, folded[start : start + size])
                for size in self.lengths.get(char, ())
                if start + size <= len(folded)
                and not (start + size < len(folded) and word(folded[start + size - 1]) and word(folded[start + size]))
                and folded[start : start + size] in self.entries
            )
        return sorted(found)

    def matches(self, text):
        folded, offsets = fold(text)
        occupied, hits = set(), defaultdict(set)
        for _, start, key in self._candidates(folded):
            end = start + len(key)
            if not occupied.isdisjoint(range(start, end)):
                continue
            occupied.update(range(start, end))
            for kind, source, role in self.entries[key]:
                hits[offsets[start], offsets[end - 1] + 1, kind].add((source, role, len(key.replace(" ", ""))))
        return hits

    def reason(self, mention, kind):
        if kind not in self.kinds:
            return "uncovered"
        key, _ = fold(mention)
        if len(key.replace(" ", "")) < 2:
            return "short"
        if any(k == kind for k, _, _ in self.entries.get(key, ())):
            return "other"
        if any(
            key in name and any(k == kind and role == "name" for k, _, role in entries)
            for name, entries in self.entries.items()
        ):
            return "short"
        return "absent"


def _remaining_labels(labels, selected):
    splits = json.loads((labels / "split.json").read_bytes())
    merged = (labels / "merged.json").read_bytes()
    remaining = {}
    for doc, split in splits.items():
        if split not in ("train", "dev") or split not in selected:
            continue
        key = json.dumps(doc, ensure_ascii=False).encode()
        start = merged.index(key + b": {") + len(key) + 2
        record = merged[start : merged.index(b"}", start) + 1]
        if record.endswith(b'"complete_agreement": true}'):
            label = json.loads(record)
            if label["split"] != split:
                raise ValueError("split mismatch")
            remaining[key] = label
        elif not record.endswith(b'"complete_agreement": false}'):
            raise ValueError("unexpected label format")
    return remaining


def eligible_records(labels, selected=("train", "dev")):
    remaining = _remaining_labels(labels, selected)
    quoted = re.compile(rb'"(?:[^"\\]|\\.)*"')
    for path in sorted((labels / "blind").glob("*.json")):
        batch = path.read_bytes()
        for key in list(remaining):
            start = batch.find(b'{"doc": ' + key + b', "text": ')
            if start < 0:
                continue
            match = quoted.match(batch, start + len(key) + 18)
            if not match:
                raise ValueError("unexpected document format")
            yield json.loads(key), json.loads(match.group()), remaining.pop(key)
    if remaining:
        raise ValueError("incomplete input")


def eligible(labels):
    for _, text, label in eligible_records(labels):
        yield label["split"], text, {(a, b, kind) for a, b, tag, kind in label["spans"] if tag == "PRODUCT"}


def _load_register(directory):
    register = Register()
    for source in SOURCES:
        data = json.loads((directory / f"{source}.json").read_text(encoding="utf8"))
        if data["datasetId"] != source or not data["aliases"]:
            raise ValueError("incomplete snapshot")
        for role, value in data["aliases"]:
            register.add(source, role, value)
    return register


def measure(directory, labels):
    register = _load_register(directory)
    documents, totals, breakdown = Counter(), defaultdict(Counter), Counter()
    for split, text, gold in eligible(labels):
        documents[split] += 1
        hits = register.matches(text)
        for start, end, kind in gold:
            counts = totals[split, kind]
            counts["gold"] += 1
            counts["found" if (start, end, kind) in hits else register.reason(text[start:end], kind)] += 1
        for span in hits.keys() - gold:
            totals[split, span[2]]["false"] += 1
            breakdown.update((split, source, role, size) for source, role, size in hits[span])
    _print_measure(documents, totals, breakdown)


def _print_measure(documents, totals, breakdown):
    print("documents", dict(documents))
    fields = ("gold", "found", "false", "absent", "short", "uncovered", "other")
    print("split kind", *fields)
    for split in ("train", "dev"):
        for kind in GLOSSARY:
            print(split, kind, *(totals[split, kind][field] for field in fields))
    print("split source role length false")
    for key, count in sorted(breakdown.items()):
        print(*key, count)


def selfcheck():
    assert fold("\ufa6c")[0] == "\ufa6c"
    raw = "基金名稱,基金ISIN Code,其他\n甲乙,US0378331005,丙丁\n甲乙,US0378331006,戊己\n"
    aliases, rejected = project(raw.encode(), 43476)
    assert aliases == [("code", "US0378331005"), ("name", "甲乙")] and rejected == 1
    register = Register()
    for name in ("甲", "甲乙", "乙丙丁", "AB CD"):
        register.add(43476, "name", name)
    register.add(11639, "name", "甲乙")
    register.add(11425, "code", "1234")
    assert set(register.matches("甲乙丙丁 甲 Ａb\n  CD!X1234 １２３４")) == {
        (1, 4, "FUND"),
        (7, 14, "FUND"),
        (21, 25, "EQUITY"),
    }
    assert len(register.matches("甲乙")[0, 2, "FUND"]) == 2
    assert register.reason("乙丙", "FUND") == "short" and register.reason("甲乙", "FUND") == "other"
    assert register.reason("甲丁", "FUND") == "absent" and register.reason("甲乙", "DEBT") == "uncovered"
    print("selfcheck passed")


def main():
    parser = argparse.ArgumentParser(description="Project register CSVs to product aliases and measure mentions.")
    commands = parser.add_subparsers(dest="command", required=True)
    fetch = commands.add_parser("download")
    fetch.add_argument("directory", type=Path)
    fetch.add_argument("--resume", action="store_true")
    evaluate = commands.add_parser("measure")
    evaluate.add_argument("directory", type=Path)
    evaluate.add_argument("labels", type=Path)
    commands.add_parser("selfcheck")
    args = parser.parse_args()
    if args.command == "download":
        download(args.directory, args.resume)
    elif args.command == "measure":
        measure(args.directory, args.labels)
    else:
        selfcheck()


if __name__ == "__main__":
    main()
