import os
import tempfile
from pathlib import Path


DEV_LABELS = ("v6/ver", "v6/npa/fin", "v7/ver", "review-current/fix")
R11_LABELS = (*DEV_LABELS[:-1], "v8/ver", "v9/ver", "v11/ver", DEV_LABELS[-1])
R12_LABELS = (*R11_LABELS[:-1], "v12/ver", R11_LABELS[-1])


def env_dir(variable, default, *, root=None):
    path = os.environ.get(variable) or str(Path(root or tempfile.gettempdir()) / default)
    return path.replace("\\", "/").rstrip("/") + "/"
