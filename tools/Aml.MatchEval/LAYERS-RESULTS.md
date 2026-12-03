# Layer and formula measurements

Historical measurements at `0f564de`. These tables predate the product direct name-and-birth rule. Official-list labels cover designated targets only; the historical official-list ECE does not measure calibration. See the [verification conclusions](../../docs/plan/funnel-experiments.md).

The empirical gates apply to the population and operating point specified in handoff 079. The regression seed selects the cuts. The fresh and shifted worlds and the official list use the same cuts, model parameters and regression frequency lookup. OFAC has target-pair labels only.

At the tested 50-Profile cap, the five-pass union retained 4,405 of 5,258 findable regression pairs (83.78%). Removing the cap raised recall to 99.70% and P95 to 2,798 candidates. L2 then removed only 7.39% of known different pairs at the 50-Profile cap. These gates fail before the choice of formula.

## Where candidates are lost

| Population | Same | Unfindable | Kept / findable | L1 recall | P95 | L1 + grade ms/Case | L2 same retained | L2 different removed | L3 known wrong |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Regression | 5474 | 216 | 4405 / 5258 | 83.78% | 50 | 31.97 | 99.41% | 7.39% | 3 |
| Fresh | 5474 | 213 | 4406 / 5261 | 83.75% | 50 | 26.01 | 99.34% | 7.47% | 5 |
| Double error | 6090 | 190 | 4989 / 5900 | 84.56% | 50 | 21.60 | 99.46% | 8.84% | 4 |
| Half error | 5167 | 225 | 4256 / 4942 | 86.12% | 50 | 27.51 | 99.37% | 7.96% | 5 |
| OFAC | 1114 | 0 | 1111 / 1114 | 99.73% | 36 | 3.51 | 84.34% | 44.75% | 0 |

The screen aims for 99.5% findable recall, a 95th percentile of at most 50 Profiles, and a mean under 20 ms including the grade needed to cap the union. L2 aims to retain at least 99.8% of surviving same pairs and remove at least 80% of surviving different pairs. The timers exclude construction of the index and cached name forms, and the legacy comparison runs separately. Query workers and independent replays may share CPU.

| Regression screen | Same kept | Recall of findable pairs | Mean candidates | P95 |
| --- | --- | --- | --- | --- |
| current | 4558 | 86.69% | 29.59 | 143 |
| top10 | 4719 | 89.75% | 32.65 | 143 |
| top50 | 4948 | 94.10% | 61.49 | 143 |
| dice0.5 | 5221 | 99.30% | 470.29 | 1278 |
| union5 | 2870 | 54.34% | 4.98 | 5 |
| union10 | 3470 | 65.75% | 9.94 | 10 |
| union20 | 3966 | 75.18% | 19.80 | 20 |
| union50 | 4418 | 83.78% | 49.19 | 50 |
| union100 | 4868 | 92.32% | 97.60 | 100 |
| union0 | 5266 | 99.70% | 946.17 | 2798 |

| Pass alone | All candidates | Same kept | Unique candidates | Unique same |
| --- | --- | --- | --- | --- |
| 1 | 193 | 180 | 30 | 17 |
| 2 | 295893 | 4518 | 151272 | 104 |
| 3 | 2146 | 1082 | 678 | 7 |
| 4 | 9166352 | 5099 | 8957761 | 405 |
| 5 | 211323 | 2540 | 142528 | 1 |

| Single name change | Findable | Kept by capped union | Recall | 98% gate |
| --- | --- | --- | --- | --- |
| homophone | 180 | 180 | 100.00% | True |
| shape-typo | 130 | 112 | 86.15% | False |
| keyboard-neighbour | 110 | 32 | 29.09% | False |
| dropped-character | 150 | 52 | 34.67% | False |
| added-character | 95 | 44 | 46.32% | False |
| simplified-script | 260 | 259 | 99.62% | True |
| variant-character | 110 | 110 | 100.00% | True |
| romanisation | 270 | 250 | 92.59% | False |
| name-order | 210 | 69 | 32.86% | False |

