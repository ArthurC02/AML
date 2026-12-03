# Where the review load comes from

None of the three name rules reached both gates on regression. The retained variant was one and the guarded upper cut was 0.01. It kept 5,226/5,256 findable same-person pairs (99.43%). The cap had already excluded or missed 30 of them. It removed 56.57% of different-person pairs reaching the cap, against 80% required. Review remained at 17.9551 pairs per Case, against 1.1177 today. All transfers use the regression selection. On the official list (designated targets only), the selected arm made 14 wrong NO_MATCH conclusions even at floor 0.001. All 14 were scored in the old unrelated or absent name category: 13 one-letter swaps and one held-out alias. Strict L2 admitted them on evidence the frozen scorer did not price as an agreement. This result measures the combined strict screen and frozen scorer.

All 5,226 findable same-person pairs reaching capped L1 survived the selected L2 on regression. The 30 earlier losses were 13 unretrieved and 17 outside the cap. The selected arm also recovered 13 mojibake pairs outside 083's historical findability definition, bringing the found same-person denominator for MATCH to 5,239. The no-day variant dropped all 13 byte-truncated findable pairs. At E < 0.01 the score-name guard prevented 12 wrong twin MATCH decisions and cost 147 true MATCH decisions on regression.

At the 083 operating point, 179,070 pairs remained in REVIEW, including 3,972 known same-person pairs. The largest evidence pattern, near/missing/missing/missing/missing/missing/missing/missing, contained 69,354 pairs (98 same). Starting at prior 0.002568, the near-name likelihood ratio alone produced a mean posterior of 0.682 (range 0.264–0.983). The remaining fields contributed a factor of one. Of all reviews, 176,470 had posterior at least 0.01 and the other 2,600 were protected, so none of the five tested floors could reject those remaining pairs.

## Regression review anatomy

| Dimension | Value | All REVIEW | Same-person REVIEW |
|---|---|---|---|
| passMask | 1 | 15 | 1 |
| passMask | 2 | 6231 | 97 |
| passMask | 8 | 161330 | 356 |
| passMask | 10 | 8173 | 2003 |
| passMask | 12 | 13 | 13 |
| passMask | 14 | 1 | 1 |
| passMask | 18 | 18 | 10 |
| passMask | 22 | 5 | 0 |
| passMask | 24 | 1820 | 115 |
| passMask | 26 | 1219 | 1152 |
| passMask | 28 | 33 | 31 |
| passMask | 30 | 212 | 193 |
| grade | alias | 199 | 0 |
| grade | exact | 11280 | 2678 |
| grade | near | 162997 | 515 |
| grade | reading | 3870 | 350 |
| grade | unrelated | 15 | 1 |
| grade | variant | 709 | 428 |
| birth | agree | 264 | 238 |
| birth | both-uncompared | 43 | 6 |
| birth | conflict | 5553 | 0 |
| birth | digit | 242 | 168 |
| birth | missing | 164028 | 2293 |
| birth | month | 213 | 198 |
| birth | partial | 7098 | 38 |
| birth | roc | 83 | 82 |
| birth | swap | 97 | 97 |
| birth | year | 1449 | 852 |
| gender | agree | 60500 | 1985 |
| gender | conflict | 1255 | 0 |
| gender | missing | 117315 | 1987 |
| nationality | agree | 46662 | 1249 |
| nationality | conflict | 324 | 78 |
| nationality | missing | 132084 | 2645 |
| document | agree | 15 | 1 |
| document | both-uncompared | 1978 | 202 |
| document | conflict | 242 | 0 |
| document | missing | 176485 | 3630 |
| document | passport | 350 | 139 |
| address | agree | 493 | 451 |
| address | conflict | 23875 | 238 |
| address | missing | 154702 | 3283 |
| posteriorDecile | 0 | 10905 | 0 |
| posteriorDecile | 1 | 6910 | 17 |
| posteriorDecile | 2 | 5044 | 41 |
| posteriorDecile | 3 | 5457 | 19 |
| posteriorDecile | 4 | 7595 | 73 |
| posteriorDecile | 5 | 22459 | 19 |
| posteriorDecile | 6 | 22448 | 63 |
| posteriorDecile | 7 | 34078 | 79 |
| posteriorDecile | 8 | 34171 | 379 |
| posteriorDecile | 9 | 30003 | 3282 |

Pass masks add document (1), name key (2), day and token (4), compatible Dice (8), and birth year and surname (16). Each dimension has the same pair denominator.

## Most frequent combinations of evidence

| Name / birth / gender / nationality / document / address / other / work | REVIEW | Same | Mean posterior |
|---|---|---|---|
| near/missing/missing/missing/missing/missing/missing/missing | 69354 | 98 | 0.6816 |
| near/missing/agree/missing/missing/missing/missing/missing | 24805 | 87 | 0.7912 |
| near/missing/missing/agree/missing/missing/missing/missing | 15697 | 31 | 0.8340 |
| near/missing/agree/agree/missing/missing/missing/missing | 10899 | 37 | 0.9073 |
| near/missing/missing/missing/missing/conflict/missing/missing | 6525 | 0 | 0.1335 |
| near/missing/missing/missing/missing/missing/missing/title-conflict | 4886 | 0 | 0.4868 |
| near/missing/agree/missing/missing/conflict/missing/missing | 4290 | 0 | 0.2219 |
| near/missing/agree/missing/missing/missing/missing/title-conflict | 2920 | 0 | 0.6357 |
| near/missing/missing/agree/missing/conflict/missing/missing | 2806 | 0 | 0.2691 |
| near/missing/agree/agree/missing/conflict/missing/missing | 2415 | 0 | 0.4000 |
| exact/missing/missing/missing/missing/missing/missing/missing | 2342 | 272 | 0.8712 |
| near/missing/missing/agree/missing/missing/missing/title-conflict | 1874 | 0 | 0.6805 |

## Screen variants and burden at guarded E < 0.1

