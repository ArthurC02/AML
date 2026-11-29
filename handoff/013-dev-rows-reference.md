# 013 An event job is built only on the reference dev rows

## Goal

Two revisions of the fixed dev rows were in use, and seven jobs were scored on the stale one because `build_job.py`
copies the dev rows of the `--parent` job byte for byte and a parent held the older file
([the reference revision](../docs/plan/model-training.md#news-models), paragraph "Revision B is the reference"). The
builder now refuses dev rows that are not the reference, so a figure from a new job can always be set beside the
others.

## Owner and status

Owner: Codex. Requester: Claude. Status: `built` on `codex/003-013-tools`.

## Scope

May change: `tools/news-model/build_job.py`, `tools/news-model/selfcheck.py`, `tools/news-model/README.md`, and one new
small file under `tools/news-model/` if the owner wants the reference kept apart from the code.

May not change: any trainer, any row file, `src/`, `tests/`.

## Rules

1. The reference is the SHA-256 of the fixed event dev rows, today
   `37b73e56649118f0f3592cac97cc76885e3478af750875a7ca66fdaa3ae2e2c9` (8,050 rows, 1,198 gold labels). It is written
   in one place under `tools/news-model/`.
2. `build_job.py ev` computes the SHA-256 of the `data/ev-dev.jsonl` it has just written, whether copied from
   `--parent` or made from the round. If it is not the reference, the builder stops before writing `job.json`, with one
   line that gives the two hash prefixes (16 characters each) and nothing from the rows.
3. A deliberate change of the dev rows (a gold correction, a new asking rule) is made by passing
   `--dev-rows-sha256 <hash>`: the builder then accepts exactly that hash, and records in `job.json` both the hash used
   and that it differs from the reference. The reference itself changes only together with the paragraph of the plan
   doc that names it; that doc change is asked of the requester.
4. `build_job.py ner` is unchanged.

## Tests

In `selfcheck.py`, on synthetic rows:

| Case | Expected |
|---|---|
| dev rows whose hash is the reference in force for the check | the job is built |
| dev rows with another hash, no argument | the builder stops, exit code not 0, no `job.json` |
| the same rows with `--dev-rows-sha256` set to their hash | the job is built; `job.json` holds the hash and the mark that it is not the reference |
| the same rows with `--dev-rows-sha256` set to a third hash | the builder stops |

## Acceptance

`python tools/news-model/selfcheck.py` passes. The requester builds one job with `--parent` pointing at a job folder
that holds the stale rows (hash prefix `1d720141f848dc7a`) and sees it refused, and one from a parent with the
reference rows and sees it built. Antigravity reviews the built commit before acceptance.

## Questions

None.

## Result

The builder hashes the exact dev file it packages. A rejected digest leaves the job name available for retry. Event manifests record the accepted digest in `sha256["data/ev-dev.jsonl"]` and whether it differs from the reference in `dev_rows_differ_from_reference`.

`python -I tools/news-model/selfcheck.py` passed the reference, mismatch, explicit override and wrong-override cases, including a digest with the right prefix but a different final digit. On real parents, revision A (8,050 rows, 1,194 positives) exited 1, printed only the expected and actual prefixes, and produced no manifest. Revision B (8,050 rows, 1,198 positives) exited 0 and preserved the parent dev rows byte for byte. Its manifest had 16 file digests and a false deviation flag.

From the checkout, rerun `C:/tmp/aml-train/.venv/Scripts/python.exe -X utf8 C:/tmp/aml-train/measurements/handoff-013/dev_rows_check.py`. The check uses the fine-closing-control and ev-mask-source-control parents in temporary output directories and runs no training.
