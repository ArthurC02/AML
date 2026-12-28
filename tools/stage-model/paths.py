import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from aml_paths import env_dir

DATA = env_dir("AML_DATA", "aml-data")
TRAIN = env_dir("AML_TRAIN", "aml-train")
EVAL = env_dir("AML_EVAL", "aml-eval-r4")
WORK = env_dir("AML_STAGE_WORK", "stage-clf", root=TRAIN)
STAGE_EVAL_OUT = env_dir("AML_STAGE_EVAL_OUT", "eval-sys/out")
HELD = {"v11", "accept5"}


def held(names):
    return sorted({n.lower() for n in names} & HELD)


assert held(["Accept5", "V11", "dev"]) == ["accept5", "v11"]

REPORT = TRAIN + "measurements/report/"
COURT = TRAIN + "measurements/court/"
R12 = TRAIN + "data-r12/"
DOWNLOADS = TRAIN + "downloads/"
BERT = TRAIN + "models/bert-base-chinese"
LABELS = DATA + "labels/"
COURT_RAW = DATA + "court/raw/"
LABEL_DIRS = [
    LABELS + d
    for d in ("v6/ver/", "v6/npa/fin/", "v7/ver/", "v8/ver/", "v9/ver/", "v11/ver/", "v12/ver/", "review-current/fix/")
]
