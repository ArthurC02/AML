import argparse
import json
import os
import random
import re
import time
from collections import Counter

STAGES = ["UNKNOWN", "ALLEGED", "WANTED", "INDICTED", "DISMISSED", "CONVICTED", "ACQUITTED"]
MARK = re.compile(r"(\[unused[12]\])")


def enc(tok, s):
    def tokens(piece):
        if piece in ("[unused1]", "[unused2]"):
            return [tok.convert_tokens_to_ids(piece)]
        return tok.encode(piece, add_special_tokens=False)

    return [token for piece in MARK.split(s) if piece for token in tokens(piece)]


def ids(tok, r, max_len):
    name = enc(tok, r["name"])[:32]
    ev = enc(tok, r["evidence"])[: max_len - 3 - len(name)]
    return [tok.cls_token_id, *name, tok.sep_token_id, *ev, tok.sep_token_id], len(name) + 2


def macro_f1(gold, pred):
    labels = set(gold) | set(pred)
    f = []
    for c in labels:
        tp = sum(g == p == c for g, p in zip(gold, pred, strict=False))
        fp = sum(p == c != g for g, p in zip(gold, pred, strict=False))
        fn = sum(g == c != p for g, p in zip(gold, pred, strict=False))
        f.append(2 * tp / max(1, 2 * tp + fp + fn))
    return sum(f) / max(1, len(f))


def arguments():
    a = argparse.ArgumentParser()
    a.add_argument("--data", default="data")
    a.add_argument("--out", default="out")
    a.add_argument("--model", default="bert-base-chinese")
    a.add_argument("--epochs", type=int, default=4)
    a.add_argument("--lr", type=float, default=3e-5)
    a.add_argument("--batch", type=int, default=16)
    a.add_argument(
        "--accum", type=int, default=1, help="gradient accumulation: micro-batch = batch / accum (OOM fallback)"
    )
    a.add_argument("--max-len", type=int, default=512)
    a.add_argument("--seed", type=int, default=1)
    a.add_argument("--class-weights", action="store_true")
    a.add_argument("--sets", default="dev,dev2,v9")
    a.add_argument(
        "--heldback", action="store_true", help="evaluate v11 once after the last epoch, aggregate counts only"
    )
    a.add_argument("--save", default="", help="folder for the final weights and tokenizer (none by default)")
    a.add_argument("--train-limit", type=int, default=0)
    a.add_argument("--eval-limit", type=int, default=0)
    args = a.parse_args()
    sets = args.sets.split(",")
    if "v11" in sets:
        a.error("v11 is held back: use --heldback, not --sets")
    return args, sets


def load_data(args, sets, tok):
    def load(n, k):
        with open(os.path.join(args.data, n + ".jsonl"), encoding="utf-8") as source:
            return [json.loads(line) for line in source][: k or None]

    data = {
        "train": load("train", args.train_limit),
        **{s: load(s, args.eval_limit) for s in sets + ["v11"] * args.heldback},
    }
    for r in (row for rows in data.values() for row in rows):
        r["ids"], r["seg"] = ids(tok, r, args.max_len)
        r["y"] = STAGES.index(r["stage"])
    print(
        "rows",
        {k: len(v) for k, v in data.items()},
        "at max length",
        {k: sum(len(r["ids"]) >= args.max_len for r in v) for k, v in data.items()},
        "train labels",
        dict(Counter(r["stage"] for r in data["train"])),
        flush=True,
    )
    return data


def counts(tag, rows, pred):
    gold = [r["stage"] for r in rows]
    kinds = sorted({r["kind"] for r in rows})
    per_kind = " ".join(
        "{} {}/{}".format(
            k,
            sum((g == p for r, g, p in zip(rows, gold, pred, strict=False) if r["kind"] == k)),
            sum(r["kind"] == k for r in rows),
        )
        for k in kinds
    )
    print(
        f"{tag}: acc {sum((g == p for g, p in zip(gold, pred, strict=False))) / max(1, len(rows)):.3f} ({sum((g == p for g, p in zip(gold, pred, strict=False)))}/{len(rows)}) macro-F1 {macro_f1(gold, pred):.3f} | {per_kind}",
        flush=True,
    )


