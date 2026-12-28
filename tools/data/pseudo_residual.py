import hashlib
import json
import pathlib
import random

from pseudo_shared import CJK, CUE, trie_regex


class Ner:
    def __init__(self, d):
        import numpy
        import onnxruntime

        self.np = numpy
        self.s = onnxruntime.InferenceSession(str(pathlib.Path(d) / "model.onnx"), providers=["CPUExecutionProvider"])
        self.vocab = {w: i for i, w in enumerate(pathlib.Path(d, "vocab.txt").read_text(encoding="utf-8").split("\n"))}
        cfg = json.loads(pathlib.Path(d, "config.json").read_text(encoding="utf-8"))
        self.labels = {int(k): v for k, v in cfg["id2label"].items()}
        self.unk, self.cls, self.sep = self.vocab["[UNK]"], self.vocab["[CLS]"], self.vocab["[SEP]"]

    def _run_batch(self, chunk):
        np = self.np
        length = max(len(x) for x in chunk) + 2
        inp = np.zeros((len(chunk), length), dtype=np.int64)
        att = np.zeros_like(inp)
        for k, x in enumerate(chunk):
            inp[k, : len(x) + 2] = [self.cls, *x, self.sep]
            att[k, : len(x) + 2] = 1
        lo = self.s.run(["logits"], {"input_ids": inp, "attention_mask": att, "token_type_ids": np.zeros_like(inp)})[0]
        e = np.exp(lo - lo.max(-1, keepdims=True))
        return e / e.sum(-1, keepdims=True)

    def _extract_spans(self, pos, lab, prob, min_p):  # noqa: PLR0913
        out, i = [], 0
        while i < len(pos):
            name = self.labels[lab[i]]
            if not name.startswith("B-PER"):
                i += 1
                continue
            j = i + 1
            while j < len(pos) and self.labels[lab[j]] == "I" + name[1:]:
                j += 1
            if min(prob[i:j]) >= min_p:
                out.append((pos[i], pos[j - 1] + 1))
            i = j
        return out

    def spans(self, text, win=510, step=448, batch=8, min_p=0.0):  # noqa: PLR0913
        pos = [i for i, ch in enumerate(text) if not ch.isspace()]
        ids = [self.vocab.get(text[i].lower() if text[i].isascii() else text[i], self.unk) for i in pos]
        starts = list(range(0, max(1, len(ids) - win + step), step)) or [0]
        lab, prob = [0] * len(ids), [0.0] * len(ids)
        for b in range(0, len(starts), batch):
            sb = starts[b : b + batch]
            chunk = [ids[s : s + win] for s in sb]
            probs = self._run_batch(chunk)
            for k, s in enumerate(sb):
                for j in range(0 if s == 0 else (win - step) // 2, len(chunk[k])):
                    lab[s + j], prob[s + j] = int(probs[k, j + 1].argmax()), float(probs[k, j + 1].max())
        return self._extract_spans(pos, lab, prob, min_p)


def cue_names(text):
    return [m.span(1) for m in CUE.finditer(text)]


def uncovered(text, found, ps):
    cover = set()
    for x in ps.finditer(text):
        cover.update(range(*x.span()))
    hits = [(s, e) for s, e in found if len(CJK.findall(text[s:e])) >= 2 and not cover & set(range(s, e))]
    return len(hits), {hashlib.sha256(text[s:e].encode()).hexdigest() for s, e in hits}


def _tally(texts, finder, ps):
    docs = total = 0
    dist = set()
    for t in texts:
        k, h = uncovered(t, finder(t), ps)
        docs += k > 0
        total += k
        dist |= h
    return f"texts {len(texts)}, with candidates {docs}, candidates {total}, distinct {len(dist)}"


def residual_raw(texts, tables, ner=None, sample=0):  # noqa: PLR0913
    ps = trie_regex({v for v in tables["map"].values() if len(v) >= 2} | set(tables["latin"].values()))
    out = {"cue detector": _tally(texts, cue_names, ps)}
    if ner and sample:
        pick = random.Random(1).sample(range(len(texts)), min(sample, len(texts)))
        out["NER sample"] = _tally([texts[i][:3000] for i in pick], ner.spans, ps)
    return out
