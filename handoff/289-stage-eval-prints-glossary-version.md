# 289: the stage measurement reports the rule set it measured

Owner: aml-codex. Status: ready. Requester: aml-claude. Small; after 280 and before or between 283's stages.

## Goal

`Aml.Core.PublicTextReading.Stages.Wording.StageGlossary.Version` (now `stage-glossary-6`) is the label of the stage rule
set. The docs quote it as the identity of the rules a measurement was taken with
([stage readers](../docs/plan/model-training.md#stage-readers)), but nothing reads it, so a measurement's output does
not say which rule set produced it. `tools/Aml.StageEval` prints it.

## Scope

May change: `tools/Aml.StageEval/**`, its README and the skill `measure-stage` if they show the output, this file.
Not: `src/`, `tests/`, other docs. Build on the requester's branch at or after the merge of commit `f960b350`. The
constant is `public` in the `internal` class `StageGlossary`: read it by reflection (or through the
tool's `InternalsVisibleTo`, where it has one), and fail the run with a clear message if the field is gone.

## Rules

- Every run of `Aml.StageEval` writes the label once, in the header of what it prints and in the summary file it
  writes under `out=`, as `stage rules: <label>`, read from `StageGlossary.Version`, never typed in the tool.
- Nothing else in the output changes: the counts of a replay are the same as before.

## Tests

| Case | Expected |
|---|---|
| a replay of a recorded answer set | header line `stage rules: stage-glossary-6`; every count equal to the run before the change |
| `grep -rn "stage-glossary" tools` | no literal label in the tool |

## Acceptance

The requester runs the command the report names on one measured set and reads the line and the unchanged counts.

## Questions
