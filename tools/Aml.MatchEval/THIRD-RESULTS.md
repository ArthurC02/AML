# Third funnel experiment

No tested posterior floor met the regression workload. At E < 0.1 the lowest review burden was 17.9070 pairs per Case, against 1.1177 today. The configuration identified 1,241 of 5,213 found same-person pairs and made 15 wrong MATCH conclusions. At E < 0.01 it identified 838 and made 13 wrong MATCH conclusions. Neither configuration lost a found same person to NO_MATCH on regression. The minimum review burden was at the most aggressive tested floor (0.01), which was frozen for both upper cuts.

## Frozen decisions by world

| World | Profiles | E cut | Same MATCH / found | Concluded | Wrong MATCH (upper 95%) | Wrong NO_MATCH (upper 95%) | REVIEW / Case |
|---|---|---|---|---|---|---|---|
| reg | 60026 | today | 172/4564 (3.77%) | 6544 | 1 (2.71%) | 95 (1.77%) | 1.1177 |
| reg | 60026 | 0.1 | 1241/5213 (23.81%) | 4839 | 15 (1.83%) | 0 (0.08%) | 17.9070 |
| reg | 60026 | 0.01 | 838/5213 (16.08%) | 4434 | 13 (2.42%) | 0 (0.08%) | 17.9475 |
| small | 17526 | today | 172/4564 (3.77%) | 3635 | 1 (2.71%) | 95 (3.25%) | 0.7680 |
| small | 17526 | 0.1 | 1243/5230 (23.77%) | 2893 | 14 (1.74%) | 12 (1.19%) | 6.5351 |
| small | 17526 | 0.01 | 840/5230 (16.06%) | 2489 | 13 (2.41%) | 12 (1.19%) | 6.5755 |
| large | 510026 | today | 172/4564 (3.77%) | 39078 | 1 (2.71%) | 95 (0.29%) | 4.8436 |
| large | 510026 | 0.1 | 1212/4913 (24.67%) | 12486 | 17 (2.07%) | 0 (0.03%) | 39.0813 |
| large | 510026 | 0.01 | 818/4913 (16.65%) | 12089 | 14 (2.62%) | 0 (0.03%) | 39.1210 |
| fresh | 60026 | today | 185/4573 (4.05%) | 6908 | 2 (3.33%) | 99 (1.74%) | 1.1443 |
| fresh | 60026 | 0.1 | 1271/5215 (24.37%) | 4953 | 14 (1.70%) | 0 (0.08%) | 18.1985 |
| fresh | 60026 | 0.01 | 854/5215 (16.38%) | 4535 | 13 (2.37%) | 0 (0.08%) | 18.2403 |
| double | 60026 | today | 147/4149 (3.54%) | 6596 | 3 (5.09%) | 184 (3.22%) | 1.0209 |
| double | 60026 | 0.1 | 1212/5205 (23.29%) | 4782 | 13 (1.68%) | 0 (0.08%) | 17.6789 |
| double | 60026 | 0.01 | 824/5205 (15.83%) | 4393 | 12 (2.32%) | 0 (0.08%) | 17.7178 |
| half | 60026 | today | 194/4790 (4.05%) | 7182 | 2 (3.18%) | 54 (0.97%) | 1.1594 |
| half | 60026 | 0.1 | 1278/5226 (24.45%) | 4903 | 14 (1.69%) | 0 (0.08%) | 18.2082 |
| half | 60026 | 0.01 | 839/5226 (16.05%) | 4464 | 14 (2.55%) | 0 (0.08%) | 18.2521 |
| shift | 60026 | today | 179/4573 (3.91%) | 6365 | 1 (2.61%) | 99 (1.89%) | 1.0714 |
| shift | 60026 | 0.1 | 1356/5226 (25.95%) | 4433 | 21 (2.19%) | 0 (0.10%) | 16.2883 |
| shift | 60026 | 0.01 | 910/5226 (17.41%) | 3978 | 12 (2.10%) | 0 (0.10%) | 16.3338 |
| crowded | 50000 | today | 140/4558 (3.07%) | 151512 | 0 (2.12%) | 99 (0.08%) | 14.2772 |
| crowded | 50000 | 0.1 | 1047/4383 (23.89%) | 29801 | 16 (2.28%) | 0 (0.01%) | 42.6604 |
| crowded | 50000 | 0.01 | 726/4383 (16.56%) | 29476 | 12 (2.62%) | 0 (0.01%) | 42.6929 |
| OFAC (designated labels only; no calibration) | 7573 | today | 83/584 (14.21%) | 179 | 0 (3.54%) | 0 (3.17%) | 0.3866 |
| OFAC (designated labels only; no calibration) | 7573 | 0.1 | 343/939 (36.53%) | 452 | 0 (0.87%) | 4 (100.00%) | 0.5320 |
| OFAC (designated labels only; no calibration) | 7573 | 0.01 | 182/939 (19.38%) | 291 | 0 (1.63%) | 4 (100.00%) | 0.6545 |