| World | L2 | Kept / findable | Recall | Different removed | Candidates/Case | REVIEW/Case | Today REVIEW/Case | ms/Case |
|---|---|---|---|---|---|---|---|---|
| reg | one | 5226/5256 | 99.43% | 56.57% | 18.375 | 17.924 | 1.118 | 4.43 |
| reg | one-no-day | 5213/5256 | 99.18% | 56.61% | 18.359 | 17.909 | 1.118 | 4.43 |
| reg | two | 5226/5256 | 99.43% | 56.29% | 18.490 | 17.934 | 1.118 | 4.44 |
| small | one | 5243/5256 | 99.75% | 78.80% | 6.827 | 6.615 | 0.768 | 2.47 |
| small | one-no-day | 5230/5256 | 99.51% | 78.84% | 6.814 | 6.601 | 0.768 | 2.46 |
| small | two | 5243/5256 | 99.75% | 78.48% | 6.923 | 6.618 | 0.768 | 2.49 |
| large | one | 4915/5256 | 93.51% | 17.80% | 40.274 | 39.050 | 4.844 | 34.43 |
| large | one-no-day | 4913/5256 | 93.47% | 17.82% | 40.262 | 39.038 | 4.844 | 34.42 |
| large | two | 4915/5256 | 93.51% | 17.66% | 40.343 | 39.092 | 4.844 | 34.43 |
| fresh | one | 5228/5261 | 99.37% | 55.49% | 18.678 | 18.217 | 1.144 | 7.02 |
| fresh | one-no-day | 5215/5261 | 99.13% | 55.52% | 18.664 | 18.203 | 1.144 | 7.01 |
| fresh | two | 5228/5261 | 99.37% | 55.21% | 18.794 | 18.226 | 1.144 | 7.04 |
| double | one | 5217/5265 | 99.09% | 56.69% | 18.136 | 17.703 | 1.021 | 6.94 |
| double | one-no-day | 5204/5265 | 98.84% | 56.72% | 18.121 | 17.689 | 1.021 | 6.93 |
| double | two | 5217/5265 | 99.09% | 56.42% | 18.245 | 17.713 | 1.021 | 6.97 |
| half | one | 5239/5260 | 99.60% | 55.77% | 18.684 | 18.221 | 1.159 | 6.32 |
| half | one-no-day | 5226/5260 | 99.35% | 55.80% | 18.669 | 18.205 | 1.159 | 6.32 |
| half | two | 5239/5260 | 99.60% | 55.45% | 18.814 | 18.231 | 1.159 | 6.35 |
| shift | one | 5239/5261 | 99.58% | 60.41% | 16.719 | 16.306 | 1.071 | 5.43 |
| shift | one-no-day | 5226/5261 | 99.33% | 60.44% | 16.704 | 16.291 | 1.071 | 5.42 |
| shift | two | 5239/5261 | 99.58% | 60.12% | 16.838 | 16.315 | 1.071 | 5.45 |
| crowded | one | 4396/5258 | 83.61% | 7.40% | 45.583 | 42.638 | 14.277 | 14.26 |
| crowded | one-no-day | 4383/5258 | 83.36% | 7.40% | 45.579 | 42.635 | 14.277 | 14.25 |
| crowded | two | 4396/5258 | 83.61% | 7.13% | 45.713 | 42.644 | 14.277 | 14.27 |
| OFAC (designated labels only) | one | 1099/1114 | 98.65% | 44.75% | 0.941 | 0.776 | 0.387 | 1.13 |
| OFAC (designated labels only) | one-no-day | 1024/1114 | 91.92% | 44.75% | 0.884 | 0.718 | 0.387 | 1.10 |
| OFAC (designated labels only) | two | 1099/1114 | 98.65% | 44.75% | 0.947 | 0.776 | 0.387 | 1.12 |

## Current product and the frozen name layer at both cuts