| Regression L3 rule | Concluded | Wrong | Error upper 95% |
| --- | --- | --- | --- |
| NATIONAL_ID_CONFLICT | 5354 | 3 | 0.14% |
| GENDER_CONFLICT | 45190 | 0 | 0.01% |
| DIRECT_DOCUMENT_MATCH | 130 | 0 | 2.28% |

## Scoring the remaining pairs

FMR uses known different pairs as its denominator, FNMR uses known same pairs. A conclusion on an undecidable pair is also counted as wrong. The reported coverage is all automatic conclusions; errors are displayed separately. The uncertainty bounds and nearest errors by scenario are in each formula’s JSON operating point.

| Formula | Population | AUC | ECE | Zero-cut coverage | Wrong | 0.1%-cut coverage | Wrong | FMR | FNMR |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| A | Regression | 0.723 | 0.989 | 0.01% | 0 | 0.29% | 86 | 0.02% | 0.00% |
| A | Fresh | 0.728 | 0.990 | 0.01% | 0 | 0.29% | 94 | 0.02% | 0.00% |
| A | Double error | 0.727 | 0.988 | 0.01% | 0 | 0.32% | 93 | 0.02% | 0.00% |
| A | Half error | 0.725 | 0.990 | 0.01% | 0 | 0.30% | 86 | 0.02% | 0.00% |
| A | OFAC | 0.986 | 0.105 | 9.29% | 0 | 71.39% | 0 | 0.00% | 0.00% |
| B | Regression | 0.917 | 0.989 | 0.65% | 0 | 1.00% | 392 | 0.10% | 0.00% |
| B | Fresh | 0.893 | 0.990 | 0.68% | 2 | 1.04% | 436 | 0.11% | 0.00% |
| B | Double error | 0.859 | 0.988 | 0.93% | 6 | 2.21% | 3770 | 0.95% | 0.00% |
| B | Half error | 0.882 | 0.990 | 1.04% | 8 | 2.49% | 4419 | 1.12% | 0.00% |
| B | OFAC | 0.992 | 0.105 | 13.13% | 0 | 58.26% | 0 | 0.00% | 0.00% |
| C | Regression | 0.766 | 0.989 | 0.28% | 0 | 0.81% | 403 | 0.10% | 0.09% |
| C | Fresh | 0.775 | 0.990 | 0.24% | 2 | 0.81% | 500 | 0.12% | 0.07% |
| C | Double error | 0.722 | 0.988 | 0.26% | 12 | 1.72% | 4228 | 1.07% | 0.02% |
| C | Half error | 0.762 | 0.990 | 0.30% | 13 | 1.95% | 4828 | 1.22% | 0.12% |
| C | OFAC | 0.893 | 0.105 | 19.32% | 29 | 49.91% | 29 | 0.00% | 3.40% |
| D | Regression | 0.915 | 0.856 | 1.61% | 0 | 2.21% | 325 | 0.08% | 0.02% |
| D | Fresh | 0.900 | 0.854 | 1.66% | 3 | 2.31% | 413 | 0.10% | 0.05% |
| D | Double error | 0.876 | 0.865 | 1.34% | 4 | 2.49% | 2382 | 0.60% | 0.00% |
| D | Half error | 0.892 | 0.864 | 1.55% | 7 | 2.74% | 2741 | 0.69% | 0.05% |
| D | OFAC | 0.998 | 0.022 | 14.63% | 0 | 77.30% | 0 | 0.00% | 0.00% |
| E | Regression | 0.892 | 0.000 | 0.00% | 0 | 0.24% | 152 | 0.04% | 0.00% |
| E | Fresh | 0.892 | 0.000 | 0.00% | 0 | 0.24% | 150 | 0.04% | 0.00% |
| E | Double error | 0.872 | 0.002 | 0.00% | 0 | 0.22% | 124 | 0.03% | 0.00% |
| E | Half error | 0.897 | 0.000 | 0.00% | 0 | 0.24% | 121 | 0.03% | 0.00% |
| E | OFAC | 0.709 | 0.875 | 0.00% | 0 | 0.00% | 0 | 0.00% | 0.00% |

