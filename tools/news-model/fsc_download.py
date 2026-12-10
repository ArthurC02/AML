"""Collect a bounded text-only batch of official releases and penalty notices."""
import argparse
from collections import Counter
from datetime import date, datetime, timezone
import hashlib
from html.parser import HTMLParser
import json
from pathlib import Path
import re
import subprocess
import time
import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))
from product_counts import candidates
from urllib.parse import parse_qs, urljoin, urlsplit
from urllib.robotparser import RobotFileParser

AGENT = "AMLResearchReader"
LICENSE = "https://data.gov.tw/license"
SOURCES = {
    "www.fsc.gov.tw": ("金融監督管理委員會", [(96, "0,2"), (131, "0,2")]),
    "www.banking.gov.tw": ("金融監督管理委員會銀行局", [(540, "0,524,539"), (550, "0,524,547")]),
    "www.sfb.gov.tw": ("金融監督管理委員會證券期貨局", [(95, "0,2"), (103, "0,2,102"), (104, "0,2,102")]),
    "www.ib.gov.tw": ("金融監督管理委員會保險局", [(239, "0,2"), (264, "0,2,262")]),
}
SECTIONS = {"subject": "subject", "date": "date", "page-edit": "page-edit",
            "contentdate": "date", "page_content": "page-edit"}


class Page(HTMLParser):
    def __init__(self, raw):
        super().__init__(convert_charrefs=True)
        self.links = []
        self.parts = {}
        self.visible_text = []
        self.regions = []
        self.depth = 0
        self.main = None
        self.heading = False
        self.skip = False
        self.feed(raw)

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag == "a" and attrs.get("href"):
            self.links.append(attrs["href"])
        if tag in {"script", "style"}:
            self.skip = True
        if tag == "div":
            self.depth += 1
            classes = (attrs.get("class") or "").split()
            if attrs.get("id") == "maincontent" or "maincontent" in classes:
                self.main = self.depth
            for name in classes if self.main is not None else ():
                section = SECTIONS.get(name)
                if section and section not in self.parts:
                    self.parts[section] = []
                    self.regions.append((self.depth, section))
        if tag == "h3" and self.main is not None and "heading" not in self.parts:
            self.parts["heading"] = []
            self.heading = True
        if tag in {"p", "br", "li", "tr", "div"}:
            for _, section in self.regions:
                self.parts[section].append("\n")

    def handle_endtag(self, tag):
        if tag in {"script", "style"}:
            self.skip = False
        if tag == "h3":
            self.heading = False
        if tag == "div":
            while self.regions and self.regions[-1][0] == self.depth:
                self.regions.pop()
            if self.main == self.depth:
                self.main = None
            self.depth -= 1

    def handle_data(self, data):
        if self.skip:
            return
        self.visible_text.append(data)
        if self.heading:
            self.parts["heading"].append(data)
        if self.regions:
            self.parts[self.regions[-1][1]].append(data)

    def text(self, section):
        return "\n".join(line.strip() for line in "".join(self.parts.get(section, self.parts.get("heading", []) if section == "subject" else [])).splitlines() if line.strip())


def fetch(url, delay=1.1):
    time.sleep(delay)
    result = subprocess.run(
        ["curl.exe", "--silent", "--show-error", "--max-time", "20", "--max-filesize", "2097152",
         "--user-agent", AGENT, "--write-out", "\n%{http_code} %{content_type}", url],
        capture_output=True, check=False,
    )
    body, _, trailer = result.stdout.rpartition(b"\n")
    status, _, media = trailer.decode("ascii", "replace").partition(" ")
    return status if result.returncode == 0 else "transport", media, body.decode("utf-8-sig", errors="replace")


def detail_urls(raw, base, host, category):
    for link in Page(raw).links:
        url = urljoin(base, link)
        parsed = urlsplit(url)
        if (parsed.scheme, parsed.netloc, parsed.path) != ("https", host, "/ch/home.jsp"):
            continue
        fields = parse_qs(parsed.query)
        if (fields.get("id") == [str(category)]
                and fields.get("dtable") in (["News"], ["Penalty"])
                and fields.get("mcustomize") in (["news_view.jsp"], ["multimessages_view.jsp"])
                and re.fullmatch(r"\d{12}", fields.get("dataserno", [""])[0])):
            yield url


def fingerprint(text):
    return hashlib.sha256(re.sub(r"\s+", "", text).encode()).hexdigest()


