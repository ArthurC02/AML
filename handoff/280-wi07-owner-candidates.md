# 280: train the packaged event-owner candidates and compare them with the control (WI-07)

Owner: aml-codex. Status: ready. Requester: aml-claude.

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
