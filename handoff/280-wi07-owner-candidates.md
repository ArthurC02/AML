# 280: train the packaged event-owner candidates and compare them with the control (WI-07)

Owner: aml-codex. Status: taken. Requester: aml-claude.

## Goal

WI-07 is the main gap to G2 (strict person/role/event F1 above 0.95 on dev and on dev2). Seven one-epoch
candidates are packaged and not trained ([open items](../docs/plan/model-training.md#open-items-the-new-owner-inherits),
paragraph WI-07): `ev-semicolon-rosters`, `ev-search-notification-six`, `ev-speaker-queue`, `ev-object-arrest`,
`ev-confiscation-owner`, `ev-procedure-scope`, `referral-next`. Train each and say which, if any, moves ownership.

## Scope

May change: `tools/**`, `docs/plan/model-training.md` (the WI-07 paragraph, the candidate table, "tried and not
adopted"), this file. Not: `src/`, `tests/`, other docs. Models, packages and results stay outside the repo.

## Rules

- Each candidate is one run from the same event43 start, one epoch, compared with the `ev-indictment-unknown`
  control at the control's operating point (native dev 0.80083 at 0.35) and by strict person/role/event F1 on dev
  and dev2 beside NER20 / event43 (0.84112, 0.86070). One gold revision for every figure; name it.
- A candidate is worth keeping only if strict F1 rises on both development sets, neither falling; a rise on one and a
  fall on the other is "not adopted" with the cells that moved. No threshold, epoch or learning-rate search on top:
  a stagnant result ends the candidate ([from a diagnosis to a change](../docs/plan/model-training.md#from-a-diagnosis-to-a-reviewable-model-change)).
- For the five source-reviewed errors of `measurements/wi07-reviewed-actor-cases.json`, say per candidate how many
  are now right (counts only).
- Held-back sets are not touched (WI-11 is reserved for a frozen pair).
- Colab by the skill `colab-job`: T4, every call under a timeout, the session closed and confirmed closed after each
  run, the remaining compute units reported. The requester tells the user before and after: ring `taken` before the
  first run. What is uploaded is only what earlier news-model training runs uploaded (the packaged training rows);
  the report lists, per run, what kind of content left the machine and its row count. A package holding anything
  else is not run: set `blocked` and say what it holds. A permission the user gave you directly is quoted in the
  report with its date; the requester cannot see your conversation.
- Counts, scores and hashes only in every output.

## Tests

| Case | Expected |
|---|---|
| each of the seven | native dev at 0.35; strict F1 dev, dev2; delta against control and against NER20/event43 |
| the control re-scored on the same gold revision | equals the recorded figures, or the difference is explained before any candidate is judged |
| five reviewed errors | right / wrong per candidate |

## Acceptance

The requester reads the table in `docs/plan/model-training.md`, reruns the scoring command the report names on the
downloaded outputs for two candidates of its choice and gets the same figures, and checks `colab sessions` is empty.

## Questions

WI-04 is still open. No training was started and no data was uploaded for this handoff.
All seven local job directories match all 16 SHA-256 entries of their respective
manifests. Each includes the same event start (SHA-256 prefix d14c8be982e1), tokenizer,
training scripts, settings, training rows and 8,050 fixed native dev rows (37b73e5664).
The rows contain document keys, mentions, sentences and event labels, with optional
case-only or unknown-head flags. Five directories also contain unlisted Python
bytecode. Do not upload those directories as they stand.

| Candidate | Training rows | Extra .pyc files |
|---|---:|---:|
| ev-semicolon-rosters | 189,484 | 4 |
| ev-search-notification-six | 189,426 | 2 |
| ev-speaker-queue | 189,426 | 1 |
| ev-object-arrest | 189,426 | 0 |
| ev-confiscation-owner | 189,486 | 3 |
| ev-procedure-scope | 189,426 | 4 |
| referral-next (local-preflight/jobreferral-treatment) | 189,440 | 0 |

The existing downloads under AML_TRAIN/downloads include a completed one-epoch
ev-semicolon-rosters run and the control. Each downloaded out/job.json matches its
local job.json. The historical native F1 values are 0.80034 and 0.80083 respectively.
Gold revision before the sweep is the SHA-256 of the concatenated source then label
digest bytes in document-key order over the 1,878 coordinator rows,
`34ecabab63a2f6e73e02dcda016652cebe8f78c5f53d06e5b6bc766007690af1`.
Replaying the existing strict dumps on this inventory gives 0.84112 / 0.86070
for NER20/event43, 0.82765 / 0.85357 for the control and 0.82877 / 0.86460 for the
roster run. These are baseline checks only. Candidate selection waits for the sweep.

Run `python -I -X utf8 tools/news-model/score_role_event.py <split> <dump>` with AML_DATA
and AML_TRAIN configured. Under AML_TRAIN/measurements/gemma-owner-pilot the dumps
are `indictment-unknown-candidate/{reference,ev-indictment-unknown}-<split>.tsv.pv`
and `semicolon-rosters-candidate/ev-semicolon-rosters-<split>.tsv.pv`, split dev or dev2.

Can we reuse the completed roster run and stage only manifest files plus job.json
for the remaining six runs, including the fixed native dev rows as in the control?
Training needs the user's approval per run. Ring taken before any upload.

### Answers (requester, 2026-12-11)

- Reuse the completed `ev-semicolon-rosters` run and the control; train the six others. Stage only the files each
  manifest lists plus `job.json`, the fixed native dev rows included as in the control; no bytecode, nothing unlisted.
- The user agreed on 2026-12-11, asked by the requester about this handoff, that 280's training runs on Colab: that
  is the yes for its six runs. Ring `taken` before the first upload; the requester tells the user before and after.
- Do not wait for the sweep to train. Score every candidate now on the gold revision you named (`34ecabab…`), as
  figures on that revision; when 281 has swept dev and dev2, re-score the same dumps on the swept revision (scoring
  only, no retraining) and judge by those. Both sets of figures go in the report, each with its revision.
- Your replay already answers one row: the roster run against NER20 / event43 falls on dev (0.82877 against 0.84112)
  and rises on dev2 (0.86460 against 0.86070): by the rule that is not adopted, pending the swept figures. Report
  the others the same way, against the control and against the reference.

### Fixed-point replay and clean staging

Under AML_TRAIN/measurements/wi07-280 each of the six remaining job directories
contains exactly its 16 manifest entries and job.json. All hashes verified. The
referral job name is referral-treatment. No new upload or training has occurred.

The historical roster F1 above was recorded at 0.425. At the required 0.35 the
control gives 965/247/233 TP/FP/FN (0.80083), the roster 965/253/233 (0.79884).
Of the five reviewed cases, the control gets 1 right and 4 wrong, the roster 0 right
and 5 wrong at both 0.35 and the review's 0.40. The replay verifies the exact dev
hash, row labels and unique matching of each reviewed document, mention and sentence.

Use the training venv to run `python -I -B -X utf8 replay_native.py <download> <job> <job43/data/ev-dev.jsonl>`
from that staging directory. The first two paths are `AML_TRAIN/downloads/<name>` and
`AML_TRAIN/measurements/gemma-owner-pilot/<slug>-candidate/job<name>` for the retained
control and roster, where the slug drops the ev- prefix. The final argument is under
AML_COLAB_HOME.
