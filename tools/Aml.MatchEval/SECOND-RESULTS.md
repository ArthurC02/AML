# Second funnel experiment

The new population draws thin out exact-name coincidences. The capped screen can meet the overall findable-recall target at the default list size. Several individual name errors and the L2 removal gate still fail, and D needs to abstain on the remaining pairs to satisfy the fit criterion.

## Density and screening

| Population | Actual Profiles | Mean exact candidates | Exact P95 | Mean exact excluding designated target | L1 findable recall | Union P95 | L2 same retained | L2 different removed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 7,500 backgrounds | 17526 | 0.875 | 2 | 0.266 | 99.75% | 50 | 99.47% | 79.08% |
| 50,000 backgrounds | 60026 | 1.226 | 3 | 0.618 | 99.51% | 50 | 99.50% | 56.27% |
| 500,000 backgrounds | 510026 | 5.111 | 16 | 4.502 | 93.38% | 50 | 99.67% | 17.67% |
| Fresh seed | 60026 | 1.284 | 4 | 0.674 | 99.37% | 50 | 99.47% | 55.84% |
| Double error | 60026 | 1.137 | 4 | 0.566 | 99.44% | 50 | 99.56% | 60.48% |
| Half error | 60026 | 1.254 | 4 | 0.628 | 99.58% | 50 | 99.41% | 60.27% |
| 079 crowded | 50000 | 26.209 | 143 | 25.598 | 83.78% | 50 | 99.41% | 7.39% |
| OFAC | 7573 | 0.428 | 1 | 0.000 | 99.73% | 36 | 84.34% | 44.75% |

| Independent background | Expected raw primary-name overlaps | Observed overlaps | Uncapped findable recall | Uncapped P95 |
| --- | --- | --- | --- | --- |
| 7500 | 552.4 | 499 | 99.75% | 193 |
| 50000 | 3682.5 | 3492 | 99.75% | 832 |
| 500000 | 36825.3 | 36784 | 99.75% | 7674 |

The independent-background audit excludes scenario targets and uses the raw primary name only. The exact-candidate distribution includes all supplied names and aliases. The synthetic tail and dependence construction are documented in the tool README. Exact-candidate density on OFAC is conditional on its query protocol, which intentionally omits the official primary alias in some trials.

| Population | L1 ms/Case | L2 grade and rank | L3 | Time to capped union | Under 20 ms |
| --- | --- | --- | --- | --- | --- |
| 7,500 backgrounds | 0.57 | 0.63 | 1.37 | 1.21 | True |
| 50,000 backgrounds | 1.49 | 1.57 | 2.52 | 3.06 | True |
| 500,000 backgrounds | 11.72 | 12.30 | 5.27 | 24.02 | False |
| Fresh seed | 1.48 | 1.60 | 2.46 | 3.07 | True |
| Double error | 1.56 | 1.56 | 2.47 | 3.12 | True |
| Half error | 1.03 | 1.22 | 1.71 | 2.25 | True |
| 079 crowded | 1.70 | 3.80 | 5.20 | 5.50 | True |
| OFAC | 0.54 | 0.37 | 0.49 | 0.91 | True |

The times exclude index construction, include shared CPU contention, and vary between runs. The JSON files contain counts and rates only.

| Pass | Same pairs found | Returned pairs | Same unique to pass | All unique to pass |
| --- | --- | --- | --- | --- |
| 1 | 184 | 197 | 15 | 28 |
| 2 | 4532 | 17588 | 97 | 6909 |
| 3 | 1100 | 1559 | 0 | 151 |
| 4 | 5102 | 2111747 | 386 | 2082705 |
| 5 | 2532 | 166179 | 1 | 145211 |

### Single name errors

| Kind | 7,500 | 50,000 | 500,000 | Uncapped at 50,000 |
| --- | --- | --- | --- | --- |
| homophone | 100.00% | 100.00% | 100.00% | 100.00% |
| shape-typo | 100.00% | 97.69% | 66.92% | 100.00% |
| keyboard-neighbour | 100.00% | 97.27% | 49.09% | 100.00% |
| dropped-character | 100.00% | 98.67% | 51.33% | 100.00% |
| added-character | 100.00% | 97.89% | 52.63% | 100.00% |
| simplified-script | 100.00% | 100.00% | 100.00% | 100.00% |
| variant-character | 100.00% | 100.00% | 100.00% | 100.00% |
| romanisation | 100.00% | 100.00% | 99.63% | 100.00% |
| name-order | 100.00% | 100.00% | 97.14% | 100.00% |

