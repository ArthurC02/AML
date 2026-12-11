"""Package and run a Colab L4 Gemma product reading. Keep one immutable response per eligible document."""
import argparse
import hashlib
import http.client
import json
import os
from pathlib import Path
import sys
import time

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "labels"))
ON_VM = __name__ == "__main__" and Path(__file__).name == "infer.py"
if not ON_VM:
    from product_labels import BRIEF

MODEL = "gemma4:12b-it-q4_K_M"
OPTIONS = {"temperature": 0, "seed": 1, "num_ctx": 24576, "num_predict": 4096}
PROMPT = Path("prompt.txt").read_text(encoding="utf8") if ON_VM else BRIEF + '\nReturn [{"doc":"1","spans":[],"links":[]}] if no named product occurs.\n'
SETTINGS = dict(model=MODEL, options=OPTIONS, think=False, stream=False, format="json")


def call(port, path, payload=None):
    client = http.client.HTTPConnection("127.0.0.1", port, timeout=1800)
    try:
        body = json.dumps(payload, ensure_ascii=False).encode() if payload else None
        client.request("POST" if body else "GET", path, body, {"Content-Type": "application/json"})
        response = client.getresponse()
        data = response.read()
        if response.status != 200:
            raise OSError("local server error")
        return json.loads(data)
    finally:
        client.close()


def request(text, port, settings):
    document = json.dumps([{"doc": "1", "text": text}], ensure_ascii=False)
    payload = dict(settings, messages=[dict(role="user", content=PROMPT + document)])
    start = time.monotonic()
    for attempt in range(1, 4):
        try:
            result = call(port, "/api/chat", payload)
            content = result["message"]["content"]
            if isinstance(content, str) and content.strip():
                return dict(answer=content, seconds=time.monotonic() - start, attempts=attempt,
                            stop=result.get("done_reason"), input_tokens=result.get("prompt_eval_count"),
                            output_tokens=result.get("eval_count"))
        except (OSError, http.client.HTTPException, ValueError, KeyError, TypeError):
            pass
        if attempt < 3:
            time.sleep(2)
    return dict(answer=None, seconds=time.monotonic() - start, attempts=3)


def key(doc, text):
    return hashlib.sha256(json.dumps([doc, text], ensure_ascii=False).encode()).hexdigest()


def prepare(labels, job, long_context):
    from product_registers import eligible_records

    job.mkdir(parents=True, exist_ok=False)
    inputs = []
    for split in ("train", "dev"):
        for doc, text, _ in eligible_records(labels, (split,)):
            inputs.append(dict(key=key(doc, text), split=split, text=text))
    script = Path(__file__).resolve()
    runner = script.parents[1] / "llm-stage/jobs/infer/run.sh"
    (job / "run.sh").write_text(runner.read_text(encoding="utf8"), encoding="utf8", newline="\n")
    (job / "infer.py").write_bytes(script.read_bytes())
    environment = f"MODELS={MODEL}\nOLLAMA_NO_CLOUD=1\nLONG_CONTEXT={int(long_context)}\n"
    (job / "job.env").write_text(environment, encoding="utf8", newline="\n")
    (job / "inputs.json").write_text(json.dumps(inputs, ensure_ascii=False), encoding="utf8")
    (job / "prompt.txt").write_text(PROMPT, encoding="utf8", newline="\n")
    print("documents", len(inputs))


def infer():
    models = call(11434, "/api/tags")["models"]
    digest = next((m["digest"] for m in models if m["name"].lower() == MODEL.lower()), None)
    if not digest:
        raise SystemExit("required model unavailable")
    out = Path("out")
    out.mkdir(exist_ok=True)
    inputs = json.loads(Path("inputs.json").read_bytes())
    settings = reading_settings(os.environ["LONG_CONTEXT"] == "1")
    config = dict(settings=settings, prompt=PROMPT, digest=digest)
    marker = out / "config.json"
    if marker.exists() and json.loads(marker.read_bytes()) != config:
        raise SystemExit("model or prompt changed")
    marker.write_text(json.dumps(config), encoding="utf8")
    for i, row in enumerate(inputs, 1):
        directory = out / row["split"]
        directory.mkdir(exist_ok=True)
        target = directory / (row["key"] + ".json")
        if target.exists():
            continue
        pending = target.with_suffix(".pending")
        if pending.exists():
            try:
                result = json.loads(pending.read_bytes())
            except ValueError:
                pending.unlink()
                result = None
        else:
            result = None
        if result is None:
            result = request(row["text"], 11434, settings)
            pending.write_text(json.dumps(result, ensure_ascii=False), encoding="utf8")
        pending.rename(target)
        with Path("log.txt").open("a", encoding="utf8") as log:
            print(f"step {i}/{len(inputs)}", row["split"], round(result["seconds"], 2),
                  result["attempts"], result.get("input_tokens"), result.get("output_tokens"), file=log)
    Path("done.txt").write_text("DONE\n", encoding="utf8")


def reading_settings(long_context):
    # Keep the whole document and output allowance in one context.
    if long_context:
        return dict(SETTINGS, options=dict(OPTIONS, num_ctx=65536))
    return SETTINGS


if __name__ == "__main__":
    if ON_VM:
        infer()
    else:
        parser = argparse.ArgumentParser(description=__doc__)
        parser.add_argument("labels", type=Path)
        parser.add_argument("job", type=Path)
        parser.add_argument("--long-context", action="store_true")
        args = parser.parse_args()
        prepare(args.labels, args.job, args.long_context)
