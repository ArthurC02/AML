---
name: data-bundle
description: Move the AML training and measurement data (labels, raw texts, measured sets, rows, language-model answers) to another machine, restore it there, make the pseudonymised copy, or remove a document from every copy. Use when the user asks to pack, copy, back up, restore, pseudonymise or delete data, or names tools/data.
---

# data-bundle

Tools: `tools/data/` (`bundle.py build|verify|remove`, `pseudonymise.py`, `selfcheck.py`). Read [its README](../../../tools/data/README.md) first: it holds the exact commands.

## Rules

- The data is **sensitive personal data** (real names of people in criminal proceedings). Print and report counts and hashes only: never a name, a quote, a text fragment or a pair of real name and pseudonym. Nothing derived from the data goes into the repository.
- The **original bundle exists only encrypted** (7z AES-256 with `-mhe=on`). **The user types the password**: you give the command with `-p` and no value, they run it in their own terminal; you never see, type, store or pass it. You do not create archives yourself. After `7z t` passes, the user deletes the unencrypted folders.
- The **map file** (`PSEUDONYM-MAP.json`) lives only inside the original root, so it is encrypted with it; never in the pseudonymised root (`bundle.py verify` fails if it is there), never anywhere else.
- **A model trained on real text is as sensitive as the text.** The stage classifier and the news pair (`MODELS` in `bundle_meta.py`) go unchanged into both copies. The labelling guideline, checker and prompts are in the original only (`ORIGINAL_ONLY`, same file).
- The **pseudonymised copy is still personal data** (case numbers, dates, places and unlabelled people re-identify): same handling, encrypted at rest, in the register.
- **Held-back files** (manifest `heldback: true`) are for aggregate counts computed once; never open their texts or per-person rows.
- A **removed judgment is deleted from every copy** in the copies register (template `tools/data/COPIES.md`; the filled one lies with the archives) and from the working data, then each copy is verified and encrypted again.

## Paths

The sources are `AML_DATA`, `AML_TRAIN` and `AML_EVAL` ([what each holds](../../../docs/models/training.md#data)). The destination, the archive names and the NER folder of `pseudonymise.py --ner` (the bundle's `aml43-pair/ner`; it needs the venv's numpy and onnxruntime) are arguments. If a location is missing or does not hold what is described, stop and ask.

## Steps

- **Pack:** `selfcheck.py`; `bundle.py build <work>/original`; `pseudonymise.py <work>/original <work>/pseudonymised --map <work>/original/PSEUDONYM-MAP.json [--ner <dir>] --extend` (report its residual counts, before and after); `bundle.py verify` both; give the user the 7z commands from the README; register the copies.
- **Restore:** the user extracts (`7z x -p`); `bundle.py verify <root>`; set the variables as the README says, with `AML_EVAL` on a **copy** of `<root>/aml-eval`, since the evaluator writes there; fetch the base model's weights (not bundled); rebuild the news pair's caches; register the copy.
- **Remove:** for every registered copy, once the user has decrypted it: delete by hand the document's line in `court/list.jsonl` (the tool cannot find it: README, "Remove a judgment from every copy"), `bundle.py remove <doc id> <root>`, `bundle.py verify <root>`; the user encrypts again and deletes the folder; note the removal (sha256 of the id). `NOT FULLY REMOVED` leaves the exit code at 0: check the files it counts. `remove` edits neither the models nor the guideline and prompts: tell the owner.
- **After changing a tool that reads new data:** extend `CLOSURE` in `bundle_meta.py` and repeat the completeness proof of the README: rebuild the outputs from the bundle and from the working locations and compare the hashes.