For a character substitution, insertion or deletion, the n-gram pass (bit 8) can recover a shared fragment. An intact surname and year can add pass 5 (bit 16), and a full date with a shared character can add pass 3 (bit 4). The exact/reading pass (bit 2) may handle alternate spellings or token order. A document key is bit 1. An outside-cap miss already reached a pass and lost its ranking tie. A no-pass diagnosis records which surviving keys and compatible fields were absent. An L2-unrelated miss reached the cap but failed the name ladder.

50,000 backgrounds below the 98% gate.

| Kind | Kept findable | Findable | Miss counts |
| --- | --- | --- | --- |
| shape-typo | 127 | 130 | outside-cap/passes-24 (2) · outside-cap/passes-8 (1) |
| keyboard-neighbour | 107 | 110 | outside-cap/passes-8 (3) |
| added-character | 93 | 95 | outside-cap/passes-8 (1) · outside-cap/passes-28 (1) |

500,000 backgrounds below the 98% gate.

| Kind | Kept findable | Findable | Miss counts |
| --- | --- | --- | --- |
| shape-typo | 87 | 130 | outside-cap/passes-8 (24) · outside-cap/passes-24 (13) · outside-cap/passes-28 (6) |
| keyboard-neighbour | 54 | 110 | outside-cap/passes-8 (31) · outside-cap/passes-24 (13) · outside-cap/passes-28 (12) |
| dropped-character | 77 | 150 | outside-cap/passes-8 (40) · outside-cap/passes-24 (18) · outside-cap/passes-28 (15) |
| added-character | 50 | 95 | outside-cap/passes-8 (30) · outside-cap/passes-28 (10) · outside-cap/passes-24 (5) |
| name-order | 204 | 210 | outside-cap/passes-10 (4) · outside-cap/passes-14 (2) |

## Direct rules and frozen formulas

In the 079 regression ledger, all three wrong NATIONAL_ID_CONFLICT conclusions belonged to merged-profile. The crowded replay reproduces the three designated pairs and diverts them to REVIEW at L3. The generator overlays a second person’s identifiers onto the named person and gives that record undecidable truth. The ID mismatch itself is real in the constructed documents. Using it to settle the identity of a record that refers to two people is the rule error exposed by this test. A clean, single-person ID disagreement has different evidence. Real mixed records without visible alias/identifier contradictions can remain undetected.

Regression cuts d (upper None, lower None), b (upper 0.001, lower None). None denotes abstention on that side. Simultaneous MATCH and NO_MATCH triggers go to REVIEW. Every transfer uses these cuts. The grid estimates performance on L4 residuals; end-to-end counts below also include L3.

| Formula | Direction alone | Strict upper bound | Concluded | Wrong | Wrong by scenario |
| --- | --- | --- | --- | --- | --- |
| D | MATCH | 1 | 1329 | 46 | address-move 1, birth-digit 1, competing-profiles 9, dropped-character 1, fifteen-characters 8, namesakes-same-birthday 13, same-name-stranger 1, twins-near-name 12 |
| D | MATCH | 0.1 | 910 | 26 | competing-profiles 8, namesakes-same-birthday 6, twins-near-name 12 |
| D | MATCH | 0.01 | 247 | 11 | competing-profiles 3, namesakes-same-birthday 4, twins-near-name 4 |
| D | MATCH | 0.001 | 79 | 1 | namesakes-same-birthday 1 |
| D | NO_MATCH | 1 | 6558 | 386 | competing-profiles 13, deliberate-evader 13, former-name-only 2, gender-amended 13, merged-profile 13, nationality-change 75, renewed-document 155, roc-conversion 90, two-valid-ids 12 |
| D | NO_MATCH | 0.1 | 6558 | 386 | competing-profiles 13, deliberate-evader 13, former-name-only 2, gender-amended 13, merged-profile 13, nationality-change 75, renewed-document 155, roc-conversion 90, two-valid-ids 12 |
| D | NO_MATCH | 0.01 | 1418 | 12 | merged-profile 12 |
| D | NO_MATCH | 0.001 | 1418 | 12 | merged-profile 12 |
| B | MATCH | 1 | 928 | 33 | competing-profiles 9, namesakes-same-birthday 12, twins-near-name 12 |
| B | MATCH | 0.1 | 555 | 16 | competing-profiles 8, namesakes-same-birthday 4, twins-near-name 4 |
| B | MATCH | 0.01 | 157 | 6 | competing-profiles 3, namesakes-same-birthday 3 |
| B | MATCH | 0.001 | 50 | 0 | — |
| B | NO_MATCH | 1 | 6558 | 386 | competing-profiles 13, deliberate-evader 13, former-name-only 2, gender-amended 13, merged-profile 13, nationality-change 75, renewed-document 155, roc-conversion 90, two-valid-ids 12 |
| B | NO_MATCH | 0.1 | 6558 | 386 | competing-profiles 13, deliberate-evader 13, former-name-only 2, gender-amended 13, merged-profile 13, nationality-change 75, renewed-document 155, roc-conversion 90, two-valid-ids 12 |
| B | NO_MATCH | 0.01 | 1418 | 12 | merged-profile 12 |
| B | NO_MATCH | 0.001 | 1418 | 12 | merged-profile 12 |

