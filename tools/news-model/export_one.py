"""Exports one token/sequence-classification model dir to <out>/model.onnx with its config and vocab; checks ORT against torch.
Usage: export_one.py <model dir> <out dir> [aml_input]"""

import argparse
import json
import os
import shutil
import sys
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("source")
parser.add_argument("out")
parser.add_argument("aml_input", nargs="?")
options = parser.parse_args()

import numpy as np
import onnxruntime as ort
import torch
from transformers import AutoModelForSequenceClassification, AutoModelForTokenClassification, AutoTokenizer

sys.path.insert(0, str(Path(__file__).parent))
from event_pooling import EventExport
from ner_document import NerExport, load_head

src, out = options.source, options.out
os.makedirs(out, exist_ok=True)
with open(f"{src}/config.json", encoding="utf8") as source:
    cfg = json.load(source)
ner = any("TokenClassification" in name for name in cfg.get("architectures", []))
cls = AutoModelForTokenClassification if ner else AutoModelForSequenceClassification
tok = AutoTokenizer.from_pretrained(src)
model = cls.from_pretrained(src).eval()
document_roles = ner and cfg.get("aml_ner_document_roles", False)
if document_roles:
    model = NerExport(model).eval()
if not ner and getattr(model.config, "aml_pooling", "cls") not in (None, "cls"):
    model = EventExport(model).eval()
enc = tok("甲乙丙", "丁戊【甲乙丙】己庚辛壬癸", return_tensors="pt")
names = ["input_ids", "attention_mask", "token_type_ids"]
args = tuple(enc[n] for n in names)
outputs = ["logits", "hidden"] if document_roles else ["logits"]
axes = {**{n: {0: "batch", 1: "seq"} for n in names}, "logits": {0: "batch", 1: "seq"} if ner else {0: "batch"}}
if document_roles:
    axes["hidden"] = {0: "batch", 1: "seq"}
torch.onnx.export(
    model,
    args,
    f"{out}/model.onnx",
    input_names=names,
    output_names=outputs,
    dynamo=False,
    dynamic_axes=axes,
    opset_version=17,
)
reference = model(*args)
refs = [r.detach().numpy() for r in reference] if document_roles else [reference.logits.detach().numpy()]
got = ort.InferenceSession(f"{out}/model.onnx").run(None, {n: a.numpy() for n, a in zip(names, args, strict=False)})
print("max abs diff", max(float(np.abs(a - b).max()) for a, b in zip(refs, got, strict=False)))
for actual, expected in zip(got, refs, strict=False):
    np.testing.assert_allclose(actual, expected, atol=1e-4, rtol=1e-3)
if document_roles:
    head = load_head(src)
    features = torch.randn(2, 3, cfg["hidden_size"] + len(cfg["aml_ner_document_role_labels"]))
    mask = torch.tensor([[1.0, 1.0, 0.0], [1.0, 1.0, 1.0]])
    torch.onnx.export(
        head,
        (features, mask),
        f"{out}/document-roles.onnx",
        input_names=["features", "mask"],
        output_names=["bias"],
        dynamo=False,
        opset_version=17,
        dynamic_axes={
            "features": {0: "groups", 1: "mentions"},
            "mask": {0: "groups", 1: "mentions"},
            "bias": {0: "groups"},
        },
    )
    actual = ort.InferenceSession(f"{out}/document-roles.onnx").run(
        None, {"features": features.numpy(), "mask": mask.numpy()}
    )[0]
    np.testing.assert_allclose(actual, head(features, mask).detach().numpy(), atol=1e-5, rtol=1e-4)
if options.aml_input is not None:
    cfg["aml_input"] = options.aml_input
with open(f"{out}/config.json", "w", encoding="utf8") as target:
    json.dump(cfg, target, ensure_ascii=False, indent=2)
vocab = f"{src}/vocab.txt"
shutil.copy(vocab if os.path.exists(vocab) else "models/bert-base-chinese/vocab.txt", f"{out}/vocab.txt")