| World | Decision | True MATCH / found | True MATCH / available | Wrong MATCH (upper 95%) | Wrong NO (upper 95%) | Empty Cases | REVIEW/Case |
|---|---|---|---|---|---|---|---|
| reg | today | 172/4564 (3.77%) | 172/5474 (3.14%) | 1 (2.71%) | 95 (1.77%) | 1971 | 1.118 |
| reg | one/0.1/guard | 999/5239 (19.07%) | 999/5474 (18.25%) | 3 (0.77%) | 0 (0.09%) | 112 | 17.924 |
| reg | one/0.01/guard | 691/5239 (13.19%) | 691/5474 (12.62%) | 1 (0.68%) | 0 (0.09%) | 112 | 17.955 |
| small | today | 172/4564 (3.77%) | 172/5474 (3.14%) | 1 (2.71%) | 95 (3.25%) | 2424 | 0.768 |
| small | one/0.1/guard | 999/5257 (19.00%) | 999/5474 (18.25%) | 2 (0.63%) | 0 (0.27%) | 326 | 6.615 |
| small | one/0.01/guard | 691/5257 (13.14%) | 691/5474 (12.62%) | 1 (0.68%) | 0 (0.27%) | 326 | 6.646 |
| large | today | 172/4564 (3.77%) | 172/5474 (3.14%) | 1 (2.71%) | 95 (0.29%) | 936 | 4.844 |
| large | one/0.1/guard | 996/4928 (20.21%) | 996/5474 (18.20%) | 3 (0.77%) | 0 (0.03%) | 28 | 39.050 |
| large | one/0.01/guard | 690/4928 (14.00%) | 690/5474 (12.61%) | 2 (0.91%) | 0 (0.03%) | 28 | 39.081 |
| fresh | today | 185/4573 (4.05%) | 185/5474 (3.38%) | 2 (3.33%) | 99 (1.74%) | 1954 | 1.144 |
| fresh | one/0.1/guard | 1050/5242 (20.03%) | 1050/5474 (19.18%) | 2 (0.60%) | 0 (0.08%) | 115 | 18.217 |
| fresh | one/0.01/guard | 715/5242 (13.64%) | 715/5474 (13.06%) | 1 (0.66%) | 0 (0.08%) | 115 | 18.250 |
| double | today | 147/4149 (3.54%) | 147/5474 (2.69%) | 3 (5.09%) | 184 (3.22%) | 2304 | 1.021 |
| double | one/0.1/guard | 875/5231 (16.73%) | 875/5474 (15.98%) | 1 (0.54%) | 0 (0.09%) | 119 | 17.703 |
| double | one/0.01/guard | 643/5231 (12.29%) | 643/5474 (11.75%) | 0 (0.46%) | 0 (0.09%) | 119 | 17.726 |
| half | today | 194/4790 (4.05%) | 194/5474 (3.54%) | 2 (3.18%) | 54 (0.97%) | 1806 | 1.159 |
| half | one/0.1/guard | 1107/5253 (21.07%) | 1107/5474 (20.22%) | 2 (0.57%) | 0 (0.08%) | 94 | 18.221 |
| half | one/0.01/guard | 743/5253 (14.14%) | 743/5474 (13.57%) | 2 (0.84%) | 0 (0.08%) | 94 | 18.257 |
| shift | today | 179/4573 (3.91%) | 179/5474 (3.27%) | 1 (2.61%) | 99 (1.89%) | 2016 | 1.071 |
| shift | one/0.1/guard | 1093/5255 (20.80%) | 1093/5474 (19.97%) | 4 (0.83%) | 0 (0.10%) | 114 | 16.306 |
| shift | one/0.01/guard | 758/5255 (14.42%) | 758/5474 (13.85%) | 0 (0.39%) | 0 (0.10%) | 114 | 16.340 |
| crowded | today | 140/4558 (3.07%) | 140/5474 (2.56%) | 0 (2.12%) | 99 (0.08%) | 500 | 14.277 |
| crowded | one/0.1/guard | 865/4409 (19.62%) | 865/5474 (15.80%) | 1 (0.55%) | 0 (0.01%) | 14 | 42.638 |
| crowded | one/0.01/guard | 617/4409 (13.99%) | 617/5474 (11.27%) | 0 (0.48%) | 0 (0.01%) | 14 | 42.663 |
| OFAC (designated labels only) | today | 83/584 (14.21%) | 83/1114 (7.45%) | 0 (3.54%) | 0 (3.17%) | 628 | 0.387 |
| OFAC (designated labels only) | one/0.1/guard | 192/1099 (17.47%) | 192/1114 (17.24%) | 0 (1.55%) | 14 (100.00%) | 115 | 0.776 |
| OFAC (designated labels only) | one/0.01/guard | 182/1099 (16.56%) | 182/1114 (16.34%) | 0 (1.63%) | 14 (100.00%) | 115 | 0.784 |

Bounds are one-sided Clopper–Pearson bounds among labelled conclusions in the named direction. Either conclusion on undecidable truth is unsafe. Unknown official-list background pairs contribute workload only.

## What the score MATCH name guard changes

| World | E cut | Twin wrong MATCH free | Twin wrong MATCH guarded | Same MATCH lost | Same MATCH gained | Wrong MATCH prevented | Wrong MATCH introduced |
|---|---|---|---|---|---|---|---|
| reg | 0.1 | 12 | 0 | 242 | 0 | 12 | 0 |
| reg | 0.01 | 12 | 0 | 147 | 0 | 12 | 0 |
| small | 0.1 | 12 | 0 | 244 | 0 | 12 | 0 |
| small | 0.01 | 12 | 0 | 149 | 0 | 12 | 0 |
| large | 0.1 | 12 | 0 | 216 | 0 | 14 | 0 |
| large | 0.01 | 12 | 0 | 128 | 0 | 12 | 0 |
| fresh | 0.1 | 12 | 0 | 221 | 0 | 12 | 0 |
| fresh | 0.01 | 12 | 0 | 139 | 0 | 12 | 0 |
| double | 0.1 | 12 | 0 | 337 | 0 | 12 | 0 |
| double | 0.01 | 12 | 0 | 181 | 0 | 12 | 0 |
| half | 0.1 | 12 | 0 | 171 | 0 | 12 | 0 |
| half | 0.01 | 12 | 0 | 96 | 0 | 12 | 0 |
| shift | 0.1 | 12 | 0 | 263 | 0 | 17 | 0 |
| shift | 0.01 | 12 | 0 | 152 | 0 | 12 | 0 |
| crowded | 0.1 | 12 | 0 | 182 | 0 | 15 | 0 |
| crowded | 0.01 | 12 | 0 | 109 | 0 | 12 | 0 |
| OFAC (designated labels only) | 0.1 | — | — | 151 | 0 | 0 | 0 |
| OFAC (designated labels only) | 0.01 | — | — | 0 | 0 | 0 | 0 |

## Errors at the frozen guarded cut

| World | Ordinary MATCH / NO | Rare MATCH / NO | Kinds with errors |
|---|---|---|---|
| reg | 0/0 | 1/0 | namesakes-same-birthday 1/0 |
| small | 0/0 | 1/0 | namesakes-same-birthday 1/0 |
| large | 1/0 | 1/0 | dropped-character 1/0, namesakes-same-birthday 1/0 |
| fresh | 0/0 | 1/0 | namesakes-same-birthday 1/0 |
| double | 0/0 | 0/0 | none |
| half | 0/0 | 2/0 | namesakes-same-birthday 1/0, merged-profile 1/0 |
| shift | 0/0 | 0/0 | none |
| crowded | 0/0 | 0/0 | none |
| OFAC (designated labels only) | 0/14 | — | typo: one Latin letter swapped 0/13, alias-held-out 0/1 |

## Losses by kind and by point in the screen