def collect(out, pages, limit, start_page=1, focus=False, prior=None):
    out.mkdir(parents=True, exist_ok=False)
    seen = set()
    fingerprints = set()
    if prior:
        with prior.open(encoding="utf-8-sig") as stream:
            fingerprints.update(fingerprint(json.loads(line)["text"].partition("\n")[2]) for line in stream)
    counts = Counter()
    with (out / "documents.jsonl").open("w", encoding="utf-8") as corpus, (out / "attribution.jsonl").open("w", encoding="utf-8") as credits:
        hosts = ["www.sfb.gov.tw", "www.banking.gov.tw", "www.fsc.gov.tw", "www.ib.gov.tw"] if focus else list(SOURCES)
        for host in hosts:
            agency, roots = SOURCES[host]
            stats = Counter()
            base = f"https://{host}/ch/"
            status, media, raw = fetch(urljoin(base, "/robots.txt"))
            if status != "200" or not media.startswith("text/plain"):
                print(host, "robots unavailable", status, flush=True)
                continue
            robots = RobotFileParser()
            robots.parse(raw.splitlines())
            rate = robots.request_rate(AGENT)
            delay = max(1.1, robots.crawl_delay(AGENT) or 0, rate.seconds / rate.requests if rate and rate.requests else 0)
            refusals = 0
            exhausted = set()
            for page in range(start_page, start_page + pages):
                if len(exhausted) == len(roots) or counts["attempted"] >= limit or refusals >= 2:
                    break
                for category, parent in roots:
                    if category in exhausted:
                        continue
                    target_docs = 0
                    if counts["attempted"] >= limit or refusals >= 2:
                        break
                    listing = f"{base}home.jsp?id={category}&parentpath={parent}&page={page}"
                    if not robots.can_fetch(AGENT, listing):
                        continue
                    status, media, raw = fetch(listing, delay)
                    if status != "200" or not media.startswith("text/html"):
                        stats["listing_failed"] += 1
                        refusals += status in {"401", "403", "429"}
                        continue
                    for url in detail_urls(raw, base, host, category):
                        if counts["attempted"] >= limit or refusals >= 2:
                            break
                        query = parse_qs(urlsplit(url).query)
                        key = (host, query["dtable"][0], query["dataserno"][0])
                        if key in seen or not robots.can_fetch(AGENT, url):
                            continue
                        seen.add(key)
                        stats["attempted"] += 1
                        counts["attempted"] += 1
                        status, media, raw = fetch(url, delay)
                        if status != "200" or not media.startswith("text/html"):
                            stats["refused"] += 1
                            refusals += status in {"401", "403", "429"}
                            continue
                        stats["fetched"] += 1
                        reading = Page(raw)
                        title, day, text = map(reading.text, ("subject", "date", "page-edit"))
                        if not title or not re.fullmatch(r"\d{4}-\d{2}-\d{2}", day) or not text or re.search(r"須另[行洽].*同意|不得轉載|未經.{0,16}同意.{0,16}不得", "".join(reading.visible_text)):
                            stats["excluded"] += 1
                            continue
                        digest = fingerprint(text)
                        if digest in fingerprints:
                            stats["duplicate"] += 1
                            continue
                        try:
                            published = date.fromisoformat(day).isoformat()
                        except ValueError:
                            stats["excluded"] += 1
                            continue
                        fingerprints.add(digest)
                        fetched = datetime.now(timezone.utc).date().isoformat()
                        doc = "fsc-" + hashlib.sha256(url.encode()).hexdigest()[:24]
                        credit = dict(doc=doc, url=url, agency=agency, title=title, date=published,
                                      fetched=fetched, license=LICENSE, attribution=f"{agency} {day[:4]} {title}")
                        corpus.write(json.dumps({"doc": doc, "text": title + "\n" + text, **credit}, ensure_ascii=False) + "\n")
                        credits.write(json.dumps(credit, ensure_ascii=False) + "\n")
                        stats["kept"] += 1
                        if focus and any(kind in {"FUND", "DEBT"} for kind, _, _ in candidates(title + "\n" + text)):
                            target_docs += 1
                    if focus and not target_docs:
                        exhausted.add(category)
            print(host, dict(stats), flush=True)
            counts.update({key: value for key, value in stats.items() if key != "attempted"})
    print("total", dict(counts), flush=True)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--out", type=Path, required=True)
    cli.add_argument("--pages", type=int, default=2)
    cli.add_argument("--limit", type=int, default=300)
    cli.add_argument("--start-page", type=int, default=1)
    cli.add_argument("--focus-fund-debt", action="store_true")
    cli.add_argument("--prior", type=Path)
    args = cli.parse_args()
    if not 1 <= args.limit <= 2000 or min(args.pages, args.start_page) < 1:
        cli.error("limit must be 1 through 2000 and pages must be positive")
    collect(args.out, args.pages, args.limit, args.start_page, args.focus_fund_debt, args.prior)