The 95% bounds in this table use labelled conclusions in the corresponding direction. The same-person denominator differs between screens. Trials use 10,000 synthetic Cases per world; the official list uses its held-out and full-index Cases. The available designated same-person denominator is shared by both screens and provided as availableSame. Exact per-kind denominators, one-sided bounds, absolute losses and lost/found bounds are in third.json.

## Regression lower-cut curve and the Case display

| E cut | Floor | Concluded | Wrong NO | Name-error lost | Faint-only lost | Reviews / Case | L2 dropped | L2 same lost | Empty explicit / drop | Only NO explicit / drop |
|---|---|---|---|---|---|---|---|---|---|---|
| 0.1 | 0.01 | 4839 | 0 | 0 | 0 | 17.907 | 825 | 0 | 138/138 | 5/5 |
| 0.1 | 0.001 | 4746 | 0 | 0 | 0 | 17.9163 | 106 | 0 | 138/138 | 5/5 |
| 0.1 | 0.0001 | 4741 | 0 | 0 | 0 | 17.9168 | 14 | 0 | 138/138 | 5/5 |
| 0.1 | 1e-05 | 4741 | 0 | 0 | 0 | 17.9168 | 0 | 0 | 138/138 | 5/5 |
| 0.1 | 1e-06 | 4741 | 0 | 0 | 0 | 17.9168 | 0 | 0 | 138/138 | 5/5 |
| 0.01 | 0.01 | 4434 | 0 | 0 | 0 | 17.9475 | 825 | 0 | 138/138 | 5/5 |
| 0.01 | 0.001 | 4341 | 0 | 0 | 0 | 17.9568 | 106 | 0 | 138/138 | 5/5 |
| 0.01 | 0.0001 | 4336 | 0 | 0 | 0 | 17.9573 | 14 | 0 | 138/138 | 5/5 |
| 0.01 | 1e-05 | 4336 | 0 | 0 | 0 | 17.9573 | 0 | 0 | 138/138 | 5/5 |
| 0.01 | 1e-06 | 4336 | 0 | 0 | 0 | 17.9573 | 0 | 0 | 138/138 | 5/5 |

## Protection and L2 dropping at the frozen floor