| World | L2 | Kind | Kept/findable | Recall | Before L2 | At L2 | Reason and count |
|---|---|---|---|---|---|---|---|
| reg | one | dropped-character | 148/150 | 98.67% | 2 | 0 | outside-L1-cap ×2 |
| reg | one | married-prefix | 120/125 | 96.00% | 5 | 0 | outside-L1-cap ×5 |
| reg | one | shape-typo | 127/130 | 97.69% | 3 | 0 | outside-L1-cap ×3 |
| reg | one | added-character | 93/95 | 97.89% | 2 | 0 | outside-L1-cap ×2 |
| reg | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| reg | one | keyboard-neighbour | 105/110 | 95.45% | 5 | 0 | outside-L1-cap ×5 |
| reg | one-no-day | dropped-character | 148/150 | 98.67% | 2 | 0 | outside-L1-cap ×2 |
| reg | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| reg | one-no-day | married-prefix | 120/125 | 96.00% | 5 | 0 | outside-L1-cap ×5 |
| reg | one-no-day | shape-typo | 127/130 | 97.69% | 3 | 0 | outside-L1-cap ×3 |
| reg | one-no-day | added-character | 93/95 | 97.89% | 2 | 0 | outside-L1-cap ×2 |
| reg | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| reg | one-no-day | keyboard-neighbour | 105/110 | 95.45% | 5 | 0 | outside-L1-cap ×5 |
| reg | two | dropped-character | 148/150 | 98.67% | 2 | 0 | outside-L1-cap ×2 |
| reg | two | married-prefix | 120/125 | 96.00% | 5 | 0 | outside-L1-cap ×5 |
| reg | two | shape-typo | 127/130 | 97.69% | 3 | 0 | outside-L1-cap ×3 |
| reg | two | added-character | 93/95 | 97.89% | 2 | 0 | outside-L1-cap ×2 |
| reg | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| reg | two | keyboard-neighbour | 105/110 | 95.45% | 5 | 0 | outside-L1-cap ×5 |
| small | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| small | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| small | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| small | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| large | one | same-record | 1325/1350 | 98.15% | 25 | 0 | outside-L1-cap ×25 |
| large | one | birth-digit | 99/100 | 99.00% | 1 | 0 | outside-L1-cap ×1 |
| large | one | name-order | 205/210 | 97.62% | 5 | 0 | outside-L1-cap ×5 |
| large | one | romanisation | 268/270 | 99.26% | 2 | 0 | outside-L1-cap ×2 |
| large | one | birth-year-only | 457/460 | 99.35% | 3 | 0 | outside-L1-cap ×3 |
| large | one | dropped-character | 82/150 | 54.67% | 68 | 0 | outside-L1-cap ×68 |
| large | one | byte-truncated | 2/13 | 15.38% | 11 | 0 | outside-L1-cap ×11 |
| large | one | address-move | 257/260 | 98.85% | 3 | 0 | outside-L1-cap ×3 |
| large | one | married-prefix | 67/125 | 53.60% | 58 | 0 | outside-L1-cap ×58 |
| large | one | shape-typo | 89/130 | 68.46% | 41 | 0 | outside-L1-cap ×41 |
| large | one | different-document-types | 139/140 | 99.29% | 1 | 0 | outside-L1-cap ×1 |
| large | one | dual-nationality | 176/180 | 97.78% | 4 | 0 | outside-L1-cap ×4 |
| large | one | renewed-document | 154/155 | 99.35% | 1 | 0 | outside-L1-cap ×1 |
| large | one | added-character | 50/95 | 52.63% | 45 | 0 | outside-L1-cap ×45 |
| large | one | future-birth | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| large | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| large | one | keyboard-neighbour | 55/110 | 50.00% | 55 | 0 | outside-L1-cap ×55 |
| large | one | lunar-birth | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | one | sentinel-1900 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | one | age-as-date | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | one-no-day | same-record | 1325/1350 | 98.15% | 25 | 0 | outside-L1-cap ×25 |
| large | one-no-day | birth-digit | 99/100 | 99.00% | 1 | 0 | outside-L1-cap ×1 |
| large | one-no-day | name-order | 205/210 | 97.62% | 5 | 0 | outside-L1-cap ×5 |
| large | one-no-day | romanisation | 268/270 | 99.26% | 2 | 0 | outside-L1-cap ×2 |
| large | one-no-day | birth-year-only | 457/460 | 99.35% | 3 | 0 | outside-L1-cap ×3 |
| large | one-no-day | dropped-character | 82/150 | 54.67% | 68 | 0 | outside-L1-cap ×68 |
| large | one-no-day | byte-truncated | 0/13 | 0.00% | 11 | 2 | day-fragment-rule-disabled ×2, outside-L1-cap ×11 |
| large | one-no-day | address-move | 257/260 | 98.85% | 3 | 0 | outside-L1-cap ×3 |
| large | one-no-day | married-prefix | 67/125 | 53.60% | 58 | 0 | outside-L1-cap ×58 |
| large | one-no-day | shape-typo | 89/130 | 68.46% | 41 | 0 | outside-L1-cap ×41 |
| large | one-no-day | different-document-types | 139/140 | 99.29% | 1 | 0 | outside-L1-cap ×1 |
| large | one-no-day | dual-nationality | 176/180 | 97.78% | 4 | 0 | outside-L1-cap ×4 |
| large | one-no-day | renewed-document | 154/155 | 99.35% | 1 | 0 | outside-L1-cap ×1 |
| large | one-no-day | added-character | 50/95 | 52.63% | 45 | 0 | outside-L1-cap ×45 |
| large | one-no-day | future-birth | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| large | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| large | one-no-day | keyboard-neighbour | 55/110 | 50.00% | 55 | 0 | outside-L1-cap ×55 |
| large | one-no-day | lunar-birth | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | one-no-day | sentinel-1900 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | one-no-day | age-as-date | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | two | same-record | 1325/1350 | 98.15% | 25 | 0 | outside-L1-cap ×25 |
| large | two | birth-digit | 99/100 | 99.00% | 1 | 0 | outside-L1-cap ×1 |
| large | two | name-order | 205/210 | 97.62% | 5 | 0 | outside-L1-cap ×5 |
| large | two | romanisation | 268/270 | 99.26% | 2 | 0 | outside-L1-cap ×2 |
| large | two | birth-year-only | 457/460 | 99.35% | 3 | 0 | outside-L1-cap ×3 |
| large | two | dropped-character | 82/150 | 54.67% | 68 | 0 | outside-L1-cap ×68 |
| large | two | byte-truncated | 2/13 | 15.38% | 11 | 0 | outside-L1-cap ×11 |
| large | two | address-move | 257/260 | 98.85% | 3 | 0 | outside-L1-cap ×3 |
| large | two | married-prefix | 67/125 | 53.60% | 58 | 0 | outside-L1-cap ×58 |
| large | two | shape-typo | 89/130 | 68.46% | 41 | 0 | outside-L1-cap ×41 |
| large | two | different-document-types | 139/140 | 99.29% | 1 | 0 | outside-L1-cap ×1 |
| large | two | dual-nationality | 176/180 | 97.78% | 4 | 0 | outside-L1-cap ×4 |
| large | two | renewed-document | 154/155 | 99.35% | 1 | 0 | outside-L1-cap ×1 |
| large | two | added-character | 50/95 | 52.63% | 45 | 0 | outside-L1-cap ×45 |
| large | two | future-birth | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| large | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| large | two | keyboard-neighbour | 55/110 | 50.00% | 55 | 0 | outside-L1-cap ×55 |
| large | two | lunar-birth | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | two | sentinel-1900 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| large | two | age-as-date | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| fresh | one | added-character | 94/95 | 98.95% | 1 | 0 | outside-L1-cap ×1 |
| fresh | one | married-prefix | 122/125 | 97.60% | 3 | 0 | outside-L1-cap ×3 |
| fresh | one | keyboard-neighbour | 104/110 | 94.55% | 6 | 0 | outside-L1-cap ×6 |
| fresh | one | dropped-character | 144/150 | 96.00% | 6 | 0 | outside-L1-cap ×6 |
| fresh | one | shape-typo | 126/130 | 96.92% | 4 | 0 | outside-L1-cap ×4 |
| fresh | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| fresh | one-no-day | added-character | 94/95 | 98.95% | 1 | 0 | outside-L1-cap ×1 |
| fresh | one-no-day | married-prefix | 122/125 | 97.60% | 3 | 0 | outside-L1-cap ×3 |
| fresh | one-no-day | keyboard-neighbour | 104/110 | 94.55% | 6 | 0 | outside-L1-cap ×6 |
| fresh | one-no-day | dropped-character | 144/150 | 96.00% | 6 | 0 | outside-L1-cap ×6 |
| fresh | one-no-day | shape-typo | 126/130 | 96.92% | 4 | 0 | outside-L1-cap ×4 |
| fresh | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| fresh | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| fresh | two | added-character | 94/95 | 98.95% | 1 | 0 | outside-L1-cap ×1 |
| fresh | two | married-prefix | 122/125 | 97.60% | 3 | 0 | outside-L1-cap ×3 |
| fresh | two | keyboard-neighbour | 104/110 | 94.55% | 6 | 0 | outside-L1-cap ×6 |
| fresh | two | dropped-character | 144/150 | 96.00% | 6 | 0 | outside-L1-cap ×6 |
| fresh | two | shape-typo | 126/130 | 96.92% | 4 | 0 | outside-L1-cap ×4 |
| fresh | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| double | one | married-prefix | 120/125 | 96.00% | 4 | 1 | outside-L1-cap ×4, two-errors-short-name ×1 |
| double | one | added-character | 185/190 | 97.37% | 5 | 0 | outside-L1-cap ×5 |
| double | one | dropped-character | 293/300 | 97.67% | 7 | 0 | outside-L1-cap ×7 |
| double | one | shape-typo | 254/260 | 97.69% | 6 | 0 | outside-L1-cap ×6 |
| double | one | keyboard-neighbour | 208/220 | 94.55% | 12 | 0 | outside-L1-cap ×12 |
| double | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| double | one-no-day | married-prefix | 120/125 | 96.00% | 4 | 1 | outside-L1-cap ×4, two-errors-short-name ×1 |
| double | one-no-day | added-character | 185/190 | 97.37% | 5 | 0 | outside-L1-cap ×5 |
| double | one-no-day | dropped-character | 293/300 | 97.67% | 7 | 0 | outside-L1-cap ×7 |
| double | one-no-day | shape-typo | 254/260 | 97.69% | 6 | 0 | outside-L1-cap ×6 |
| double | one-no-day | keyboard-neighbour | 208/220 | 94.55% | 12 | 0 | outside-L1-cap ×12 |
| double | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| double | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| double | two | married-prefix | 120/125 | 96.00% | 4 | 1 | outside-L1-cap ×4, two-errors-short-name ×1 |
| double | two | added-character | 185/190 | 97.37% | 5 | 0 | outside-L1-cap ×5 |
| double | two | dropped-character | 293/300 | 97.67% | 7 | 0 | outside-L1-cap ×7 |
| double | two | shape-typo | 254/260 | 97.69% | 6 | 0 | outside-L1-cap ×6 |
| double | two | keyboard-neighbour | 208/220 | 94.55% | 12 | 0 | outside-L1-cap ×12 |
| double | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| half | one | added-character | 47/48 | 97.92% | 1 | 0 | outside-L1-cap ×1 |
| half | one | married-prefix | 119/125 | 95.20% | 6 | 0 | outside-L1-cap ×6 |
| half | one | shape-typo | 64/65 | 98.46% | 1 | 0 | outside-L1-cap ×1 |
| half | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| half | one-no-day | added-character | 47/48 | 97.92% | 1 | 0 | outside-L1-cap ×1 |
| half | one-no-day | married-prefix | 119/125 | 95.20% | 6 | 0 | outside-L1-cap ×6 |
| half | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| half | one-no-day | shape-typo | 64/65 | 98.46% | 1 | 0 | outside-L1-cap ×1 |
| half | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| half | two | added-character | 47/48 | 97.92% | 1 | 0 | outside-L1-cap ×1 |
| half | two | married-prefix | 119/125 | 95.20% | 6 | 0 | outside-L1-cap ×6 |
| half | two | shape-typo | 64/65 | 98.46% | 1 | 0 | outside-L1-cap ×1 |
| half | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| shift | one | married-prefix | 122/125 | 97.60% | 3 | 0 | outside-L1-cap ×3 |
| shift | one | dropped-character | 146/150 | 97.33% | 4 | 0 | outside-L1-cap ×4 |
| shift | one | shape-typo | 128/130 | 98.46% | 2 | 0 | outside-L1-cap ×2 |
| shift | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| shift | one-no-day | married-prefix | 122/125 | 97.60% | 3 | 0 | outside-L1-cap ×3 |
| shift | one-no-day | dropped-character | 146/150 | 97.33% | 4 | 0 | outside-L1-cap ×4 |
| shift | one-no-day | shape-typo | 128/130 | 98.46% | 2 | 0 | outside-L1-cap ×2 |
| shift | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| shift | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| shift | two | married-prefix | 122/125 | 97.60% | 3 | 0 | outside-L1-cap ×3 |
| shift | two | dropped-character | 146/150 | 97.33% | 4 | 0 | outside-L1-cap ×4 |
| shift | two | shape-typo | 128/130 | 98.46% | 2 | 0 | outside-L1-cap ×2 |
| shift | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| crowded | one | same-record | 1204/1350 | 89.19% | 146 | 0 | outside-L1-cap ×146 |
| crowded | one | birth-digit | 82/100 | 82.00% | 18 | 0 | outside-L1-cap ×18 |
| crowded | one | name-order | 60/210 | 28.57% | 150 | 0 | outside-L1-cap ×150 |
| crowded | one | romanisation | 250/270 | 92.59% | 20 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×1, not-retrieved/no-document-or-name-key/no-shared-full-day/dice-below-floor/no-shared-year ×2, outside-L1-cap ×17 |
| crowded | one | birth-year-only | 392/460 | 85.22% | 68 | 0 | outside-L1-cap ×68 |
| crowded | one | gender-missing | 148/160 | 92.50% | 12 | 0 | outside-L1-cap ×12 |
| crowded | one | homophone | 179/180 | 99.44% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one | dropped-character | 53/150 | 35.33% | 97 | 0 | outside-L1-cap ×97 |
| crowded | one | born-after-death | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one | address-move | 236/260 | 90.77% | 24 | 0 | outside-L1-cap ×24 |
| crowded | one | married-prefix | 47/125 | 37.60% | 78 | 0 | outside-L1-cap ×78 |
| crowded | one | legal-name-change | 73/80 | 91.25% | 7 | 0 | outside-L1-cap ×7 |
| crowded | one | shape-typo | 113/130 | 86.92% | 17 | 0 | outside-L1-cap ×17 |
| crowded | one | nationality-change | 61/75 | 81.33% | 14 | 0 | outside-L1-cap ×14 |
| crowded | one | duplicate-list-conflict | 24/26 | 92.31% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one | different-document-types | 129/140 | 92.14% | 11 | 0 | outside-L1-cap ×11 |
| crowded | one | dual-nationality | 171/180 | 95.00% | 9 | 0 | outside-L1-cap ×9 |
| crowded | one | simplified-script | 259/260 | 99.62% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one | day-month-swap | 86/100 | 86.00% | 14 | 0 | outside-L1-cap ×14 |
| crowded | one | renewed-document | 139/155 | 89.68% | 16 | 0 | outside-L1-cap ×16 |
| crowded | one | added-character | 43/95 | 45.26% | 52 | 0 | outside-L1-cap ×52 |
| crowded | one | future-birth | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one | centenarian | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| crowded | one | keyboard-neighbour | 32/110 | 29.09% | 78 | 0 | outside-L1-cap ×78 |
| crowded | one | lunar-birth | 10/13 | 76.92% | 3 | 0 | outside-L1-cap ×3 |
| crowded | one | reported-dead | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one | invalid-leap-date | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one | sentinel-9999 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one | sentinel-1900 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one | age-as-date | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | same-record | 1204/1350 | 89.19% | 146 | 0 | outside-L1-cap ×146 |
| crowded | one-no-day | birth-digit | 82/100 | 82.00% | 18 | 0 | outside-L1-cap ×18 |
| crowded | one-no-day | name-order | 60/210 | 28.57% | 150 | 0 | outside-L1-cap ×150 |
| crowded | one-no-day | romanisation | 250/270 | 92.59% | 20 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×1, not-retrieved/no-document-or-name-key/no-shared-full-day/dice-below-floor/no-shared-year ×2, outside-L1-cap ×17 |
| crowded | one-no-day | birth-year-only | 392/460 | 85.22% | 68 | 0 | outside-L1-cap ×68 |
| crowded | one-no-day | gender-missing | 148/160 | 92.50% | 12 | 0 | outside-L1-cap ×12 |
| crowded | one-no-day | homophone | 179/180 | 99.44% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | dropped-character | 53/150 | 35.33% | 97 | 0 | outside-L1-cap ×97 |
| crowded | one-no-day | byte-truncated | 0/13 | 0.00% | 0 | 13 | day-fragment-rule-disabled ×13 |
| crowded | one-no-day | born-after-death | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one-no-day | address-move | 236/260 | 90.77% | 24 | 0 | outside-L1-cap ×24 |
| crowded | one-no-day | married-prefix | 47/125 | 37.60% | 78 | 0 | outside-L1-cap ×78 |
| crowded | one-no-day | legal-name-change | 73/80 | 91.25% | 7 | 0 | outside-L1-cap ×7 |
| crowded | one-no-day | shape-typo | 113/130 | 86.92% | 17 | 0 | outside-L1-cap ×17 |
| crowded | one-no-day | nationality-change | 61/75 | 81.33% | 14 | 0 | outside-L1-cap ×14 |
| crowded | one-no-day | duplicate-list-conflict | 24/26 | 92.31% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one-no-day | different-document-types | 129/140 | 92.14% | 11 | 0 | outside-L1-cap ×11 |
| crowded | one-no-day | dual-nationality | 171/180 | 95.00% | 9 | 0 | outside-L1-cap ×9 |
| crowded | one-no-day | simplified-script | 259/260 | 99.62% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | day-month-swap | 86/100 | 86.00% | 14 | 0 | outside-L1-cap ×14 |
| crowded | one-no-day | renewed-document | 139/155 | 89.68% | 16 | 0 | outside-L1-cap ×16 |
| crowded | one-no-day | added-character | 43/95 | 45.26% | 52 | 0 | outside-L1-cap ×52 |
| crowded | one-no-day | future-birth | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | centenarian | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one-no-day | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| crowded | one-no-day | keyboard-neighbour | 32/110 | 29.09% | 78 | 0 | outside-L1-cap ×78 |
| crowded | one-no-day | lunar-birth | 10/13 | 76.92% | 3 | 0 | outside-L1-cap ×3 |
| crowded | one-no-day | reported-dead | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | invalid-leap-date | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | one-no-day | sentinel-9999 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | sentinel-1900 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | one-no-day | age-as-date | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | same-record | 1204/1350 | 89.19% | 146 | 0 | outside-L1-cap ×146 |
| crowded | two | birth-digit | 82/100 | 82.00% | 18 | 0 | outside-L1-cap ×18 |
| crowded | two | name-order | 60/210 | 28.57% | 150 | 0 | outside-L1-cap ×150 |
| crowded | two | romanisation | 250/270 | 92.59% | 20 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×1, not-retrieved/no-document-or-name-key/no-shared-full-day/dice-below-floor/no-shared-year ×2, outside-L1-cap ×17 |
| crowded | two | birth-year-only | 392/460 | 85.22% | 68 | 0 | outside-L1-cap ×68 |
| crowded | two | gender-missing | 148/160 | 92.50% | 12 | 0 | outside-L1-cap ×12 |
| crowded | two | homophone | 179/180 | 99.44% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | dropped-character | 53/150 | 35.33% | 97 | 0 | outside-L1-cap ×97 |
| crowded | two | born-after-death | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | two | address-move | 236/260 | 90.77% | 24 | 0 | outside-L1-cap ×24 |
| crowded | two | married-prefix | 47/125 | 37.60% | 78 | 0 | outside-L1-cap ×78 |
| crowded | two | legal-name-change | 73/80 | 91.25% | 7 | 0 | outside-L1-cap ×7 |
| crowded | two | shape-typo | 113/130 | 86.92% | 17 | 0 | outside-L1-cap ×17 |
| crowded | two | nationality-change | 61/75 | 81.33% | 14 | 0 | outside-L1-cap ×14 |
| crowded | two | duplicate-list-conflict | 24/26 | 92.31% | 2 | 0 | outside-L1-cap ×2 |
| crowded | two | different-document-types | 129/140 | 92.14% | 11 | 0 | outside-L1-cap ×11 |
| crowded | two | dual-nationality | 171/180 | 95.00% | 9 | 0 | outside-L1-cap ×9 |
| crowded | two | simplified-script | 259/260 | 99.62% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | day-month-swap | 86/100 | 86.00% | 14 | 0 | outside-L1-cap ×14 |
| crowded | two | renewed-document | 139/155 | 89.68% | 16 | 0 | outside-L1-cap ×16 |
| crowded | two | added-character | 43/95 | 45.26% | 52 | 0 | outside-L1-cap ×52 |
| crowded | two | future-birth | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | centenarian | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | two | id-in-name | 0/13 | 0.00% | 13 | 0 | not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×13 |
| crowded | two | keyboard-neighbour | 32/110 | 29.09% | 78 | 0 | outside-L1-cap ×78 |
| crowded | two | lunar-birth | 10/13 | 76.92% | 3 | 0 | outside-L1-cap ×3 |
| crowded | two | reported-dead | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | invalid-leap-date | 11/13 | 84.62% | 2 | 0 | outside-L1-cap ×2 |
| crowded | two | sentinel-9999 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | sentinel-1900 | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| crowded | two | age-as-date | 12/13 | 92.31% | 1 | 0 | outside-L1-cap ×1 |
| OFAC (designated labels only) | one | order: reversed Latin parts | 92/100 | 92.00% | 0 | 8 | no-qualifying-name-or-document ×8 |
| OFAC (designated labels only) | one | alias-held-out | 50/57 | 87.72% | 3 | 4 | no-qualifying-name-or-document ×4, not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×2, not-retrieved/no-document-or-name-key/no-shared-full-day/dice-below-floor/year-no-surname-key ×1 |
| OFAC (designated labels only) | one-no-day | order: reversed Latin parts | 32/100 | 32.00% | 0 | 68 | day-fragment-rule-disabled ×60, no-qualifying-name-or-document ×8 |
| OFAC (designated labels only) | one-no-day | alias-held-out | 35/57 | 61.40% | 3 | 19 | day-fragment-rule-disabled ×11, no-qualifying-name-or-document ×4, not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×2, not-retrieved/no-document-or-name-key/no-shared-full-day/dice-below-floor/year-no-surname-key ×1, two-errors ×4 |
| OFAC (designated labels only) | two | order: reversed Latin parts | 92/100 | 92.00% | 0 | 8 | no-qualifying-name-or-document ×8 |
| OFAC (designated labels only) | two | alias-held-out | 50/57 | 87.72% | 3 | 4 | no-qualifying-name-or-document ×4, not-retrieved/no-document-or-name-key/day-no-token/dice-below-floor/year-no-surname-key ×2, not-retrieved/no-document-or-name-key/no-shared-full-day/dice-below-floor/year-no-surname-key ×1 |

