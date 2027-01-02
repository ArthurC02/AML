import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from aml_paths import DEV_LABELS, R11_LABELS, R12_LABELS, env_dir

DATA = env_dir("AML_DATA", "aml-data")
TRAIN = env_dir("AML_TRAIN", "aml-train")
EVAL = env_dir("AML_EVAL", "aml-eval-r4")
COLAB_HOME = env_dir("AML_COLAB_HOME", "colab/home")

LABELS = DATA + "labels/"
JD, PR, NEWS = DATA + "judgments/", DATA + "press/", DATA + "news/"
BERT = TRAIN + "models/bert-base-chinese/"
DEV2 = TRAIN + "data-dev2/"

ROUND_LABELS = {
    "r11": [LABELS + d + "/" for d in R11_LABELS],
    "r12": [LABELS + d + "/" for d in R12_LABELS],
}
ROUND = "r12"


def round_dir(name):
    return TRAIN + "data-" + name + "/"
