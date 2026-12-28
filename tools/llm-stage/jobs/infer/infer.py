"""Language-model stage reader on the Colab VM (tools/llm-stage, one person per call): Gemma 4 through Ollama reads each listed person's legal stage. Standard library + requests.
usage: infer.py <model> [<model> ...]   (run from the job folder: data/<set>.jsonl, prompt.txt; writes out/, log.txt)
The sets: environment SETS (space-separated, from job.env via run.sh), all eight when unset.
One /api/chat call per (document, person), the prompt listing that person only (stream false, JSON-schema format, temperature 0, seed 1). Output per model:
out/<model made filename-safe>/<set>.jsonl, one line per document, appended and flushed; a restart skips documents already
written. Before each model's full run the first 3 documents of the first set are checked (the sanity pass): 2 or more without parseable
JSON holding every listed id -> fail.txt, exit 3. log.txt carries aggregate counts and server status only."""

import json
import os
import re
import sys
import time

if sys.argv[1:] == ["--help"]:
    print(__doc__)
    sys.exit(0)
import requests

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from inference_log import URL, check_first, done_docs, fail, log, server_error
from inference_log import bad as bad

from reading_fold import for_reading

ALL = ["dev", "dev2", "v9", "accept", "accept3", "accept4", "v11", "accept5"]
SETS = os.environ.get("SETS", " ".join(ALL)).split()
assert SETS == ["fresh1"] or (SETS and set(SETS) <= set(ALL)), "invalid inference set selection"
STAGES = ["CONVICTED", "ACQUITTED", "DISMISSED", "INDICTED", "WANTED", "ALLEGED", "UNKNOWN"]
OPTIONS = {"temperature": 0, "seed": 1, "num_ctx": 24576, "num_predict": 4096}
LONG, HEAD, TAIL = 16000, 10000, 6000
CUT_MARK = "\n（中間省略）\n"
SCHEMA = {
    "type": "object",
    "required": ["persons"],
    "properties": {
        "persons": {
            "type": "array",
            "items": {
                "type": "object",
                "required": ["id", "stage", "quote"],
                "properties": {
                    "id": {"type": "string"},
                    "stage": {"type": "string", "enum": STAGES},
                    "quote": {"type": "string"},
                },
            },
        }
    },
}
with open("prompt.txt", encoding="utf8") as source:
    PROMPT = source.read()
assert "{{PERSONS}}" in PROMPT and "{{TEXT}}" in PROMPT
think = {"send": True, "known": False}
chat_requests = 0
WS = re.compile(r"\s+")


def retry_without_think(body, first):
    global chat_requests
    del body["think"]
    chat_requests += 1
    r = requests.post(URL + "/api/chat", json=body, timeout=1800)
    if r.status_code == 200:
        think.update(send=False, known=True)
        log(f"think: the server rejected think:false ({first}); sent without it from now on")
    return r


def chat(model, prompt):
    global chat_requests
    body = {
        "model": model,
        "messages": [{"role": "user", "content": prompt}],
        "stream": False,
        "format": SCHEMA,
        "options": OPTIONS,
    }
    if think["send"]:
        body["think"] = False
    chat_requests += 1
    r = requests.post(URL + "/api/chat", json=body, timeout=1800)
    if r.status_code != 200 and "think" in body and not think["known"]:
        r = retry_without_think(body, str(r.status_code))
    elif r.status_code == 200 and not think["known"]:
        think["known"] = True
        log("think: the server accepted think:false")
    if r.status_code != 200:
        raise RuntimeError(f"http {r.status_code}: {server_error(r)}")
    return r.json()


def squash(s):
    return WS.sub("", s)


def read_person(model, person, text, rec, got):
    forms = dict.fromkeys(for_reading(f) for f in person["forms"] if f)
    persons = "{}：{}".format(person["id"], "、".join(forms))
    prompt = PROMPT.replace("{{PERSONS}}", persons).replace("{{TEXT}}", text)
    res = chat(model, prompt)
    rec["tokens"] = {
        k: res.get(k)
        for k in ("prompt_eval_count", "prompt_eval_duration", "eval_count", "eval_duration", "done_reason")
    }
    ans = json.loads(res["message"]["content"])
    matches = (e for e in ans["persons"] if str(e.get("id", "")) == person["id"] and e.get("stage") in STAGES)
    for e in matches:
        got.setdefault(person["id"], (e["stage"], str(e.get("quote", ""))))


