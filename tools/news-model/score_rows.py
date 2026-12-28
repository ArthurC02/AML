"""Row-level scores of an event model on a rows file. Prints counts only, never text.
Usage: python -I score_rows.py <model dir> <rows.jsonl> [threshold]"""

import argparse
import json
import re
import sys
from collections import Counter
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("model")
parser.add_argument("rows")
parser.add_argument("threshold", type=float, nargs="?", default=0.3)
options = parser.parse_args()

import torch
from transformers import AutoModelForSequenceClassification

sys.path.insert(0, str(Path(__file__).parent))
import train_ev as T
from event_pooling import event_logits

mdir, f, thr = options.model, options.rows, options.threshold
model = AutoModelForSequenceClassification.from_pretrained(mdir).eval()
labels = [model.config.id2label[i] for i in range(model.config.num_labels)]
with open(f, encoding="utf-8") as source:
    rows = list(map(json.loads, source))
A = re.compile("[可得]上訴|[可得]抗告")
M = re.compile("(?<![可得])上訴|(?<![可得])抗告|再審|更審|發回")
tp = Counter()
fp = Counter()
fn = Counter()
app_only = [0, 0]
prior_neg = [0, 0]


def score(row, probabilities):
    pred = {label for i, label in enumerate(labels) if probabilities[i] >= thr}
    gold = set(row["labels"])
    tp.update(pred & gold)
    fp.update(pred - gold)
    fn.update(gold - pred)
    if A.search(row["sentence"]) and not M.search(row["sentence"]):
        app_only[0] += 1
        app_only[1] += bool(pred & {"Appeal", "Appeal-Negated"})
    if "prior" not in gold:
        prior_neg[0] += 1
        prior_neg[1] += "prior" in pred


@torch.no_grad()
def score_batch(batch):
    enc = [T.pair_ids(r["mention"], r["sentence"]) for r in batch]
    e, _ = T.encode([(i, s, []) for i, s in enc], labels)
    p = event_logits(model, e).sigmoid()
    for row, probabilities in zip(batch, p, strict=False):
        score(row, probabilities)


for k in range(0, len(rows), 32):
    score_batch(rows[k : k + 32])
T_, F_, N_ = sum(tp.values()), sum(fp.values()), sum(fn.values())


def f1(a, b, c):
    return 2 * a / (2 * a + b + c) if a else 0.0


print(f"rows {len(rows)} thr {thr} micro tp {T_} fp {F_} fn {N_} F1 {f1(T_, F_, N_):.3f}")
for label in sorted(set(tp) | set(fp) | set(fn)):
    print(
        f"  {label:24s} tp {tp[label]:3d} fp {fp[label]:3d} fn {fn[label]:3d} F1 {f1(tp[label], fp[label], fn[label]):.2f}"
    )
print(f"appealable-only rows {app_only[0]}: model says Appeal on {app_only[1]}")
print(f"rows without gold prior {prior_neg[0]}: model says prior on {prior_neg[1]}")