| Regression B ablation | Change in 0.1%-cut coverage (pp) | Change in wrong conclusions |
| --- | --- | --- |
| B-flat | -0.18 | -6 |
| B-independent | -0.00 | -1 |
| B-veto | +10.80 | -37 |
| B-missing | +3.67 | -2 |

The fitted prior reaches the edge of the parameter space. Population-wide name agreement rates give a large likelihood ratio even though selection into L2 already requires similar names or a shared document. This is a plausible explanation for overconfidence after blocking. Only the observed prevalence and calibration errors are established by these runs.

An infeasible B-veto cut preserves its forced NO_MATCH decisions. A and D use explicit assumed links for the calibration comparison. E is the supervised reference. The model estimated the unlabelled post-L2 prior at 100.00%; the separately measured labelled prevalence was 0.96%.

| 0.1%-cut formula | Reference MATCH also MATCH | Reference MATCH left REVIEW | Reference MATCH called NO_MATCH | Other formula MATCHes |
| --- | --- | --- | --- | --- |
| A | 10 | 0 | 0 | 1158 |
| B | 10 | 0 | 0 | 1478 |
| C | 10 | 0 | 0 | 1083 |
| D | 10 | 0 | 0 | 1777 |
| E | 10 | 0 | 0 | 969 |

## End-to-end candidates for further evaluation

For comparison after transfer, rank the four unsupervised candidates by the number of transfer sets with a zero-cut error, then by the worst sum of FMR and FNMR, then by mean coverage. These are retrospective comparisons. All operating points and gates remain fixed. The two selected formulas are A and B.

| Population | Formula | Same MATCH | Same REVIEW | Same NO_MATCH | Same MISSED | All known wrong | Decided | REVIEW/Case | Today REVIEW/Case |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Regression | A | 150 | 4242 | 0 | 1082 | 3 | 11.05% | 40.515 | 14.495 |
| Regression | B | 198 | 4194 | 0 | 1082 | 3 | 11.62% | 40.252 | 14.495 |
| Fresh | A | 157 | 4233 | 0 | 1084 | 5 | 10.61% | 40.646 | 14.592 |
| Fresh | B | 206 | 4184 | 0 | 1084 | 7 | 11.22% | 40.370 | 14.592 |
| Double error | A | 161 | 4814 | 0 | 1115 | 4 | 10.21% | 40.115 | 12.836 |
| Double error | B | 296 | 4679 | 0 | 1115 | 10 | 11.04% | 39.745 | 12.836 |
| Half error | A | 139 | 4104 | 0 | 924 | 5 | 11.23% | 40.068 | 14.702 |
| Half error | B | 287 | 3956 | 0 | 924 | 13 | 12.14% | 39.656 | 14.702 |
| OFAC | A | 182 | 755 | 0 | 177 | 0 | 12.76% | 0.736 | 0.387 |
| OFAC | B | 182 | 755 | 0 | 177 | 0 | 15.64% | 0.705 | 0.387 |

The JSON contains the four truth rows for every configuration, the ten calibration bins, ROC points, all gate denominators and the per-kind, per-list and ordinary/edge breakdowns. Benchmark results cannot authorize a production rule change.

Regression JSON SHA-256 `69b39d8352df23c8a983b56bb3f06c561f57c41f8cc3de9e432655e1a791c9bb`. The two regression runs are byte-identical. OFAC publication 2026-11-23, source SHA-256 `6ffb23f8c0b92518f15317010ec1d41a96bda876760690e5c76da8f38221e0a9`.