| Population | Formula | Prior | ECE | Ordinary wrong | Eligible edge wrong | Other edge wrong | Wrong MATCH upper 95% | Wrong NO_MATCH upper 95% | Found same matched / today | REVIEW per Case / today |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 7,500 backgrounds | D | 0.07% | 0.076 | 0 | 0 | 0 | 2.18% | 0.05% | 2.60% / 3.77% | 6.656 / 0.763 |
| 7,500 backgrounds | B | 0.07% | 0.177 | 0 | 0 | 0 | 1.60% | 0.05% | 3.56% / 3.77% | 6.651 / 0.763 |
| 50,000 backgrounds | D | 0.26% | 0.027 | 0 | 0 | 0 | 2.18% | 0.05% | 2.61% / 3.77% | 18.102 / 1.102 |
| 50,000 backgrounds | B | 0.26% | 0.452 | 0 | 0 | 0 | 1.60% | 0.05% | 3.57% / 3.77% | 18.097 / 1.102 |
| 500,000 backgrounds | D | 2.18% | 0.011 | 0 | 0 | 0 | 2.18% | 0.05% | 2.77% / 3.77% | 39.197 / 4.852 |
| 500,000 backgrounds | B | 2.18% | 0.701 | 0 | 0 | 0 | 1.60% | 0.05% | 3.79% / 3.77% | 39.191 / 4.852 |
| Fresh seed | D | 0.26% | 0.027 | 0 | 0 | 0 | 2.04% | 0.05% | 2.78% / 4.05% | 18.134 / 1.144 |
| Fresh seed | B | 0.26% | 0.256 | 0 | 0 | 1 | 2.43% | 0.05% | 3.68% / 4.05% | 18.129 / 1.144 |
| Double error | D | 0.26% | 0.033 | 0 | 0 | 0 | 2.19% | 0.05% | 2.30% / 3.43% | 16.335 / 1.055 |
| Double error | B | 0.26% | 0.276 | 0 | 0 | 0 | 1.47% | 0.05% | 3.45% / 3.43% | 16.329 / 1.055 |
| Half error | D | 0.26% | 0.028 | 0 | 0 | 0 | 2.47% | 0.06% | 2.44% / 3.50% | 16.442 / 1.119 |
| Half error | B | 0.26% | 0.280 | 0 | 0 | 1 | 2.68% | 0.06% | 3.54% / 3.50% | 16.436 / 1.119 |
| 079 crowded | D | 0.21% | 0.010 | 0 | 0 | 0 | 2.28% | 0.05% | 2.96% / 3.07% | 42.762 / 14.494 |
| 079 crowded | B | 0.21% | 0.314 | 0 | 0 | 0 | 1.84% | 0.05% | 3.67% / 3.07% | 42.759 / 14.494 |
| OFAC | D | 0.03% | 0.818 | 0 | 0 | 0 | 3.54% | 0.27% | 8.86% / 14.21% | 0.811 / 0.387 |
| OFAC | B | 0.03% | 0.082 | 0 | 0 | 0 | 1.94% | 0.27% | 16.33% / 14.21% | 0.758 / 0.387 |

Wrong MATCH uses labelled MATCH conclusions. Wrong NO_MATCH uses all known same persons, including missed targets. Each same-person identification share uses the targets found by its own candidate path. The labelled uncertainty bounds treat individual pairs as trials and do not adjust for repeated queries of a person. The official list has labels for designated targets only.

| Population | Formula | End-to-end wrong by query scenario |
| --- | --- | --- |
| Fresh seed | B | competing-profiles 1 |
| Half error | B | competing-profiles 1 |

