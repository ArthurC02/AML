import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from aml_paths import env_dir

DATA = env_dir("AML_DATA", "aml-data")
TRAIN = env_dir("AML_TRAIN", "aml-train")
EVAL = env_dir("AML_EVAL", "aml-eval-r4")
COLAB_HOME = env_dir("AML_COLAB_HOME", "colab/home")

LABELS = DATA + "labels/"
JD, PR, NEWS = DATA + "judgments/", DATA + "press/", DATA + "news/"
BERT = TRAIN + "models/bert-base-chinese/"
DEV2 = TRAIN + "data-dev2/"

_R11 = ["v6/ver/", "v6/npa/fin/", "v7/ver/", "v8/ver/", "v9/ver/", "v11/ver/", "review-current/fix/"]
ROUND_LABELS = {
    "r11": [LABELS + d for d in _R11],
    "r12": [LABELS + d for d in [*_R11[:-1], "v12/ver/", _R11[-1]]],
}
ROUND = "r12"


def round_dir(name):
    return TRAIN + "data-" + name + "/"
