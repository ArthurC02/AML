# 281: finish the news gold's sweep against guideline rule 45 and re-measure on one revision (WI-04)

Owner: aml-codex. Status: ready. Requester: aml-claude.

## Goal

WI-04 comes first in the order of work and every G2 figure waits on it: the news gold swept against guideline
rule 45, and the development figures re-measured on the swept gold
([open items](../docs/plan/model-training.md#open-items-the-new-owner-inherits), paragraph WI-04). The inventory,
the corrections so far and the receipts are under `AML_DATA/labels/wi04-rule45-review`.

## Scope

May change: `tools/**`, `docs/plan/model-training.md` (WI-04, the figures that move), this file. Not: `src/`,
`tests/`. Labels stay outside the repo. Local only: nothing of this handoff goes to Colab or any other machine.

## Rules

- First, before any label changes: report under Questions how many documents, events and passages are still
  unreviewed, how they split (training / dev / dev2), and the batches you propose; then go on with the first batch
  without waiting.
- The sweep is annotate, then an independent verify blind to the first pass's answers
  ([label-data](../.claude/skills/label-data/SKILL.md) for the two-pass discipline). Your passes are one model
  family; a link is removed or added only where both passes agree; a disagreement is listed, not settled by a third
  look of the same family. The requester supplies the second-family pass on the disagreements when you ring `built`
  for a batch.
- The 60 stage-held and eight reserved court sources stay outside the sweep. Held-back sets are not opened.
- The two tracked side issues (duplicate training texts with conflicting labels; the proposed development
  evidence-span correction) are settled in this sweep or stated as still open with their counts.
- Done when `check.py` passes on the swept gold, a sweep record sits beside the labels, and NER20 / event43 is
  re-measured on it: strict F1 on dev and dev2, with the old figures (0.84112, 0.86070) beside the new and each
  difference attributed to the corrections that caused it (counts per kind of correction).
- Counts and hashes only in every output; no name, quote or document text in a log, a report or a commit.

## Tests

| Case | Expected |
|---|---|
| `check.py` on the swept gold | passes |
| every passage of a changed link | found in its source |
| re-measurement | old and new strict F1 on dev and dev2, differences attributed |

## Acceptance

The requester runs `check.py` and the scoring command the report names and gets the same figures, and reads the
sweep record's counts against the report.

## Questions