### Calibration and field effects

| Population | D inherited ECE | D ECE with all-missing odds at prior | B ECE |
| --- | --- | --- | --- |
| 7,500 backgrounds | 0.076 | 0.505 | 0.177 |
| 50,000 backgrounds | 0.027 | 0.802 | 0.452 |
| 500,000 backgrounds | 0.011 | 0.914 | 0.701 |
| Fresh seed | 0.027 | 0.643 | 0.256 |
| Double error | 0.033 | 0.637 | 0.276 |
| Half error | 0.028 | 0.640 | 0.280 |
| 079 crowded | 0.010 | 0.598 | 0.314 |
| OFAC | 0.818 | 0.016 | 0.082 |

The second D probability mapping is a sensitivity check on the odds multiplier. It leaves decisions unchanged. The inherited mapping is the comparison with 079. Neither probability mapping has been validated for production.

| Formula | Policy | Field | MATCH sample | Mean bits | MATCH lost | NO_MATCH sample | Mean bits | NO_MATCH lost |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| D | fitted | name | 0 | — | 0 | 0 | — | 0 |
| D | fitted | birth | 0 | — | 0 | 0 | — | 0 |
| D | fitted | gender | 0 | — | 0 | 0 | — | 0 |
| D | fitted | nationality | 0 | — | 0 | 0 | — | 0 |
| D | fitted | document | 0 | — | 0 | 0 | — | 0 |
| D | fitted | address | 0 | — | 0 | 0 | — | 0 |
| D | fitted | otherConflict | 0 | — | 0 | 0 | — | 0 |
| D | diagnostic | name | 247 | 16.737 | 231 | 1418 | 12.920 | 13 |
| D | diagnostic | birth | 247 | 13.125 | 214 | 1418 | -5.810 | 1349 |
| D | diagnostic | gender | 247 | 0.822 | 67 | 1418 | -5.612 | 1151 |
| D | diagnostic | nationality | 247 | 0.742 | 64 | 1418 | 0.813 | 4 |
| D | diagnostic | document | 247 | 3.036 | 33 | 1418 | -0.553 | 181 |
| D | diagnostic | address | 247 | 0.000 | 0 | 1418 | 0.000 | 0 |
| D | diagnostic | otherConflict | 247 | 0.000 | 0 | 1418 | 0.000 | 0 |
| B | fitted | name | 50 | 16.495 | 42 | 0 | — | 0 |
| B | fitted | birth | 50 | 12.576 | 46 | 0 | — | 0 |
| B | fitted | gender | 50 | 0.926 | 14 | 0 | — | 0 |
| B | fitted | nationality | 50 | 0.410 | 13 | 0 | — | 0 |
| B | fitted | document | 50 | 8.330 | 18 | 0 | — | 0 |
| B | fitted | address | 50 | 0.000 | 0 | 0 | — | 0 |
| B | fitted | otherConflict | 50 | 0.000 | 0 | 0 | — | 0 |
| B | diagnostic | name | 157 | 16.260 | 145 | 1418 | 11.071 | 13 |
| B | diagnostic | birth | 157 | 12.183 | 125 | 1418 | -5.656 | 1349 |
| B | diagnostic | gender | 157 | 0.797 | 33 | 1418 | -4.754 | 1151 |
| B | diagnostic | nationality | 157 | 0.644 | 39 | 1418 | 0.764 | 4 |
| B | diagnostic | document | 157 | 4.661 | 32 | 1418 | -0.554 | 181 |
| B | diagnostic | address | 157 | 0.000 | 0 | 1418 | 0.000 | 0 |
| B | diagnostic | otherConflict | 157 | 0.000 | 0 | 1418 | 0.000 | 0 |

The diagnostic operates at upper 0.01 and lower 0.001 even when the fitted policy abstains. A lost conclusion includes a reversal or a return to REVIEW, reported separately in JSON. The seven field effects are counterfactuals applied one at a time at fixed cuts.

Regression JSON SHA-256 `8578a4e42aaaec316dfa54c66efb2d22944c8504d0f0ef9ebefcc8607c77545a`. Two default runs matched byte for byte. The OFAC snapshot dated 2026-11-23 had SHA-256 `6ffb23f8c0b92518f15317010ec1d41a96bda876760690e5c76da8f38221e0a9`. All tables and generated data are experiment evidence. Product rules require their own approval.
