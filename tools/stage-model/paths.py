"""Host paths for the stage-model tools. Directory values have a trailing slash."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from aml_paths import env_dir


DATA = env_dir("AML_DATA", "aml-data")
TRAIN = env_dir("AML_TRAIN", "aml-train")
EVAL = env_dir("AML_EVAL", "aml-eval-r4")
WORK = env_dir("AML_STAGE_WORK", "stage-clf", root=TRAIN)
STAGE_EVAL_OUT = env_dir("AML_STAGE_EVAL_OUT", "eval-sys/out")  # tools/Aml.StageEval's out= (gold.py verify)
HELD = {"v11", "accept5"}  # held-back sets: no tool verifies, relabels or looks them up (gold.py, recheck.py)


def held(names):
    """The held-back sets among names, compared in lower case (Windows opens Accept5.jsonl as accept5.jsonl)."""
    return sorted({n.lower() for n in names} & HELD)


assert held(["Accept5", "V11", "dev"]) == ["accept5", "v11"]

REPORT = TRAIN + "measurements/report/"   # <set>-stage.jsonl: the evaluator's reference documents
COURT = TRAIN + "measurements/court/"     # court press-release evaluation sets <set>.jsonl
R12 = TRAIN + "data-r12/"                 # prep_r12 output: split.json, ner-train.jsonl, ev-train.jsonl
DOWNLOADS = TRAIN + "downloads/"          # Colab job downloads (score_one.py)
BERT = TRAIN + "models/bert-base-chinese"  # tokenizer used for the token budget
LABELS = DATA + "labels/"
COURT_RAW = DATA + "court/raw/"           # <doc>.main.txt of gathered court releases
# prep_r12.LABEL_DIRS, in rank order (a later folder's label file wins); prep_stage.py appends v10/ver.
LABEL_DIRS = [LABELS + d for d in ("v6/ver/", "v6/npa/fin/", "v7/ver/", "v8/ver/", "v9/ver/", "v11/ver/", "v12/ver/", "review-current/fix/")]