## Official-list recall by kind, designated targets only

| L2 | Kind | Findable | Kept | Recall |
|---|---|---|---|---|
| one | same name | 100 | 100 | 100.00% |
| one | width/case: full-width Latin | 100 | 100 | 100.00% |
| one | width/case: lower case | 100 | 100 | 100.00% |
| one | width/case: extra spaces | 100 | 100 | 100.00% |
| one | order: reversed Latin parts | 100 | 92 | 92.00% |
| one | middle: one Latin token missing | 100 | 100 | 100.00% |
| one | married-name prefix, Latin | 100 | 100 | 100.00% |
| one | typo: one Latin letter replaced | 100 | 100 | 100.00% |
| one | typo: one Latin letter dropped | 100 | 100 | 100.00% |
| one | typo: one Latin letter swapped | 100 | 100 | 100.00% |
| one | different-mixed-record | 0 | 0 | — |
| one | different-invented-surname | 0 | 0 | — |
| one | alias only | 57 | 57 | 100.00% |
| one | alias-held-out | 57 | 50 | 87.72% |
| one-no-day | same name | 100 | 100 | 100.00% |
| one-no-day | width/case: full-width Latin | 100 | 100 | 100.00% |
| one-no-day | width/case: lower case | 100 | 100 | 100.00% |
| one-no-day | width/case: extra spaces | 100 | 100 | 100.00% |
| one-no-day | order: reversed Latin parts | 100 | 32 | 32.00% |
| one-no-day | middle: one Latin token missing | 100 | 100 | 100.00% |
| one-no-day | married-name prefix, Latin | 100 | 100 | 100.00% |
| one-no-day | typo: one Latin letter replaced | 100 | 100 | 100.00% |
| one-no-day | typo: one Latin letter dropped | 100 | 100 | 100.00% |
| one-no-day | typo: one Latin letter swapped | 100 | 100 | 100.00% |
| one-no-day | different-mixed-record | 0 | 0 | — |
| one-no-day | different-invented-surname | 0 | 0 | — |
| one-no-day | alias only | 57 | 57 | 100.00% |
| one-no-day | alias-held-out | 57 | 35 | 61.40% |
| two | same name | 100 | 100 | 100.00% |
| two | width/case: full-width Latin | 100 | 100 | 100.00% |
| two | width/case: lower case | 100 | 100 | 100.00% |
| two | width/case: extra spaces | 100 | 100 | 100.00% |
| two | order: reversed Latin parts | 100 | 92 | 92.00% |
| two | middle: one Latin token missing | 100 | 100 | 100.00% |
| two | married-name prefix, Latin | 100 | 100 | 100.00% |
| two | typo: one Latin letter replaced | 100 | 100 | 100.00% |
| two | typo: one Latin letter dropped | 100 | 100 | 100.00% |
| two | typo: one Latin letter swapped | 100 | 100 | 100.00% |
| two | different-mixed-record | 0 | 0 | — |
| two | different-invented-surname | 0 | 0 | — |
| two | alias only | 57 | 57 | 100.00% |
| two | alias-held-out | 57 | 50 | 87.72% |