def read_doc(model, d):
    previous_requests = chat_requests
    text = for_reading(d["text"])
    whole = squash(text)
    cut = len(text) > LONG
    if cut:
        text = text[:HEAD] + CUT_MARK + text[-TAIL:]
    ids = [p["id"] for p in d["persons"]]
    rec = {"doc": d["doc"], "cut": cut, "seconds": 0.0, "persons": [], "error": None, "tokens": None}
    t0 = time.time()
    got = {}
    try:
        for person in d["persons"]:
            read_person(model, person, text, rec, got)
    except Exception as e:
        rec["error"] = type(e).__name__ + (
            ": " + str(e)[:200] if isinstance(e, (RuntimeError, requests.RequestException)) else ""
        )
    rec["seconds"] = round(time.time() - t0, 1)
    if SETS == ["fresh1"]:
        rec["calls"] = chat_requests - previous_requests
    for i in ids:
        stage, quote = got.get(i, ("MISSING", ""))
        q = squash(for_reading(quote))
        rec["persons"].append({"id": i, "stage": stage, "quote": quote, "quote_ok": bool(q) and q in whole})
    return rec


class Progress:
    def __init__(self, model, total):
        self.model = model
        self.total = total
        self.win = []
        self.done = self.errors_in_row = 0
        log(f"MODEL_START {model} documents {total}")

    def throughput(self, tokens):
        win, model = self.win, self.model
        if tokens:
            win.append(tokens)
        if len(win) == 20:
            g = sum(t["eval_count"] or 0 for t in win) / max(1e-9, sum(t["eval_duration"] or 0 for t in win) / 1e9)
            p = sum(t["prompt_eval_count"] or 0 for t in win) / max(
                1e-9, sum(t["prompt_eval_duration"] or 0 for t in win) / 1e9
            )
            log(f"tps {model} generate {g:.1f} tok/s prompt {p:.1f} tok/s over 20 documents")
            win.clear()

    def record(self, r, s):
        done, total, model = self.done, self.total, self.model
        log("step {}/{} {} {} {:.0f}s".format(done, total, model, s, r["seconds"]))
        if r["error"]:
            log(f"error at document {done}")
        self.errors_in_row = self.errors_in_row + 1 if r["error"] else 0
        if self.errors_in_row >= 5:
            fail(f"{model}: 5 documents in a row failed", 2)
        self.throughput(r["tokens"])

    def read_missing(self, d, have, out, s):
        if d["doc"] not in have:
            r = read_doc(self.model, d)
            out.write(json.dumps(r, ensure_ascii=False) + "\n")
            out.flush()
            os.fsync(out.fileno())
            have[d["doc"]] = r
            self.record(r, s)

    def process(self, s, docs, path):
        have = done_docs(path)
        with open(path, "a", encoding="utf-8") as out:
            for k, d in enumerate(docs):
                self.done += 1
                self.read_missing(d, have, out, s)
                check_first(self.model, s == SETS[0], k, docs, have)

        return have


def run_model(model, data):
    tag = re.sub(r"[^A-Za-z0-9._-]", "_", model)
    os.makedirs(os.path.join("out", tag), exist_ok=True)
    total = sum(len(v) for v in data.values())
    progress = Progress(model, total)
    for s in SETS:
        have = progress.process(s, data[s], os.path.join("out", tag, s + ".jsonl"))
    if SETS == ["fresh1"]:
        log("chat requests {}".format(sum(r["calls"] for r in have.values())))
    log("MODEL_DONE " + model)
    try:
        requests.post(URL + "/api/generate", json={"model": model, "keep_alive": 0}, timeout=120)
    except Exception as e:
        log("unload failed " + type(e).__name__)


def main():
    models = sys.argv[1:]
    assert models, __doc__
    data = {}
    for s in SETS:
        with open(os.path.join("data", s + ".jsonl"), encoding="utf-8") as source:
            data[s] = list(map(json.loads, source))
    log(
        "data "
        + " ".join(
            "{} {} docs {} persons".format(s, len(v), sum(len(d["persons"]) for d in v)) for s, v in data.items()
        )
    )
    for m in models:
        run_model(m, data)
    log("JOB_DONE")
    with open("done.txt", "w") as f:
        f.write("DONE\n")


if __name__ == "__main__":
    main()
