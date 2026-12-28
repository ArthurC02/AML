# Second synthetic Fellegi–Sunter parameter set

The second set is trained on a world that also carries the text the product reads beside the fields: a gender, an age or a birth date stated beside the name in attached news, a birth year and a dated act in English Profile notes. Training retained 12 of 46 levels, five more than [the first set](FS-SYNTHETIC-1.md): five stated levels (`STATED_AGE:AGREES`, `STATED_AGE:DIFFERENT`, `STATED_BIRTH_DATE:DIFFERENT`, `STATED_GENDER:AGREES`, `STATED_GENDER:DIFFERENT`). Both decision thresholds stay disabled at every error setting. At the high setting, 5 same persons per cohort reached the `NO_MATCH` guard on other lists and none on Sanction, against the 299 and 598 the bounds need. 1 stranger on calibration and 4 on test reached the `MATCH` guard, against 299. The trained set therefore contributes no weight-based decisions on either world.

The [text-world command](README.md#the-text-world) trains all three error settings and writes the high setting's parameter set. The SHA-256 of `fs-synthetic-2.json` is `789f619b48a471914406f7a6e8a6d05ba62cf08046b5497290246012d6270129` (`56861a0aebec284801e24170e9f07ecdbd45882600e94018548c7c6df7cd79ae` as released, before the settings nobody changed left the parameter set on 2026-12-28 and the group `DOCUMENT` became `IDENTITY_DOCUMENT` on 2026-12-29; the numbers are the same).

## The text world

The population, seeds, intake and bank Case definitions are the first set's (5,000 Cases and 12,000 background Profiles per seed; training 101–103, calibration 201–203, test 301–303). [fs-text-world.json](fs-text-world.json) adds text to every Profile, case and background alike, before any customer is compared. Each value is written for the Profile's own person, its latent birth date and gender, which are kept when the list drops the field. For a Profile of the same person as a bank customer, that latent person is the customer: the text agrees with the customer's own data unless an error applies, as it would in the world. This is the model, not a leak of the answer: the writer reads only the Profile's own latent person, never which customer the Profile will be compared with or whether the pair is a match, and strangers' Profiles are written the same way.

| Kind | Where | Presence by list | Wording |
|---|---|---|---|
| `newsGender` | attached item | News 30%, Court 60% | `<name>（男，…）。` |
| `newsAge` | attached item | News 35%, Court 5% | `<name>（…，45歲）。` at the item's date |
| `newsBirthDate` | attached item | News 5%, Court 60% | `<name>（…，民國69年5月20日生）。` |
| `notesBirthYear` | English notes | Sanction 10%, PEP 5%, RCA 5% | `<Latin name> was born in 1980.` |
| `notesEvent` | English notes | Sanction 30%, PEP 5%, RCA 5% | `<Latin name> was fined in 2004.` (a year of the person's adult life) |

In this world only News and Court Profiles have an attached item, and only Sanction, PEP and RCA Profiles have notes. News text goes only into a Profile's first attached item, and only when that item's date has day precision (an age is computed at it). One item states an age or a birth date, never both. A same person whose latent gender is unknown gets no gender text. Notes sentences are written only where the Profile has notes and a Latin name form (the notes reader needs one). The reason for each rate is in the settings file.

Three error kinds apply independently to each generated item or notes sentence, same persons and strangers alike, at the setting's rate: a wrong gender word; an item or notes sentence about another person of the same name (that person's birth date drawn uniformly over the world's birth-year range, its gender female at the world's female share); a one-digit slip in the stated year (±1 or ±10, an age shifted the same way). The settings are low 0.5%, middle 2% and high 5%: not measured rates, but three settings an order of magnitude apart (handoff 110's example values) so that the report shows how the thresholds move with the assumption. The delivered set is the high setting's, the cautious one: the more often a same person's text differs, the less a difference counts against a pair. All three draw the same presence and error numbers, so they differ only in which draws fall under the rate. One assumption of the underlying world bears on the gender levels: the stranger who shares the customer's national ID number (`duplicate-national-id`) is generated with the customer's gender, so the gender never tells them apart.

Each generated sentence is tested on a probe pair. The probe removes the Profile’s structured gender, birth dates, roles and documents. For news text the customer agrees with the written value. For a notes event the customer was born after the event. These probes count a read when the corresponding level appears in `MatchWeight.Terms` (`STATED_GENDER:AGREES`, `STATED_AGE:AGREES`, `STATED_BIRTH_DATE:AGREES` or `TEMPORAL_ROLE:AGE_IMPLAUSIBLE`). For a notes birth year the customer was born five years later. The probe counts the read when the pair’s reason codes include `NOTES_BIRTH_DATE_CONFLICT`, the review note on its birth-date evidence. The counts below cover all nine seeds at the high error setting.

| Kind | Generated | Misattributed | Wrong gender word | Wrong year | Read back | Read rate | Not written, no Latin name |
|---|---:|---:|---:|---:|---:|---:|---:|
| `newsGender` | 33,590 | 1,823 | 1,697 | — | 33,539 | 99.85% | — |
| `newsAge` | 20,844 | 1,060 | — | 1,036 | 20,817 | 99.87% | — |
| `newsBirthDate` | 20,211 | 1,028 | — | 996 | 20,166 | 99.78% | — |
| `notesBirthYear` | 1,580 | 83 | — | 79 | 1,492 | 94.43% | 1,243 |
| `notesEvent` | 3,210 | 159 | — | 141 | 3,192 | 99.44% | 2,189 |

61,491 of 157,579 generated Profiles carry added text. On the test seeds, adding the text changed the source reading of none of 27,215 compared pairs.

The product's own rules decide what can reach the weight. A stated value beside a structured value of the same fact restates it and gives no term. A far stated birth date or age with no Profile birth date is the gate's `STATED_DOB_CONFLICT`. A far notes birth year adds the review note `NOTES_BIRTH_DATE_CONFLICT` to the birth-date evidence and blocks a direct document match. The notes year contributes no weight term and cannot clear the pair on its own. A structured gender or birth-date conflict is a gate rule. So a same person can reach the `NO_MATCH` guard only with two informative negative terms that no gate rule closes first and no support of at least MEDIUM strength.

## Threshold evidence per error setting

False `NO_MATCH` exposure starts with same-person pairs with at least 2 terms at or below −1 bit. False `MATCH` exposure starts with strangers with a discriminating HIGH agreement. Guard exposure counts the pairs the product could conclude on that side at an extreme cutoff. With zero errors, the exact one-sided 95% bound needs 598 guard-exposed observations at 0.5% (Sanction clearance) and 299 at 1% (other clearance, false identification).

| Setting | Cohort | Risk | Feature-exposed pairs | Guard-exposed pairs | Wrong pairs | Pair upper 95% | Guard-exposed Cases | Case upper 95% |
|---|---|---|---:|---:|---:|---:|---:|---:|
| low | Calibration | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | undefined |
| low | Calibration | NO_MATCH, other | 0 | 0 | 0 | undefined | 0 | undefined |
| low | Calibration | MATCH | 6 | 1 | 0 | 95.000% | 1 | 95.000% |
| low | Test | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | undefined |
| low | Test | NO_MATCH, other | 0 | 0 | 0 | undefined | 0 | undefined |
| low | Test | MATCH | 9 | 4 | 0 | 52.713% | 4 | 52.713% |
| middle | Calibration | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | undefined |
| middle | Calibration | NO_MATCH, other | 4 | 1 | 0 | 95.000% | 1 | 95.000% |
| middle | Calibration | MATCH | 6 | 1 | 0 | 95.000% | 1 | 95.000% |
| middle | Test | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | undefined |
| middle | Test | NO_MATCH, other | 4 | 1 | 0 | 95.000% | 1 | 95.000% |
| middle | Test | MATCH | 9 | 4 | 0 | 52.713% | 4 | 52.713% |
| high | Calibration | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | undefined |
| high | Calibration | NO_MATCH, other | 22 | 5 | 0 | 45.072% | 5 | 45.072% |
| high | Calibration | MATCH | 6 | 1 | 0 | 95.000% | 1 | 95.000% |
| high | Test | NO_MATCH, Sanction | 0 | 0 | 0 | undefined | 0 | undefined |
| high | Test | NO_MATCH, other | 18 | 5 | 0 | 45.072% | 5 | 45.072% |
| high | Test | MATCH | 9 | 4 | 0 | 52.713% | 4 | 52.713% |

| Setting | Error rate | Levels weighted | Pre-margin cut, NO_MATCH / MATCH | Calibration cut after margin | Final cut |
|---|---:|---:|---|---|---|
| low | 0.5% | 9 of 46 | — / — | — / — | — / — |
| middle | 2% | 12 of 46 | — / — | — / — | — / — |
| high (delivered) | 5% | 12 of 46 | — / — | — / — | — / — |

The cuts do not move with the error assumption, because no setting supplies the exposure to bound one. Same-person exposure grows with the error rate (0 at low, 1 News pair at middle, and 4 Court pairs plus 1 News pair at high in each cohort). Every exposed same person combines a typed-near name with a stated difference:

| Setting | Cohort | Same persons at the NO_MATCH guard (negative terms) | Strangers at the MATCH guard (HIGH support / world kind) |
|---|---|---|---|
| middle | Calibration | other: `NAME:PARTIAL_NEAR` + `STATED_BIRTH_DATE:DIFFERENT` 1 | `DATE_OF_BIRTH` / competing-profiles 1 |
| middle | Test | other: `NAME:PARTIAL_NEAR` + `STATED_AGE:DIFFERENT` 1 | `DATE_OF_BIRTH` / namesakes-same-birthday 2, competing-profiles 1, same-name-stranger 1 |
| high | Calibration | other: `NAME:PARTIAL_NEAR` + `STATED_BIRTH_DATE:DIFFERENT` 3, + `STATED_GENDER:DIFFERENT` 2 | `DATE_OF_BIRTH` / competing-profiles 1 |
| high | Test | other: `NAME:PARTIAL_NEAR` + `STATED_GENDER:DIFFERENT` 3, + `STATED_AGE:DIFFERENT` 1, + `STATED_BIRTH_DATE:DIFFERENT` 1 | `DATE_OF_BIRTH` / namesakes-same-birthday 2, competing-profiles 1, same-name-stranger 1 |

At the low setting no same person is exposed. Its strangers are the middle setting's: the text adds no HIGH support, so it cannot add exposure on the `MATCH` side. At the high rate, the other-list exposure of 5 pairs per 13,000 Cases means about 60 times as many Cases (about 0.8 million per cohort) would give the 299 the bound needs. That is far beyond the run time this tool keeps. Sanction exposure stays at zero: Sanction Profiles carry no attached item in this world, and the notes kinds supply no weight term (a notes birth year never does, and the notes event's level `TEMPORAL_ROLE:AGE_IMPLAUSIBLE` was seen 0 times among same persons, so it is below minimum). Raising a rate to reach the exposure would not be honest, so both thresholds stay unset.

## Held-out Case results

The tables compare `fs-synthetic-2` with the threshold-free default in use when the experiment ran. The current product default, `fs-synthetic-2-t1`, uses the same level table with a guarded MATCH threshold of 23.61. Its NO_MATCH threshold is disabled.

### Text world (high setting), test seeds

| Target hit share | Truth HIT / Cases | Parameter set | REVIEW | New NO HIT | New HIT | Wrong NO HIT, Sanction | Wrong NO HIT, other | Wrong HIT |
|---:|---:|---|---:|---:|---:|---:|---:|---:|
| 1% | 93 / 9,246 | Default at training | 5,500 | — | — | 0 | 1 | 0 |
| 1% | 93 / 9,246 | fs-synthetic-2 | 5,500 | 0 | 0 | 0 | 1 | 0 |
| 5% | 464 / 9,246 | Default at training | 5,639 | — | — | 0 | 6 | 0 |
| 5% | 464 / 9,246 | fs-synthetic-2 | 5,639 | 0 | 0 | 0 | 6 | 0 |
| 20% | 1,849 / 9,246 | Default at training | 6,141 | — | — | 0 | 18 | 0 |
| 20% | 1,849 / 9,246 | fs-synthetic-2 | 6,141 | 0 | 0 | 0 | 18 | 0 |

### 109 world (no added text), the same test seeds

| Target hit share | Truth HIT / Cases | Parameter set | REVIEW | New NO HIT | New HIT | Wrong NO HIT, Sanction | Wrong NO HIT, other | Wrong HIT |
|---:|---:|---|---:|---:|---:|---:|---:|---:|
| 1% | 93 / 9,246 | Default at training | 7,378 | — | — | 0 | 0 | 0 |
| 1% | 93 / 9,246 | fs-synthetic-2 | 7,378 | 0 | 0 | 0 | 0 | 0 |
| 5% | 464 / 9,246 | Default at training | 7,434 | — | — | 0 | 2 | 0 |
| 5% | 464 / 9,246 | fs-synthetic-2 | 7,434 | 0 | 0 | 0 | 2 | 0 |
| 20% | 1,849 / 9,246 | Default at training | 7,686 | — | — | 0 | 3 | 0 |
| 20% | 1,849 / 9,246 | fs-synthetic-2 | 7,686 | 0 | 0 | 0 | 3 | 0 |

The wrong answers are the same for both sets. Each is listed by list, the rule that decided the same person, and the world kind:

| World | Share | Wrong NO HIT cases |
|---|---:|---|
| Text | 1% | Court `STATED_DOB_CONFLICT` shape-typo 1 |
| Text | 5% | News `STATED_DOB_CONFLICT` same-record 2; Court `STATED_DOB_CONFLICT` dual-nationality 1, shape-typo 1; Court `DOB_CONFLICT` invalid-leap-date 1; PEP `GENDER_CONFLICT` gender-amended 1 |
| Text | 20% | Court `STATED_DOB_CONFLICT` 8 (renewed-document 2, deliberate-evader, dual-nationality, gender-missing, romanisation, same-record, shape-typo); News `STATED_DOB_CONFLICT` 7 (same-record 2, address-move, homophone, legal-name-change, renewed-document, romanisation); Court `DOB_CONFLICT` invalid-leap-date 1; PEP `GENDER_CONFLICT` gender-amended 1; RCA `FULL_DOB_CONFLICT` roc-conversion 1 |
| 109 | 5% | Court `DOB_CONFLICT` invalid-leap-date 1; PEP `GENDER_CONFLICT` gender-amended 1 |
| 109 | 20% | the 5% two and RCA `FULL_DOB_CONFLICT` roc-conversion 1 |

At the 5% error rate, the text let the default at training decide 1,795 more Cases at the 5% share, all but 4 of them correctly. Which rule decided the correct ones is not counted here. The gate rule `STATED_DOB_CONFLICT` also clears same persons whose item is misattributed or whose year slipped by ten: 4 wrong NO HIT at the 5% share and 15 at 20%, all on News and Court. These errors come from the product's validated gate rule and the assumed error rate, not from the weight.

## Level estimates

Counts are observations / comparable pairs for each truth class, on the high setting's training seeds. The smoothing, retention rules and effective-weight check are the [first set's](FS-SYNTHETIC-1.md#level-estimates). Levels with no observation on either side (company association, employment, entity identifier, other identifier, relationship) and the four address levels (0 / 1,022 and 0 / 1,813) are below minimum and omitted.

| Level | Same | Different | m | u | Reference bits | Result |
|---|---:|---:|---:|---:|---:|---|
| `DATE_OF_BIRTH:DAY` | 776/2377 | 8/2346 | 0.326329 | 0.00361933 | 6.49446 | weighted |
| `DATE_OF_BIRTH:MONTH` | 263/2377 | 3/2346 | 0.110738 | 0.00149031 | 0 | below minimum |
| `DATE_OF_BIRTH:WITHIN_TOLERANCE` | 269/2377 | 476/2346 | 0.113259 | 0.202895 | 0 | opposite sign |
| `DATE_OF_BIRTH:YEAR` | 983/2377 | 50/2346 | 0.413322 | 0.0215031 | 4.26465 | weighted |
| `IDENTITY_DOCUMENT:AGREES` | 158/328 | 0/230 | 0.481032 | 0.00215983 | 0 | below minimum |
| `IDENTITY_DOCUMENT:DIFFERENT` | 170/328 | 230/230 | 0.517451 | 0.99568 | -0.944261 | weighted |
| `GENDER:DIFFERENT` | 10/2414 | 647/4743 | 0.00434693 | 0.136474 | -4.97248 | weighted |
| `GENDER:EXACT` | 2404/2414 | 4096/4743 | 0.995446 | 0.863421 | 0.205279 | weighted |
| `NAME:EXACT` | 3595/4583 | 3272/11660 | 0.784017 | 0.280588 | 1.48243 | weighted |
| `NAME:NATIVE_CONFLICT` | 0/4583 | 255/11660 | 0.000109027 | 0.0219069 | 0 | below minimum |
| `NAME:PARTIAL_FAR` | 0/4583 | 107/11660 | 0.000109027 | 0.00921718 | 0 | below minimum |
| `NAME:PARTIAL_NEAR` | 619/4583 | 8023/11660 | 0.135085 | 0.687945 | -2.34842 | weighted |
| `NAME:PARTIAL_READING` | 369/4583 | 3/11660 | 0.0805713 | 0.000300094 | 0 | below minimum |
| `NATIONALITY:DIFFERENT` | 89/1724 | 12/3233 | 0.051869 | 0.00386458 | 0 | opposite sign |
| `NATIONALITY:EXACT` | 1635/1724 | 3221/3233 | 0.947841 | 0.995981 | 0 | opposite sign |
| `STATED_AGE:AGREES` | 312/335 | 134/1701 | 0.928678 | 0.0790015 | 3.55523 | weighted |
| `STATED_AGE:DIFFERENT` | 23/335 | 1567/1701 | 0.0698366 | 0.920705 | -3.72068 | weighted |
| `STATED_BIRTH_DATE:AGREES` | 308/343 | 3/1516 | 0.895501 | 0.00230643 | 0 | below minimum |
| `STATED_BIRTH_DATE:DIFFERENT` | 35/343 | 1513/1516 | 0.103048 | 0.997364 | -3.27481 | weighted |
| `STATED_GENDER:AGREES` | 436/475 | 859/1453 | 0.916055 | 0.590925 | 0.632459 | weighted |
| `STATED_GENDER:DIFFERENT` | 39/475 | 594/1453 | 0.0828961 | 0.408732 | -2.30178 | weighted |
| `TEMPORAL_ROLE:AGE_IMPLAUSIBLE` | 0/3114 | 7/8370 | 0.000160514 | 0.00089595 | 0 | below minimum |

The structured levels are the first set's to the digit: the added text changes no structured comparison. Most stated `DIFFERENT` observations among strangers come from pairs that a gate rule closes (the weight is recorded whatever decided the pair). The same-person `DIFFERENT` rates (about 7–10%) follow from the 5% error rates: a misattributed item differs in most values, and a ±10 slip always does.

`NAME:PARTIAL_FAR` is below minimum because no same person had a far name (0 of 4,583), not because a far name says little: it was seen among strangers only. Left at 0 it would count less against a pair than a one-letter difference (`NAME:PARTIAL_NEAR`, −2.35). The product therefore gives a far name the near name's term where the set has none for it and the near name weighs against (the term names `NAME:PARTIAL_NEAR` as `parametersFrom`), so a farther name is never weaker evidence against than a nearer one ([calibration weight](../../docs/feature/identity-adjudication.md#calibration-weight)).

## Effective product weights

| Level | Training pairs | Training min to max | Test pairs | Test min to max | Opposite sign (training, test) |
|---|---:|---:|---:|---:|---|
| `DATE_OF_BIRTH:DAY` | 784 | 5.49446 to 6.49446 | 634 | 5.49446 to 6.49446 | 0, 0 |
| `DATE_OF_BIRTH:YEAR` | 1033 | 3.26465 to 4.26465 | 963 | 3.26465 to 4.26465 | 0, 0 |
| `IDENTITY_DOCUMENT:DIFFERENT` | 400 | -0.944261 | 364 | -0.944261 | 0, 0 |
| `GENDER:DIFFERENT` | 657 | -4.97248 | 665 | -4.97248 | 0, 0 |
| `GENDER:EXACT` | 6500 | 0.205279 | 6111 | 0.205279 | 0, 0 |
| `NAME:EXACT` | 6867 | 1.48243 to 20.3832 | 6552 | 1.48243 to 20.3832 | 0, 0 |
| `NAME:PARTIAL_NEAR` | 8642 | -2.34842 | 8322 | -2.34842 | 0, 0 |
| `STATED_AGE:AGREES` | 446 | 3.55523 | 463 | 3.55523 | 0, 0 |
| `STATED_AGE:DIFFERENT` | 1590 | -3.72068 | 1533 | -3.72068 | 0, 0 |
| `STATED_BIRTH_DATE:DIFFERENT` | 1548 | -3.27481 | 1576 | -3.27481 | 0, 0 |
| `STATED_GENDER:AGREES` | 1295 | 0.632459 | 1322 | 0.632459 | 0, 0 |
| `STATED_GENDER:DIFFERENT` | 633 | -2.30178 | 668 | -2.30178 | 0, 0 |