## Retained pairs scored at the original unrelated or absent name grade

| World | L2 | Pairs | Same | Wrong NO at guarded 0.1 |
|---|---|---|---|---|
| reg | one | 206 | 41 | 0 |
| reg | one-no-day | 53 | 15 | 0 |
| reg | two | 1270 | 41 | 0 |
| small | one | 194 | 42 | 0 |
| small | one-no-day | 55 | 15 | 0 |
| small | two | 1125 | 42 | 0 |
| large | one | 168 | 30 | 0 |
| large | one-no-day | 43 | 15 | 0 |
| large | two | 605 | 30 | 0 |
| fresh | one | 190 | 47 | 0 |
| fresh | one-no-day | 53 | 20 | 0 |
| fresh | two | 1269 | 47 | 0 |
| double | one | 204 | 51 | 0 |
| double | one-no-day | 60 | 24 | 0 |
| double | two | 1198 | 51 | 0 |
| half | one | 205 | 46 | 0 |
| half | one-no-day | 49 | 19 | 0 |
| half | two | 1401 | 46 | 0 |
| shift | one | 221 | 49 | 0 |
| shift | one-no-day | 71 | 20 | 0 |
| shift | two | 1335 | 49 | 0 |
| crowded | one | 107 | 44 | 0 |
| crowded | one-no-day | 70 | 18 | 0 |
| crowded | two | 1352 | 44 | 0 |
| OFAC (designated labels only) | one | 189 | 188 | 14 |
| OFAC (designated labels only) | one-no-day | 113 | 113 | 14 |
| OFAC (designated labels only) | two | 196 | 188 | 14 |