| World | Upper | Wrong NO prevented by document | By day | By name | All together | Dropped | Same lost | Empty Cases |
|---|---|---|---|---|---|---|---|---|
| reg | 0.1 | 0 | 0 | 0 | 0 | 825 | 0 | 138 |
| reg | 0.01 | 0 | 0 | 0 | 0 | 825 | 0 | 138 |
| small | 0.1 | 0 | 0 | 0 | 0 | 1025 | 0 | 355 |
| small | 0.01 | 0 | 0 | 0 | 0 | 1025 | 0 | 355 |
| large | 0.1 | 0 | 0 | 0 | 0 | 133 | 0 | 44 |
| large | 0.01 | 0 | 0 | 0 | 0 | 133 | 0 | 44 |
| fresh | 0.1 | 0 | 0 | 0 | 0 | 806 | 0 | 139 |
| fresh | 0.01 | 0 | 0 | 0 | 0 | 806 | 0 | 139 |
| double | 0.1 | 0 | 0 | 0 | 0 | 849 | 0 | 149 |
| double | 0.01 | 0 | 0 | 0 | 0 | 849 | 0 | 149 |
| half | 0.1 | 0 | 0 | 0 | 0 | 761 | 0 | 120 |
| half | 0.01 | 0 | 0 | 0 | 0 | 761 | 0 | 120 |
| shift | 0.1 | 0 | 0 | 0 | 0 | 202 | 0 | 142 |
| shift | 0.01 | 0 | 0 | 0 | 0 | 202 | 0 | 142 |
| crowded | 0.1 | 0 | 0 | 0 | 0 | 991 | 0 | 40 |
| crowded | 0.01 | 0 | 0 | 0 | 0 | 991 | 0 | 40 |
| OFAC (designated labels only; no calibration) | 0.1 | 0 | 0 | 0 | 0 | 109 | 4 | 278 |
| OFAC (designated labels only; no calibration) | 0.01 | 0 | 0 | 0 | 0 | 109 | 4 | 278 |

Among designated OFAC targets (unlabelled background; no calibration), the frozen floor lost 4 known same-person pairs, among 939 found. At the most aggressive tested floor, 0.01, losses were 4. Affected scenarios at that floor: middle: one Latin token missing (2), married-name prefix, Latin (2). The regression drop variant at 0.01 removes 825 pairs. The curve above gives the resulting Case displays.

## Isolated near-name change on regression

| Upper | Cases | Name factor | True MATCH | Wrong MATCH | REVIEW |
|---|---|---|---|---|---|
| 0.1 | ordinary | 079 name chance | 795 | 0 | 171987 |
| 0.1 | ordinary | sampled grade mass | 950 | 0 | 171832 |
| 0.1 | twins-near-name | 079 name chance | 0 | 12 | 124 |
| 0.1 | twins-near-name | sampled grade mass | 0 | 12 | 124 |
| 0.01 | ordinary | 079 name chance | 510 | 0 | 172272 |
| 0.01 | ordinary | sampled grade mass | 584 | 0 | 172198 |
| 0.01 | twins-near-name | 079 name chance | 0 | 12 | 124 |
| 0.01 | twins-near-name | sampled grade mass | 0 | 12 | 124 |

## Multiple candidates, designated Profiles on regression

| Upper | Cases | Rule | Margin | True MATCH | Wrong MATCH | Wrong NO | REVIEW |
|---|---|---|---|---|---|---|---|
| 0.1 | competing-profiles | all | — | 13 | 2 | 0 | 11 |
| 0.1 | duplicate-list-conflict | all | — | 19 | 0 | 0 | 7 |
| 0.1 | competing-profiles | strongest | — | 13 | 0 | 0 | 13 |
| 0.1 | duplicate-list-conflict | strongest | — | 13 | 0 | 0 | 13 |
| 0.1 | competing-profiles | margin | 2 | 13 | 0 | 0 | 13 |
| 0.1 | duplicate-list-conflict | margin | 2 | 13 | 0 | 0 | 13 |
| 0.1 | competing-profiles | margin | 10 | 13 | 0 | 0 | 13 |
| 0.1 | duplicate-list-conflict | margin | 10 | 13 | 0 | 0 | 13 |
| 0.1 | competing-profiles | margin | 100 | 11 | 0 | 0 | 15 |
| 0.1 | duplicate-list-conflict | margin | 100 | 13 | 0 | 0 | 13 |
| 0.01 | competing-profiles | all | — | 13 | 0 | 0 | 13 |
| 0.01 | duplicate-list-conflict | all | — | 19 | 0 | 0 | 7 |
| 0.01 | competing-profiles | strongest | — | 13 | 0 | 0 | 13 |
| 0.01 | duplicate-list-conflict | strongest | — | 13 | 0 | 0 | 13 |
| 0.01 | competing-profiles | margin | 2 | 13 | 0 | 0 | 13 |
| 0.01 | duplicate-list-conflict | margin | 2 | 13 | 0 | 0 | 13 |
| 0.01 | competing-profiles | margin | 10 | 13 | 0 | 0 | 13 |
| 0.01 | duplicate-list-conflict | margin | 10 | 13 | 0 | 0 | 13 |
| 0.01 | competing-profiles | margin | 100 | 13 | 0 | 0 | 13 |
| 0.01 | duplicate-list-conflict | margin | 100 | 13 | 0 | 0 | 13 |

