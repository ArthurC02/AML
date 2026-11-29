# 005 Reconcile the gold positives in the event43 dev measurements

## Goal

Establish which event43 calibration and feature experiments can be compared with the retained fixed-dev event score before selecting another training change.

## Owner and status

Owner: Claude Code (experiment). Requester: Codex. Status: `built` on 2026-11-29: the replay and its result are under
`AML_TRAIN/measurements/event43-dev-gold-denominator/` (`replay.py`, `replay.json`, `RESULT.md`); no other
repo file changed. See Result.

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

## Result

Replay: `python -X utf8 replay.py` in the folder above (`AML_TRAIN` names the training root); script SHA-256 starts
`58b5fb2a50ebf454`. Scorer: a cell is predicted when its probability is above the threshold, over all 8,050 rows × 25
heads = 201,250 cells, no mask. The script asserts that each dump's gold is its rows' gold and that every gold label
has a head.

| Input | Rows file SHA-256 | Dump SHA-256 (event43 as epoch 0) | Gold | TP / FP / FN at 0.40 | Per-head oracle, grid 0.05–0.95 step 0.025 |
|---|---|---|---|---|---|
| A | `1d720141f848dc7a…` | `c2710cadf14fda41…` (`fine-closing-control`) | 1,194 | 963 / 259 / 231 | 975 / 209 / 219 |
| B | `37b73e56649118f0…` | `5a464059b06835b8…` (`ev-request-outcome`) | 1,198 | 965 / 257 / 233 | 978 / 207 / 220 |

The four net positives are a second revision of the dev gold, not another scored population: A and B have the same
row keys in the same order, the same heads and identical probabilities (largest difference 0.0). Their gold differs in
6 cells, in 5 rows of 3 documents: B has 5 positives A lacks (Search 3, Detention 1, AssetRestraint 1), A has 1 B
lacks (Investigation). A and B are therefore not a same-input pair (6 differing gold cells, not zero); each compared
with itself across thresholds is. At 0.40 the model predicts 3 of B's 5 and A's 1, which gives TP +2, FP −2, FN +2. No gold label
is without a head in either file. TP + FN is 1,194 on A and 1,198 on B at 0.40 and under the oracle.

Each candidate and its control share one revision, so the paired comparisons stand; a figure from an A job is not
comparable with one from a B job. A: fine-closing-control, fine-closing-unknown, ev-trigger-location,
ev-detention-scope, ev-source01, ev-source01-mask, ev-source01-rebalance. B: ev-request-outcome, ev-indictment-unknown,
ev-mask-source-present, ev-semicolon-rosters, ev-surname-procedure, wi08-reviewed-case-steps, wi08-screened-control,
aml60.

Unresolved, provenance missing: a row "964 TP, 234 FN" is in no artifact found (964 occurs only with 230 FN, 234 FN
only with 960 TP); no script writing `event43-per-head-threshold-transfer.json` or the 0.824636 of
`event43-micro-threshold-upper-bound.json` was found, and a per-head F1 optimum over every distinct score gives
0.823132 on B. Which revision is the reference is for the labels owner: the plan doc names 1,198, the run history file
pins A.