The score inputs remain frozen across arms. The new L2 can recognize a transposition or token edit that had no agreement under the 083 grade. These pairs retain the 083 name evidence when scored. All individual-kind outcomes and denominators for all twelve policies are in fourth.json.

## Run identity

| World | Seed | Cases | List size | SHA-256 |
|---|---|---|---|---|
| reg | 20261202 | 10000 | 60026 | f0bfad9055339fac5f529391deb590accbf1653f51f369ceb4fe8d458e9dfbd6 |
| small | 20261202 | 10000 | 17526 | 6765d8084ad44a40ef71b99fd86f4b80d40ab898a6af398161cc7465109b83e6 |
| large | 20261202 | 10000 | 510026 | 1bad2fdf489e2a91e886bb8b8778e57428679a827405d7f0690f16279e9abf24 |
| fresh | 27 | 10000 | 60026 | 6506dfa8379412e1bf8aa2982223017b55653910a6fcb2392361be07551a5e5d |
| double | 27 | 10000 | 60026 | b88b0b61f7a78e29f60323ff6b3444760cb64a6b0b14b859a188baa6d80ff65e |
| half | 27 | 10000 | 60026 | 908117e715d74990c177c85755d4477491a6efdbb93db5ad67449b722d810f9a |
| shift | 27 | 10000 | 60026 | 21b0907600821aa941dae28e3b20a126c26656f690006ef96b8a071e58538da2 |
| crowded | 20261202 | 10000 | 50000 | f88ac49c56595da38599dee085ba1b3c4fcae92c7ac251c98ddb323f99b46df0 |
| OFAC (designated labels only) | 20261202 | 1314 | 7573 | a9fe4009bed01684a30d8580c47269a6b4bce819a3c3b66346b9ac9159a9ea26 |

Regression and its repeat were byte-identical. Timing is stored separately and depends on CPU contention. [Reproduction and policy definitions](README.md#fourth-funnel-experiment).
