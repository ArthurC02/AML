# 012 Token test: the eighth role and the second mention group

## Goal

Handoff 009 made the document-role head take its role count from the model. The review for 009 found that two of the
changed lines in `OnnxNewsModel` are not held by a test: with both put back to the fixed count, all 29 tests of
`NewsModelTokensTests` still pass (reproduced by the requester at `53feb2d`). The code is right as read; this adds the
two cases that pin it. No eight-role model is trained, so nothing changes for the retained seven-role model.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `built` (implementation commit
`0efa292829a8a30ab3c41ca6089ef2a8a6985de2`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432,
up two from 2,430). The two tests each failed under their specified one-line mutation in isolated worktrees.

## Scope

May change: `tests/Aml.Tests/Unit/Extraction/NewsModelTokensTests.cs`.

May not change: everything else. No product code changes.

## Rules

None change. For a model with R roles the tags are `O` and a `B-`/`I-` pair per role (2R + 1 tags). The feature row of
a mention holds, after the hidden values and the `O` probability, one value per role: the mean over the mention's
tokens of that role's `B-` plus `I-` probability. The role biases of mention group `g` are the R + 1 values starting at
`g × (R + 1)`.

## Tests

Synthetic token tensors only, as in the existing theory; no model file.

| Case | Expected |
|---|---|
| eight roles; one mention of one token whose probability is 0.8 on the eighth role's `B-` tag and 0.2 on `O` | the mention's feature for the eighth role is 0.8, for every other role 0 |
| eight roles; two mention groups; the only non-zero biases are one for the eighth role in group 0 and one for the first role in group 1 | group 0's tokens move only towards the eighth role, group 1's only towards the first role; a token in neither group is unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED with the new cases. The requester puts the loop bound in
the feature builder back to 7 and, separately, the bias offset back to `g * 8`: each makes one of the new cases fail.

## Questions

None.
