import json
import os
import sys
import time

import requests

URL = "http://127.0.0.1:11434"


def log(msg):
    with open("log.txt", "a", encoding="utf-8") as f:
        f.write(time.strftime("%H:%M:%S ") + msg + "\n")


def fail(msg, code):
    log("FAIL " + msg)
    with open("fail.txt", "w", encoding="utf-8") as f:
        f.write(msg + "\n")
    sys.exit(code)


def done_docs(path):
    if not os.path.exists(path):
        return {}
    keep, recs = [], {}
    with open(path, encoding="utf8") as source:
        for line in source:
            try:
                r = json.loads(line)
            except ValueError:
                continue
            keep.append(json.dumps(r, ensure_ascii=False) + "\n")
            recs[r["doc"]] = r
    with open(path, "w", encoding="utf-8") as f:
        f.writelines(keep)
    return recs


def bad(r):
    return r["error"] is not None or any(p["stage"] == "MISSING" for p in r["persons"])


def check_first(model, first_set, k, docs, have):
    if first_set and k == min(2, len(docs) - 1):
        sanity(model, [have[x["doc"]] for x in docs[:3]])


def sanity(model, first):
    n_bad = sum(bad(r) for r in first)
    if n_bad >= 2:
        fail(
            f"sanity {model}: {n_bad} of {len(first)} first-set documents without parseable JSON holding the listed ids",
            3,
        )
    log(f"sanity {model} ok: {n_bad} of {len(first)} failed")
    try:
        for m in requests.get(URL + "/api/ps", timeout=30).json().get("models", []):
            log(
                "ps {} size {:.1f} GB in vram {:.1f} GB context {}".format(
                    m.get("name"),
                    m.get("size", 0) / 1e9,
                    m.get("size_vram", 0) / 1e9,
                    m.get("context_length"),
                )
            )
    except Exception as e:
        log("ps failed " + type(e).__name__)


def server_error(r):
    try:
        return str(r.json().get("error", ""))[:200]
    except ValueError:
        return r.text[:200]