class StageTraining:
    def __init__(self, args, data, dev):
        import torch
        from transformers import AutoModelForSequenceClassification

        model = AutoModelForSequenceClassification.from_pretrained(args.model, num_labels=len(STAGES)).to(dev)
        cnt = Counter(r["y"] for r in data["train"])
        w = None
        if args.class_weights:
            weights = [len(data["train"]) / (len(STAGES) * cnt[c]) if cnt[c] else 0.0 for c in range(len(STAGES))]
            w = torch.tensor(weights).to(dev)
        self.loss_fn = torch.nn.CrossEntropyLoss(weight=w)
        opt = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=0.01)
        steps = args.epochs * ((len(data["train"]) + args.batch - 1) // args.batch)
        sched = torch.optim.lr_scheduler.LambdaLR(
            opt, lambda s: min(1, (s + 1) / max(1, 0.06 * steps)) * max(0.0, (steps - s) / steps)
        )
        amp = dev == "cuda"
        self.model, self.dev, self.amp = model, dev, amp
        self.opt, self.sched = opt, sched
        self.scaler = torch.amp.GradScaler("cuda", enabled=amp)
        self.micro, self.steps, self.args = args.batch // args.accum, steps, args
        os.makedirs(args.out, exist_ok=True)
        self.t0, self.step = time.time(), 0

    def batches(self, rows, bs, shuffle):
        import torch

        order = list(range(len(rows)))
        if shuffle:
            random.shuffle(order)
        else:
            order.sort(key=lambda i: len(rows[i]["ids"]))
        for k in range(0, len(order), bs):
            idx = order[k : k + bs]
            L = max(len(rows[i]["ids"]) for i in idx)
            x = torch.tensor([rows[i]["ids"] + [0] * (L - len(rows[i]["ids"])) for i in idx])
            t = torch.tensor([[0] * rows[i]["seg"] + [1] * (L - rows[i]["seg"]) for i in idx]) * (x != 0)
            y = torch.tensor([rows[i]["y"] for i in idx])
            yield idx, x.to(self.dev), (x != 0).long().to(self.dev), t.to(self.dev), y.to(self.dev)

    def predict(self, rows):
        import torch

        by_row = {}
        for idx, x, m, t, _ in self.batches(rows, 32, False):
            with torch.no_grad(), torch.autocast(self.dev, dtype=torch.float16, enabled=self.amp):
                q = self.model(input_ids=x, attention_mask=m, token_type_ids=t).logits.float().softmax(-1).tolist()
            by_row.update(zip(idx, q, strict=True))
        probs = [by_row[i] for i in range(len(rows))]
        return [STAGES[max(range(len(STAGES)), key=p.__getitem__)] for p in probs], probs

    def update(self, x, m, t, y):
        import torch

        micro = self.micro
        for k in range(0, len(y), micro):
            with torch.autocast(self.dev, dtype=torch.float16, enabled=self.amp):
                batch = slice(k, k + micro)
                logits = self.model(input_ids=x[batch], attention_mask=m[batch], token_type_ids=t[batch]).logits.float()
                loss = self.loss_fn(logits, y[batch]) * len(y[batch]) / len(y)
            self.scaler.scale(loss).backward()
        self.scaler.unscale_(self.opt)
        torch.nn.utils.clip_grad_norm_(self.model.parameters(), 1.0)
        self.scaler.step(self.opt)
        self.scaler.update()
        self.sched.step()
        self.opt.zero_grad()
        self.step += 1
        if self.step % 50 == 0:
            print(
                f"step {self.step}/{self.steps} loss {loss.item() * self.args.accum:.4f} {time.time() - self.t0:.0f}s",
                flush=True,
            )

    def measure(self, rows, s, ep):
        pred, probs = self.predict(rows)
        with open(os.path.join(self.args.out, f"pred-{s}-e{ep}.jsonl"), "w", encoding="utf-8") as f:
            for r, p, q in zip(rows, pred, probs, strict=False):
                row = {key: r[key] for key in ("doc", "person", "kind")}
                row.update(gold=r["stage"], pred=p, probs=[round(v, 4) for v in q])
                f.write(json.dumps(row) + "\n")
        counts(f"epoch {ep} {s}", rows, pred)

    def epoch(self, data, sets, ep):
        rows = data["train"]
        self.model.train()
        for _, x, m, t, y in self.batches(rows, self.args.batch, True):
            self.update(x, m, t, y)
        self.model.eval()

        for s in sets:
            self.measure(data[s], s, ep)

    def fit(self, data, sets, tok):
        args, model, t0 = self.args, self.model, self.t0
        for ep in range(1, args.epochs + 1):
            self.epoch(data, sets, ep)
        if args.heldback:
            counts(f"heldback v11 after epoch {args.epochs}", data["v11"], self.predict(data["v11"])[0])
        if args.save:
            model.save_pretrained(args.save)
            tok.save_pretrained(args.save)
            print("saved final model to", args.save, flush=True)
        print(f"DONE {time.time() - t0}s", flush=True)


def main():
    args, sets = arguments()
    import torch
    from transformers import AutoTokenizer

    random.seed(args.seed)
    torch.manual_seed(args.seed)
    dev = "cuda" if torch.cuda.is_available() else "cpu"
    tok = AutoTokenizer.from_pretrained(args.model)
    assert tok.convert_tokens_to_ids("[unused1]") == 1 and tok.convert_tokens_to_ids("[unused2]") == 2
    data = load_data(args, sets, tok)
    StageTraining(args, data, dev).fit(data, sets, tok)


if __name__ == "__main__":
    main()
