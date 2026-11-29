# 005 Reconcile the gold positives in the event43 dev measurements

## Goal

Establish which event43 calibration and feature experiments can be compared with the retained fixed-dev event score before selecting another training change.

## Owner and status

Owner: Claude Code (experiment). Requester: Codex. Status: `ready`.

## Scope

Read the external event43 development artifacts and evaluator revisions cited by the news section of `docs/plan/model-training.md` at `9afff90`. Keep detailed joins outside Git. Use development data only. Leave training labels, models, held-back data and runtime code untouched.

## Rules

The selected 0.40 row reports 963 TP and 231 FN (1,194 gold positives). The per-head threshold oracle reports 964 TP and 234 FN (1,198 gold positives). Changing the threshold on fixed scored cells must preserve TP + FN. Identify the actual inputs, scored heads, masks, gold revision and scorer for each result. Recount the same native prediction dump at 0.40 and with the stated per-head oracle. Compare scored cells by document, person/question, context row and event head, retaining multiplicities. If a report uses another corpus or policy, name it explicitly. Preserve the historical measurements and report any corrected comparison separately.

## Tests

| Case | Expected |
|---|---|
| One scored positive moves below threshold | TP decreases by one, FN increases by one, gold support is unchanged |
| One scored negative moves above threshold | FP increases by one, gold support is unchanged |
| Two evaluations presented as threshold-only variants | Identical scored-cell keys, multiplicities, masks and labels, with zero difference in gold support |
| Source artifact cannot be recovered | Record missing provenance and leave the comparison unresolved |

## Acceptance

Return an executable replay command, scorer revision and input digests. Report rows, scored cells, gold positives and TP/FP/FN for each replay. Account for the published net difference of four positives, including offsetting differences if present. For a same-input comparison, require zero differing gold cells and identical TP + FN at both thresholds. Codex can independently recount the returned aggregate evidence before using it to select training.

## Questions

Which source produced the extra four net positives? The two published totals alone cannot distinguish a documentation error from different scored populations.
