# First synthetic Fellegi–Sunter parameter set

Training retained 7 of 46 levels. Both decision thresholds are disabled because too few pairs reached the product guards to establish the required error bounds. At 5% target hit share, both the baseline and trained set left 7,434 of 9,246 Cases in REVIEW.

Reproduce the set with the [training command](README.md#train-a-fellegisunter-parameter-set) at commit `89980d8`, which released it; the SHA-256 of the generated `fs-synthetic-1.json` there is `8a7040df721b5c1bea12fbea1f29a5317f4177147f65230728f1ffcf1b66c322`. This set is kept as a historical record and is not regenerated: since the parameter set gained its policy fields (handoff 111) the command writes them too, so a run on later code gives other bytes. The packaged file differs from it by one line, `nameFrequencyAsU`, a setting the parameter set no longer has, and by the name of the level `IDENTITY_DOCUMENT:DIFFERENT`, then `DOCUMENT:DIFFERENT`; its SHA-256 is `9205d175d404f0a7c9aa6c2d771c34ac878b9497880e45fdc09b0b6c0e396650`. `selfcheck` still verifies the packaged file's hash and replays a sample through the current product.

## Synthetic population and intake

- Each seed requests 5,000 customer Cases and 12,000 background Profiles.
- The corrected world allocates 95% ordinary Cases and 5% edge Cases, including twins, namesakes with the same birth date, merged records, reissued documents and calendar ambiguities. Bank and list field availability also applies to edge Cases.
- The generator draws synthetic names from the population tables. Name attachment treats a customer’s own Profile and a stranger’s Profile alike. Detailed field, name and birth-date distributions are in [world-table.json](world-table.json) and [case-parameters.json](case-parameters.json).
- List allocation weights are 12% Sanction, 20% PEP, 13% RCA, 36% News and 19% Court.
- Synthetic source fixtures draw 70% HIT, 20% NOT_HIT and 10% UNKNOWN scenarios. Constructed source truth is HIT for PEP, News and Court, HIT or UNKNOWN for Sanction, and the scenario value for RCA. Product source readings can differ from constructed truth.
- A PEP HIT scenario requests a current role and a NOT_HIT scenario requests a former role. Dates require an available birth date and an adult lifetime. UNKNOWN scenarios clear the role.
- List narrative presence probabilities are 70% Sanction, 65% PEP, 63% RCA, 97% News and 99% Court. News and Court carry an attachment even when the narrative is missing and receive a scenario sentence. Other lists can carry the narrative in Profile notes.
- The trainer adds no dedicated stated-gender, stated-age or English birth-date text (0% extra injection for each). Only fields and text read by the product can supply terms.
- Training seeds 101, 102, 103 contribute 14,375 nonempty single-list Cases. Fitting uses all known-identity person pairs in those intakes, including same persons without a source HIT.
- Each nonempty customer contributes all candidates from one randomly chosen represented list. For the bank comparison, a positive Case has a same person with source HIT. A negative Case has only known strangers and at least one near or exact name.
- Calibration seeds 201, 202, 203 and test seeds 301, 302, 303 are disjoint. The independent test pool has 13,271 eligible Cases. Each list has a fixed sample size across target hit shares, with no repeated customer within a mix. The three mixes can reuse customers.

The bank-negative definition excluded 333 known same-person pairs in calibration and 424 in the test set. Neither cohort lost any all-stranger Cases for lack of an eligible near-name stranger.

| Cohort | Seed | Attached | Eligible | Unknown identity excluded | Outside bank negative definition |
|---|---:|---:|---:|---:|---:|
| Calibration | 201 | 4793 | 4447 | 229 | 117 |
| Calibration | 202 | 4785 | 4459 | 220 | 106 |
| Calibration | 203 | 4791 | 4445 | 236 | 110 |
| Test | 301 | 4802 | 4435 | 226 | 141 |
| Test | 302 | 4799 | 4419 | 240 | 140 |
| Test | 303 | 4796 | 4417 | 236 | 143 |

## Threshold evidence

False NO_MATCH exposure starts with same-person pairs with at least 2 terms at or below −1 bit. False MATCH exposure starts with strangers with a discriminating HIGH agreement. Guard exposure counts pairs the product could conclude on that side at an extreme cutoff. The Case-level check counts each Case with at least one exposed pair once. Its error numerator counts Cases containing a wrong FS identity conclusion.

| Cohort | Risk | Feature-exposed pairs | Guard-exposed pairs | Wrong pairs | Pair upper 95% | Guard-exposed Cases | Cases with error | Case upper 95% | Limit |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Calibration | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | 0 | undefined | 0.5% |
| Calibration | NO_MATCH, other | 0 | 0 | 0 | undefined | 0 | 0 | undefined | 1% |
| Calibration | MATCH | 6 | 1 | 0 | 95.000% | 1 | 0 | 95.000% | 1% |
| Test | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | 0 | undefined | 0.5% |
| Test | NO_MATCH, other | 0 | 0 | 0 | undefined | 0 | 0 | undefined | 1% |
| Test | MATCH | 9 | 4 | 0 | 52.713% | 4 | 0 | 52.713% | 1% |

With zero errors, the exact one-sided 95% bound requires 598 guard-exposed observations at 0.5% and 299 at 1%. Both pair and Case bounds must pass. At a disabled cutoff, zero errors only describes what that denominator could establish.

| Side | Pre-margin cut | Calibration cut after one-bit margin | Final cut |
|---|---:|---:|---:|
| NO_MATCH | — | — | — |
| MATCH | — | — | — |

Neither Sanction nor other lists exposed a same person to the NO_MATCH guard on either cohort, so the lower cutoff has no measurable error bound. For MATCH, one calibration stranger and four test strangers reached the guard. The resulting upper bounds of 95.000% and 52.713% both exceed the 1% limit. Both cutoffs stay disabled.

## Held-out Case results

| Target hit share | Truth HIT / Cases | Parameter set | REVIEW | New NO HIT | New HIT | Wrong NO HIT, Sanction | Wrong NO HIT, other | Wrong HIT |
|---:|---:|---|---:|---:|---:|---:|---:|---:|
| 1% | 93 / 9,246 | Product baseline | 7,378 | 0 | 0 | 0 | 0 | 0 |
| 1% | 93 / 9,246 | Trained | 7,378 | 0 | 0 | 0 | 0 | 0 |
| 5% | 464 / 9,246 | Product baseline | 7,434 | 0 | 0 | 0 | 2 | 0 |
| 5% | 464 / 9,246 | Trained | 7,434 | 0 | 0 | 0 | 2 | 0 |
| 20% | 1,849 / 9,246 | Product baseline | 7,686 | 0 | 0 | 0 | 3 | 0 |
| 20% | 1,849 / 9,246 | Trained | 7,686 | 0 | 0 | 0 | 3 | 0 |

The fitted birth-date u is the observed per-pair rate across all comparable Profiles, including those with several dates. The product then applies its date-count multiplier. This can lower a weight relative to fitting only single-date Profiles. The effective weight ranges below include that adjustment.

## Level estimates

Counts are observations / comparable pairs for each truth class. Smoothed m and u add 0.5 to each possible level and the residual comparison outcome. A dash denotes an empty denominator. Retention requires at least 5 observations on each side and a weight with the expected direction. Restatements of a structured fact do not count as independent observations. The reference weight is log₂(m/u) for retained levels and zero for withheld levels.

| Level | Same | Different | m | u | Reference bits | Result |
|---|---:|---:|---:|---:|---:|---|
| `ADDRESS:SUPPORT_HIGH` | 0/1022 | 0/1813 | 0.000488043 | 0.000275406 | 0 | below minimum |
| `ADDRESS:SUPPORT_LOW` | 0/1022 | 0/1813 | 0.000488043 | 0.000275406 | 0 | below minimum |
| `ADDRESS:SUPPORT_MEDIUM` | 0/1022 | 0/1813 | 0.000488043 | 0.000275406 | 0 | below minimum |
| `ADDRESS:SUPPORT_UNIQUE` | 0/1022 | 0/1813 | 0.000488043 | 0.000275406 | 0 | below minimum |
| `COMPANY_ASSOCIATION:SUPPORT_HIGH` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `COMPANY_ASSOCIATION:SUPPORT_LOW` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `COMPANY_ASSOCIATION:SUPPORT_MEDIUM` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `COMPANY_ASSOCIATION:SUPPORT_UNIQUE` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `DATE_OF_BIRTH:DAY` | 776/2377 | 8/2346 | 0.326329 | 0.00361933 | 6.49446 | weighted |
| `DATE_OF_BIRTH:MONTH` | 263/2377 | 3/2346 | 0.110738 | 0.00149031 | 0 | below minimum |
| `DATE_OF_BIRTH:WITHIN_TOLERANCE` | 269/2377 | 476/2346 | 0.113259 | 0.202895 | 0 | opposite sign |
| `DATE_OF_BIRTH:YEAR` | 983/2377 | 50/2346 | 0.413322 | 0.0215031 | 4.26465 | weighted |
| `IDENTITY_DOCUMENT:AGREES` | 158/328 | 0/230 | 0.481032 | 0.00215983 | 0 | below minimum |
| `IDENTITY_DOCUMENT:DIFFERENT` | 170/328 | 230/230 | 0.517451 | 0.99568 | -0.944261 | weighted |
| `EMPLOYMENT:SUPPORT_HIGH` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `EMPLOYMENT:SUPPORT_LOW` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `EMPLOYMENT:SUPPORT_MEDIUM` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `EMPLOYMENT:SUPPORT_UNIQUE` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `ENTITY_IDENTIFIER:SUPPORT_HIGH` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `ENTITY_IDENTIFIER:SUPPORT_LOW` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `ENTITY_IDENTIFIER:SUPPORT_MEDIUM` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `ENTITY_IDENTIFIER:SUPPORT_UNIQUE` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `GENDER:DIFFERENT` | 10/2414 | 647/4743 | 0.00434693 | 0.136474 | -4.97248 | weighted |
| `GENDER:EXACT` | 2404/2414 | 4096/4743 | 0.995446 | 0.863421 | 0.205279 | weighted |
| `NAME:EXACT` | 3595/4583 | 3272/11660 | 0.784017 | 0.280588 | 1.48243 | weighted |
| `NAME:NATIVE_CONFLICT` | 0/4583 | 255/11660 | 0.000109027 | 0.0219069 | 0 | below minimum |
| `NAME:PARTIAL_FAR` | 0/4583 | 107/11660 | 0.000109027 | 0.00921718 | 0 | below minimum |
| `NAME:PARTIAL_NEAR` | 619/4583 | 8023/11660 | 0.135085 | 0.687945 | -2.34842 | weighted |
| `NAME:PARTIAL_READING` | 369/4583 | 3/11660 | 0.0805713 | 0.000300094 | 0 | below minimum |
| `NATIONALITY:DIFFERENT` | 89/1724 | 12/3233 | 0.051869 | 0.00386458 | 0 | opposite sign |
| `NATIONALITY:EXACT` | 1635/1724 | 3221/3233 | 0.947841 | 0.995981 | 0 | opposite sign |
| `OTHER_IDENTIFIER:SUPPORT_HIGH` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `OTHER_IDENTIFIER:SUPPORT_LOW` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `OTHER_IDENTIFIER:SUPPORT_MEDIUM` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `OTHER_IDENTIFIER:SUPPORT_UNIQUE` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `RELATIONSHIP:SUPPORT_HIGH` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `RELATIONSHIP:SUPPORT_LOW` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `RELATIONSHIP:SUPPORT_MEDIUM` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `RELATIONSHIP:SUPPORT_UNIQUE` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `STATED_AGE:AGREES` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `STATED_AGE:DIFFERENT` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `STATED_BIRTH_DATE:AGREES` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `STATED_BIRTH_DATE:DIFFERENT` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `STATED_GENDER:AGREES` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `STATED_GENDER:DIFFERENT` | 0/0 | 0/0 | — | — | 0 | below minimum |
| `TEMPORAL_ROLE:AGE_IMPLAUSIBLE` | 0/3114 | 0/8363 | 0.000160514 | 5.978e-05 | 0 | below minimum |

## Effective product weights

The product substitutes population name frequency for u on an exact name when available and adjusts u for multiple comparable birth dates. These are the observed per-pair weights in bits. The training check also records any candidate level subsequently withheld for a reversed sign.

| Level | Training pairs | Training min to max | Training opposite sign | Test pairs | Test min to max | Test opposite sign |
|---|---:|---:|---:|---:|---:|---:|
| `DATE_OF_BIRTH:DAY` | 784 | 5.49446 to 6.49446 | 0 | 634 | 5.49446 to 6.49446 | 0 |
| `DATE_OF_BIRTH:YEAR` | 1033 | 3.26465 to 4.26465 | 0 | 963 | 3.26465 to 4.26465 | 0 |
| `IDENTITY_DOCUMENT:DIFFERENT` | 400 | -0.944261 to -0.944261 | 0 | 364 | -0.944261 to -0.944261 | 0 |
| `GENDER:DIFFERENT` | 657 | -4.97248 to -4.97248 | 0 | 665 | -4.97248 to -4.97248 | 0 |
| `GENDER:EXACT` | 6500 | 0.205279 to 0.205279 | 0 | 6111 | 0.205279 to 0.205279 | 0 |
| `NAME:EXACT` | 6867 | 1.48243 to 20.3832 | 0 | 6552 | 1.48243 to 20.3832 | 0 |
| `NAME:PARTIAL_NEAR` | 8642 | -2.34842 to -2.34842 | 0 | 8322 | -2.34842 to -2.34842 | 0 |