## Clerical and changed-nationality Cases on regression

| Upper | Floor | ROC NO / wrong / same lost | Renewal NO / wrong / same lost | Nationality NO / wrong / same lost |
|---|---|---|---|---|
| 0.1 | 0.01 | 31 / 0 / 0 | 28 / 0 / 0 | 78 / 0 / 0 |
| 0.1 | 0.001 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.1 | 0.0001 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.1 | 1e-05 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.1 | 1e-06 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.01 | 0.01 | 31 / 0 / 0 | 28 / 0 / 0 | 78 / 0 / 0 |
| 0.01 | 0.001 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.01 | 0.0001 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.01 | 1e-05 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |
| 0.01 | 1e-06 | 31 / 0 / 0 | 27 / 0 / 0 | 36 / 0 / 0 |

Recognized regression pair patterns: roc 91, digit 270, swap 100, passport 370. No labelled former-national-ID reissue was observed in this run. The passport pattern is compatible with renewal; it cannot establish that a renewal occurred.

## Conditional ceiling on the available fields

| World | Upper | Same found | Observed E under | Best E under | Above, lacking day | Lacking gender | Lacking nationality | Common name | None of four |
|---|---|---|---|---|---|---|---|---|---|
| reg | 0.1 | 5213 | 1247 | 1800 | 3147 | 1792 | 2387 | 2187 | 6 |
| reg | 0.01 | 5213 | 839 | 1286 | 3328 | 2012 | 2632 | 2454 | 66 |
| small | 0.1 | 5230 | 1249 | 1803 | 3161 | 1798 | 2396 | 2188 | 6 |
| small | 0.01 | 5230 | 841 | 1289 | 3342 | 2018 | 2641 | 2455 | 66 |
| large | 0.1 | 4913 | 1218 | 1732 | 2926 | 1677 | 2221 | 2127 | 4 |
| large | 0.01 | 4913 | 819 | 1249 | 3103 | 1886 | 2448 | 2391 | 57 |
| fresh | 0.1 | 5215 | 1277 | 1829 | 3123 | 1756 | 2324 | 2137 | 3 |
| fresh | 0.01 | 5215 | 853 | 1274 | 3352 | 1988 | 2584 | 2435 | 50 |
| double | 0.1 | 5205 | 1218 | 1952 | 2916 | 1663 | 2253 | 1756 | 5 |
| double | 0.01 | 5205 | 822 | 1369 | 3113 | 1927 | 2532 | 2008 | 70 |
| half | 0.1 | 5226 | 1282 | 1742 | 3236 | 1794 | 2437 | 2370 | 4 |
| half | 0.01 | 5226 | 839 | 1218 | 3454 | 1993 | 2675 | 2638 | 72 |
| shift | 0.1 | 5226 | 1364 | 1913 | 3044 | 1761 | 2329 | 2290 | 0 |
| shift | 0.01 | 5226 | 910 | 1383 | 3328 | 1975 | 2557 | 2601 | 14 |
| crowded | 0.1 | 4383 | 1053 | 1496 | 2619 | 1458 | 1983 | 2041 | 2 |
| crowded | 0.01 | 4383 | 723 | 1092 | 2789 | 1622 | 2163 | 2267 | 42 |
| OFAC (designated labels only; no calibration) | 0.1 | 939 | 343 | 343 | 133 | 596 | 167 | 596 | 0 |
| OFAC (designated labels only; no calibration) | 0.01 | 939 | 182 | 182 | 133 | 757 | 204 | 757 | 0 |

