"""Collect public Statementdog blog articles from its declared sitemap."""
import argparse
from collections import Counter
from datetime import datetime, timezone
import gzip
import hashlib
from html.parser import HTMLParser
import json
from pathlib import Path
import re
import subprocess
import time
from urllib.robotparser import RobotFileParser
import xml.etree.ElementTree as ET

SITE = "https://statementdog.com"
CLIENT = "AMLProductStudy"
SITEMAP = SITE + "/sitemap.xml.gz"
ARTICLE = re.compile(r"https://statementdog\.com/blog/archives/([0-9]+)")


class Article(HTMLParser):
    def __init__(self):
        super().__init__()
        self.meta = {}
        self.parts = []
        self.inside = False
        self.depth = 0
        self.hidden = 0
        self.private = False

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        classes = (attrs.get("class") or "").split()
        if tag == "meta":
            self.meta[attrs.get("property")] = attrs.get("content") or ""
        if "post-body" in classes and tag == "div":
            self.inside = True
        if any(key in classes for key in ("paywall", "member-only", "premium-only")):
            self.private = True
        if not self.inside:
            return
        if tag == "div":
            self.depth += 1
        if tag in ("script", "style", "noscript", "iframe"):
            self.hidden += 1
        if tag in ("p", "li", "br", "div", "h2", "h3", "tr"):
            self.parts.append("\n")

    def handle_endtag(self, tag):
        if self.inside and tag == "div":
            self.depth -= 1
            self.inside = self.depth > 0
        if self.inside and tag in ("script", "style", "noscript", "iframe"):
            self.hidden = max(0, self.hidden - 1)

    def handle_data(self, data):
        if self.inside and not self.hidden:
            self.parts.append(data)

    def record(self, url):
        body = "\n".join(line.strip() for line in "".join(self.parts).splitlines() if line.strip())
        title = self.meta.get("og:title", "").strip()
        date = self.meta.get("article:published_time", "")[:10]
        if self.private or self.inside or re.search("會員限定|付費限定|登入後閱讀|訂閱後閱讀|解鎖全文", body):
            return None
        if not title or len(body) < 100 or not re.fullmatch(r"\d{4}-\d\d-\d\d", date):
            return None
        return dict(doc=hashlib.sha256(url.encode()).hexdigest(), url=url, title=title,
                    date=date, fetched=datetime.now(timezone.utc).isoformat(), text=title + "\n" + body)


def fetch(url, counts, delay=2.1):
    time.sleep(delay)
    response = subprocess.run(["curl.exe", "-q", "-sS", "-A", CLIENT, "--max-time", "25",
                               "--max-filesize", "4194304", "--suppress-connect-headers",
                               "-D", "-", "-w", "%{http_code}", url], capture_output=True)
    status = response.stdout[-3:]
    headers, _, body = response.stdout[:-3].partition(b"\r\n\r\n")
    while body.startswith(b"HTTP/") and headers.startswith(b"HTTP/") and headers.split()[1].startswith(b"1"):
        headers, _, body = body.partition(b"\r\n\r\n")
    if status in (b"401", b"403", b"429"):
        counts["refused"] += 1
    if b"captcha" in body.lower() or b"x-amzn-waf-action: challenge" in headers.lower():
        counts["challenge"] += 1
        return None
    if response.returncode or status != b"200":
        return None
    return body


def collect(folder, limit):
    folder.mkdir(parents=True, exist_ok=False)
    counts = Counter(attempted=0, fetched=0, kept=0, refused=0)
    try:
        rules = RobotFileParser()
        robots = fetch(SITE + "/robots.txt", counts)
        if not robots:
            return
        rules.parse(robots.decode("utf-8-sig").splitlines())
        if SITEMAP not in (rules.site_maps() or []) or not rules.can_fetch(CLIENT, SITEMAP):
            return
        rate = rules.request_rate(CLIENT)
        delay = max(2.1, rules.crawl_delay(CLIENT) or 0, rate.seconds / rate.requests if rate and rate.requests else 0)
        sitemap = fetch(SITEMAP, counts, delay)
        if not sitemap:
            return
        root = ET.fromstring(gzip.decompress(sitemap))
        urls = {e.text for e in root.findall(".//{*}loc") if ARTICLE.fullmatch(e.text or "")}
        seen = set()
        with (folder / "documents.jsonl").open("x", encoding="utf8") as stream:
            for url in sorted(urls, key=lambda u: int(ARTICLE.fullmatch(u)[1]), reverse=True):
                if counts["attempted"] >= limit or counts["refused"] >= 2 or counts["challenge"]:
                    break
                if not rules.can_fetch(CLIENT, url):
                    continue
                counts["attempted"] += 1
                raw = fetch(url, counts, delay)
                if raw:
                    counts["fetched"] += 1
                    page = Article()
                    page.feed(raw.decode("utf8", "replace"))
                    page.close()
                    row = page.record(url)
                    if row:
                        key = hashlib.sha256(row["text"].encode()).digest()
                        if key not in seen:
                            seen.add(key)
                            print(json.dumps(row, ensure_ascii=False), file=stream, flush=True)
                            counts["kept"] += 1
                if counts["attempted"] % 50 == 0:
                    print(dict(counts), flush=True)
    finally:
        (folder / "counts.json").write_text(json.dumps(counts), encoding="utf8")
        print(dict(counts))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--limit", type=int, default=500)
    args = parser.parse_args()
    if not 1 <= args.limit <= 500:
        parser.error("limit must be 1 to 500")
    collect(args.folder, args.limit)
