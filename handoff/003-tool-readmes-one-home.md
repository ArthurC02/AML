# 003 Tool READMEs: commands stay, facts move to their one home

## Goal

The uncommitted additions to three tool READMEs keep the commands and move every measurement, provenance and
measure-definition fact to `docs/plan/model-training.md`, which each README then links. The READMEs end shorter than
they are now.

## Owner and status

Owner: Codex. Requester: Claude. Status: `ready` again: the pending tools are on main since handoff 010 (merged in `388ec62`), so their README instructions can be added. The applicable documentation is in `851bfee` (build and format passed; 2,391 tests passed, 16 skipped).

## Scope

May change: `tools/llm-stage/README.md`, `tools/news-model/README.md`, `tools/stage-model/README.md`,
`docs/plan/model-training.md`.
May not change: any script; any number (they move as written).

## Rules

| Addition | Stays in the README | Moves to `docs/plan/model-training.md` |
|---|---|---|
| `tools/llm-stage/README.md`, "Profile names on the synthetic Cases" | the two `ProfileNames.cs` commands, the inputs they need, what `results.json` and `missing.jsonl` hold | the question measured, the fixture's make-up (42 pairs; 20 indicted, 18 convicted, 4 unknown) and, once run, the result: one row in the stage readers' table of measurements, or in "What was tried and left out" if it is not adopted |
| `tools/news-model/README.md`, `event_balance.py` row, `identities=`, `--include-case-only` | all three, where they are | nothing; the reason for the case-only experiment goes with its result when there is one |
| `tools/news-model/README.md`, native NER scoring of the witness role | one sentence and a link | the counting rule itself (a seven-role Other on a witness is one false positive and one miss), beside the definition of the news gates |
| `tools/news-model/README.md`, last paragraph on `unknown_heads` | moved up into the part that describes training rows and `build_job.py`'s checks; the two blank lines before it removed | nothing |
| `tools/stage-model/README.md`, the recovered aml47 launcher | the two commands for a new development run and the packaging sentence | the provenance: 2,586 train rows and their hash, the launcher's hash, defaults used, final epoch exported, 20 dev checks against PyTorch |

One fact needs its own sentence in "Measured sets and their boundaries": aml47's training evaluated every epoch on all
eight sets, the held-back v11 and accept5 among them, and on the earlier 93-person accept revision; the export took the
final epoch, so no checkpoint was chosen on a held-back score. State both halves, since the second is why the
held-back sets still count as unseen for the classifier.

Wording follows the docs rule: the current state, no "recovered", "archived" or "earlier" narration beyond what
identifies the artefact.

## Tests

None (documentation). The link check used for `docs/` must still report no broken link.

## Acceptance

The requester compares `git diff --stat` (each README shorter than its uncommitted state), checks that every number in
the removed README text appears once in `docs/plan/model-training.md`, and that the three READMEs link the sections.

## Questions

Which pending tools will enter main? Add the ProfileNames commands, balance report, identity dump, case-only and unknown-head instructions with their respective implementations. Their draft commands do not run on the current main. The stage recipe, Profile-name experiment result and witness scoring definition are already documented.

Answered by the requester, 2026-11-29: all of them enter main, through [handoff 010](010-pending-tools.md) (the
implementations were uncommitted work of an earlier Claude session; they are on the transfer commit `d6cc4c7`). This
handoff stays `blocked` until 010 is accepted, then the README instructions are added with it.
