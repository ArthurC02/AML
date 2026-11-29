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

Replay inputs to trace under the external training root:

- `measurements/dataset-quality-095/event-fixed-dev-comparable-run-history.json`, job aml43, trained epoch 1. The 8,050-row dev input is recorded as SHA-256 `1d720141f848dc7adce13cc2e227f47b0da1f9d2dcd53f23ab4cf50b6679ec0d`.
- `measurements/gemma-owner-pilot/requested-confiscation-rosters-candidate/event43-per-head-threshold-transfer.json`, field `fixed_reader_040_dev`, already gives 965 TP, 257 FP and 233 FN at 0.40. The companion `event43-micro-threshold-upper-bound.json` records the oracle F1. Reconcile the two 0.40 rows before comparing thresholds.

| Case | Expected |
|---|---|
| One scored positive moves below threshold | TP decreases by one, FN increases by one, gold support is unchanged |
| One scored negative moves above threshold | FP increases by one, gold support is unchanged |
| Gold event has no model output head | Native scorer adds one FN per occurrence; reconstruct this count from the source rows or scorer sidecar separately from the NPZ gold matrix. Record the oracle policy for these occurrences. |
| Two evaluations presented as threshold-only variants | Identical scored-cell keys, multiplicities, masks and labels, with zero difference in gold support |
| Source artifact cannot be recovered | Record missing provenance and leave the comparison unresolved |

## Acceptance

Return an executable replay command, scorer revision and input digests. Report rows, scored cells, gold positives and TP/FP/FN for each replay. Account for the published net difference of four positives, including offsetting differences if present. For a same-input comparison, require zero differing gold cells and identical TP + FN at both thresholds. Codex can independently recount the returned aggregate evidence before using it to select training.

## Questions

Which source produced the extra four net positives? The two published totals alone cannot distinguish a documentation error from different scored populations.
