"""Host paths for the news-model tools. Directory values have a trailing slash."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from aml_paths import env_dir


DATA = env_dir("AML_DATA", "aml-data")
TRAIN = env_dir("AML_TRAIN", "aml-train")
EVAL = env_dir("AML_EVAL", "aml-eval-r4")
COLAB_HOME = env_dir("AML_COLAB_HOME", "colab/home")

LABELS = DATA + "labels/"
JD, PR, NEWS = DATA + "judgments/", DATA + "press/", DATA + "news/"   # <doc>.main.txt (press: .para.txt first)
BERT = TRAIN + "models/bert-base-chinese/"   # base model and tokenizer copied into every job
DEV2 = TRAIN + "data-dev2/"                  # second dev set: split.json (labels v10/ver)

# Label folders of each data round, in rank order (a later folder's label file wins). r11 built the rows of the
# retained event model (job43); r12 adds the v12 train-only documents (their ids were appended to the train list of
# split.json before the build). Train only from v7 on; dev corrections in review-current/fix.
_R11 = ["v6/ver/", "v6/npa/fin/", "v7/ver/", "v8/ver/", "v9/ver/", "v11/ver/", "review-current/fix/"]
ROUND_LABELS = {"r11": [LABELS + d for d in _R11],
                "r12": [LABELS + d for d in _R11[:-1] + ["v12/ver/", _R11[-1]]]}
ROUND = "r12"                                # the latest round; gold_merge.py reads its split.json


def round_dir(name):
    return TRAIN + "data-" + name + "/"