Missing-field categories overlap. Direct MATCH can succeed on a pair whose E misses the score cut. The model ceiling describes only D.

## Wrong MATCH / wrong NO_MATCH by Case kind

| World | Upper | Ordinary | Rare | Individual kinds with errors |
|---|---|---|---|---|
| reg | 0.1 | 0/0 | 15/0 | twins-near-name 12/0, namesakes-same-birthday 3/0 |
| reg | 0.01 | 0/0 | 13/0 | twins-near-name 12/0, namesakes-same-birthday 1/0 |
| small | 0.1 | 0/0 | 14/12 | two-people-name 0/12, twins-near-name 12/0, namesakes-same-birthday 2/0 |
| small | 0.01 | 0/0 | 13/12 | two-people-name 0/12, twins-near-name 12/0, namesakes-same-birthday 1/0 |
| large | 0.1 | 3/0 | 14/0 | dropped-character 1/0, dual-nationality 1/0, renewed-document 1/0, twins-near-name 12/0, namesakes-same-birthday 2/0 |
| large | 0.01 | 1/0 | 13/0 | dropped-character 1/0, twins-near-name 12/0, namesakes-same-birthday 1/0 |
| fresh | 0.1 | 1/0 | 13/0 | same-name-stranger 1/0, namesakes-same-birthday 1/0, twins-near-name 12/0 |
| fresh | 0.01 | 0/0 | 13/0 | namesakes-same-birthday 1/0, twins-near-name 12/0 |
| double | 0.1 | 1/0 | 12/0 | same-name-stranger 1/0, twins-near-name 12/0 |
| double | 0.01 | 0/0 | 12/0 | twins-near-name 12/0 |
| half | 0.1 | 0/0 | 14/0 | namesakes-same-birthday 1/0, twins-near-name 12/0, merged-profile 1/0 |
| half | 0.01 | 0/0 | 14/0 | namesakes-same-birthday 1/0, twins-near-name 12/0, merged-profile 1/0 |
| shift | 0.1 | 8/0 | 13/0 | same-name-stranger 2/0, family-household 1/0, near-name-stranger 2/0, namesakes-same-birthday 1/0, variant-character 1/0, dropped-character 2/0, twins-near-name 12/0 |
| shift | 0.01 | 0/0 | 12/0 | twins-near-name 12/0 |
| crowded | 0.1 | 3/0 | 13/0 | near-name-stranger 2/0, shape-typo 1/0, twins-near-name 12/0, namesakes-same-birthday 1/0 |
| crowded | 0.01 | 0/0 | 12/0 | twins-near-name 12/0 |
| OFAC (designated labels only; no calibration) | 0.1 | 0/4 | — | middle: one Latin token missing 0/2, married-name prefix, Latin 0/2 |
| OFAC (designated labels only; no calibration) | 0.01 | 0/4 | — | middle: one Latin token missing 0/2, married-name prefix, Latin 0/2 |

## Lower-cut posterior calibration on synthetic worlds

| World | Binary labels | Undecidable, omitted | ECE |
|---|---|---|---|
| reg | 183236 | 673 | 0.6232 |
| small | 67569 | 675 | 0.3462 |
| large | 402640 | 659 | 0.8797 |
| fresh | 186263 | 675 | 0.6199 |
| double | 180897 | 674 | 0.6230 |
| half | 186310 | 675 | 0.6214 |
| shift | 166641 | 675 | 0.8206 |
| crowded | 455813 | 592 | 0.6412 |

## Rare regression Cases after reading addresses and job fields

