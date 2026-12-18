"""Locate a single stage source in the checkout or in a pruning copy."""
from pathlib import Path

STAGE = "src/Aml.Core/PublicTextReading/Stages"


def source(root, name):
    folder = Path(root) / STAGE
    matches = sorted(p for p in folder.rglob(name) if p.is_file())
    if not matches:
        raise SystemExit(f"missing {name} under {folder}")
    if len(matches) > 1:
        raise SystemExit(f"ambiguous {name}: " + ", ".join(str(p) for p in matches))
    return matches[0]
