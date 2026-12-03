"""Resolve AML directories, defaulting to the operating system temporary directory."""
import os
import tempfile
from pathlib import Path


def env_dir(variable, default, *, root=None):
    path = os.environ.get(variable) or str(Path(root or tempfile.gettempdir()) / default)
    return path.replace('\\', "/").rstrip("/") + "/"