| Case kind | Designated found | Address agrees | Address differs | Title agrees | Title differs | All candidates wrong MATCH | All candidates wrong NO |
|---|---|---|---|---|---|---|---|
| age-as-date | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| born-after-death | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| byte-truncated | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| centenarian | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| company-person-name | 13 | 0 | 0 | 0 | 0 | 0 | 0 |
| competing-profiles | 26 | 13 | 13 | 15 | 11 | 0 | 0 |
| court-birth-correction | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| cyrillic-lookalike | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| deliberate-evader | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| duplicate-list-conflict | 26 | 26 | 0 | 26 | 0 | 0 | 0 |
| duplicate-national-id | 13 | 0 | 13 | 2 | 11 | 0 | 0 |
| fifteen-characters | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| fullwidth-latin | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| future-birth | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| gender-amended | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| greek-lookalike | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| id-in-name | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| invalid-leap-date | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| lunar-birth | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| mask-like-name | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| merged-profile | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| mojibake | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| name-digit | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| name-in-address | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| name-middle-dot | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| namesakes-same-birthday | 13 | 0 | 13 | 2 | 11 | 3 | 0 |
| person-company-name | 13 | 0 | 0 | 0 | 0 | 0 | 0 |
| reported-dead | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| right-to-left | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| sentinel-1900 | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| sentinel-9999 | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| single-character | 13 | 13 | 0 | 13 | 0 | 0 | 0 |
| supplementary-character | 12 | 12 | 0 | 12 | 0 | 0 | 0 |
| swapped-name-columns | 12 | 12 | 0 | 12 | 0 | 0 | 0 |
| twins-near-name | 12 | 12 | 0 | 4 | 8 | 12 | 0 |
| two-people-name | 10 | 0 | 0 | 0 | 0 | 0 | 0 |
| two-valid-ids | 12 | 12 | 0 | 12 | 0 | 0 | 0 |
| unknown-word | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| unrelated-aliases | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

Work-field counts use the customer title and the roles that the product reader actually returns. The customer TXT format supplies no structured customer employer to compare. Each rare kind, including zero-error kinds, has its own uncertainty bounds in the per-world JSON.\n
## Reproduction

| World | Seed | Cases | Output SHA-256 |
|---|---|---|---|
| reg | 20261202 | 10000 | 51c03451cc7c44443666ff973390eb0eb4315990c7f2c3b6e4bfd3bb9d12a903 |
| small | 20261202 | 10000 | 5122e4d314ce9c81b0c2959ea05e8ba7d6bffedc67e3fa9acca5e25f933697a6 |
| large | 20261202 | 10000 | 645d00b8680513666b4fbd1d8597cdd7b98f5bf3e567dc54448189ccc62529c3 |
| fresh | 27 | 10000 | eca22d8050d774cea6e5bea2a69e24fdff8a87b82bd5a8881c48973db73753d9 |
| double | 27 | 10000 | 1b3828fbce7a7e4a4eb28128c6d757bca7052acc3f131c10518d48e7f4c2e995 |
| half | 27 | 10000 | e463b09dfce166c3a949179993bfe253f7bb1497b98fc4d11321baaf864b8bce |
| shift | 27 | 10000 | 63f7a8da8185be0e0d743687de0e898deb16fae6b612cfc2e2343596746fd024 |
| crowded | 20261202 | 10000 | dfc6b0fad4e9d0e0002a8c5cd07acabd15e0480420476a9e92cd94e65cc0ec44 |
| OFAC (designated labels only; no calibration) | 20261202 | 1314 | 8bdd7f00e1a5920a7e53e30d39e95173aeb252bd5e2e388e451fe1ea37f7ff84 |

Both regression runs produced identical bytes. The two upper cuts and selected floors are fixed on all transfers. The official-list source hash and publication date, frozen parameter hashes and stress-table hashes are in each JSON. Reproduction commands and decision definitions are in the [tool README](README.md#third-funnel-experiment).
