# Score items for NO_MATCH

|Item|Applied points|What the comparison means|Cases helped at this band|Wrong answers among them|Cases in allowed combinations|
|---|---|---|---|---|---|
|birth=partial-gap-1|-10|The stated partial birth dates are one year apart.|7|0|0|
|birth=partial-gap-2|-10|The stated partial birth dates are two years apart.|11|0|0|
|gender=different|-20|The two structured gender fields differ.|0|0|0|
|country=different|0|The listed place differs from both stated nationality and residence.|0|0|0|
|document=different|-40|Comparable documents of the same type and issuing country have different numbers.|80|5|0|
|address=conflict|-5|The comparable address fields disagree.|22|0|0|
|work=title-conflict|-5|The comparable work fields disagree.|19|0|0|
|role-age=different|-35|The customer would have been under 18 in the stated office year.|31|1|0|
|title-gender=different|-10|The honorific conflicts with customer gender and structured Profile gender is absent.|23|0|0|
|name=OneError|-10|Names differ by one edit.|94|1|0|
|name=SameReading|0|Different name spellings have the same reading.|0|0|0|
|name=NativeConflict|-15|Native-script names conflict under agreeing romanisation.|13|0|0|

The table covers the held-out regression cohort at 5% prevalence. A Case appears under every negative item that contributed to clearing its last open candidates. Columns overlap. The final column counts Cases admitted by the regression confidence rule. A missing field contributes zero. Both the scale-derived weight and the applied weight of every measured item are listed below.

## Selection and transfer

The selected band uses −25 for both Sanction and other Cases. It requires at least two independent negative items or one worth −40, and permits support up to LOW. Zero combinations met the confidence requirement. A combination includes the negative levels and offsetting support codes of every open candidate. Admission requires the one-sided 95% error upper bound to be at most 1% for Sanction and 2% for other Cases. Selection uses only the 5% regression cohort. Subsequent cohorts keep that band, guard settings and combination list.

|World|Share|Cases|REVIEW today|REVIEW probability|REVIEW recommended points|Wrong NO HIT today / probability / points|Wrong HIT points|
|---|---|---|---|---|---|---|---|
|reg|5.00%|3267|2432|1780|2432|0 / 0 / 0|0|
|reg|1.00%|3267|2389|1604|2389|0 / 0 / 0|0|
|reg|20.00%|3267|2553|2194|2553|1 / 1 / 1|0|
|fresh|5.00%|3322|2511|1930|2511|0 / 0 / 0|0|
|small|5.00%|3088|2447|1710|2447|0 / 0 / 0|0|
|large|5.00%|3506|2532|2081|2532|0 / 0 / 0|0|
|crowded|5.00%|3214|2481|2117|2481|0 / 0 / 0|0|
|double|5.00%|3461|2600|1906|2600|1 / 1 / 1|0|
|half|5.00%|3181|2364|1790|2364|0 / 0 / 0|0|
|shift|5.00%|3308|2464|1823|2464|0 / 0 / 0|0|
|ofac|5.00%|44|3|3|3|0 / 0 / 0|0|
|tw-cec|5.00%|32|5|5|5|0 / 0 / 0|0|

The archive includes every tested band at 1%, 5% and 20%, separate Sanction and other-list counts and error bounds, list-specific calibration, and the natural official-list intakes.

## Review decisions and confidence

|5% regression arm|Scope|REVIEW|Known NO HIT|Wrong NO HIT|Wrong NO HIT upper 95%|Wrong HIT|
|---|---|---|---|---|---|---|
|today|Sanction|174|172|0|1.73%|0|
|today|Other|2258|660|0|0.45%|0|
|probability|Sanction|99|247|0|1.21%|0|
|probability|Other|1681|1237|0|0.24%|0|
|T-25/two-True/low-True/sanction-False|Sanction|141|205|1|2.29%|0|
|T-25/two-True/low-True/sanction-False|Other|2155|763|4|1.20%|0|
|recommended|Sanction|174|172|0|1.73%|0|
|recommended|Other|2258|660|0|0.45%|0|

No candidate combination met its error ceiling on the 5% regression cohort. The recommended points policy therefore leaves every currently open Case in REVIEW. Under the selected raw band, the following combinations accounted for the most attempted clearances. The complete list, including smaller combinations, is in `combinations.csv`.

|Combination|Right NO HIT|Wrong NO HIT|Upper 95%|
|---|---:|---:|---:|
|Other/document=different+name=OneError|19|0|14.59%|
|Sanction/document=different+name=OneError|18|0|15.33%|
|Other/name=OneError+role-age=different|16|0|17.07%|
|Other/document=different|12|2|38.54%|
|Other/address=conflict+document=different+name=OneError|5|0|45.07%|
|Other/name=OneError+title-gender=different+work=title-conflict|5|0|45.07%|

Without combination-level admission, the selected band would clear 136 additional Cases, including 5 known hits incorrectly cleared. The admission rule withheld all 47 observed combinations.

- Among other-list Cases before combination admission, both methods cleared 79, probability alone cleared 498, and points alone cleared 24. After admission, both cleared 0, probability alone cleared 577, and points alone cleared 0. The confidence rule withheld 103 Cases from the raw point band.
- Among Sanction Cases before combination admission, both methods cleared 21, probability alone cleared 54, and points alone cleared 12. After admission, both cleared 0, probability alone cleared 75, and points alone cleared 0. The confidence rule withheld 33 Cases from the raw point band.

The complete combination ledger lists the observed counts, upper bound and admission decision for every combination at the chosen band. An empty or underpowered combination cannot provide affirmative support. The synthetic cohort supplies the measured error rates.

## Point scale and evidence rates

Full-day birth-date agreement has effective likelihood ratio 227.2, anchoring +25 points. For a supported negative level, multiply the natural log of its ratio by 25 / log(anchor) and round to the nearest five. The document and native-name proposals keep the rule’s existing negative points when their rates support that direction. The product’s proposed support items retain their point offsets.

|Item|Same rate|Stranger rate|Raw LR|Effective LR|Measured points|Applied points|
|---|---|---|---|---|---|---|
|birth=partial-gap-1|0.46%|2.71%|0.169|0.169|-10|-10|
|birth=partial-gap-2|0.20%|2.28%|0.0876|0.0876|-10|-10|
|gender=different|0.32%|21.78%|0.0148|0.0148|-20|-20|
|country=different|0.93%|1.25%|0.74|1|0|0|
|document=different|31.31%|99.95%|0.313|0.313|-5|-40|
|address=conflict|27.97%|99.62%|0.281|0.281|-5|-5|
|work=title-conflict|41.49%|88.06%|0.471|0.471|-5|-5|
|role-age=different|0.01%|21.86%|0.000636|0.000636|-35|-35|
|title-gender=different|3.91%|31.56%|0.124|0.124|-10|-10|
|name=OneError|4.13%|32.31%|0.128|0.128|-10|-10|
|name=SameReading|9.21%|9.87%|0.933|1|0|0|
|name=NativeConflict|0.00%|7.78%|0.000321|0.000321|-35|-15|

## Corrected 091 and calibration

|Comparison at 5%|Cases|REVIEW today|REVIEW probability|Cases cleared|Wrong NO HIT today / probability|
|---|---|---|---|---|---|
|092 archived generator and pooled rates|3267|2428|1747|681|4 / 1|
|095 person-based context and level rates|3267|2432|1780|652|0 / 0|

Using the same calendar-enabled product and frozen models before and after 095, the full 087, 088, 090 and 091 regression bundle reproduced byte for byte in both corrected and legacy-audit worlds. The SHA-256 digests are `0cc084a9f71fddb62b3ee6632311364cba32e26a17278f496c391a5511c38b86` and `17b034492e6089ed4f81efb5997fe0c9c493fd9ce50407593b1ff21b421dde9a`, respectively.

The corrected 1% probability cut cleared 652 additional Cases on this regression cohort. The point-band admission decision uses combination-specific bounds, so the probability count does not authorise any negative point item.

The current product already recognises the eleven-year calendar pattern. The current baseline therefore includes the former calendar arm. Generator, scorer and product changes act together in the before/after comparison.

The lower-tail calibration pools six independent fresh population seeds, 27 through 32. For a nonempty bin, the one-sided exact binomial test uses its mean predicted rate under the null and tests for excess observed matches at 5%. Empty bins supply no test. The archive gives the expected count, observed count, p-value and failure flag for each list and prevalence.

|Share|Population|Eligible labelled pairs|Observed same|Expected same|Failed nonempty bins|
|---|---|---|---|---|---|
|1.00%|overall|5453|1|4.03|0|
|1.00%|Sanction|499|0|0.41|0|
|5.00%|overall|4691|1|9.22|0|
|5.00%|Sanction|438|0|1.08|0|
|20.00%|overall|2997|1|4.14|0|
|20.00%|Sanction|255|0|0.37|0|

0 populated tail-bin tests flagged error in the unsafe direction across all measured cut/list/share combinations. 2 checks had no eligible observation. Related cuts reuse some bins, and a nonsignificant result does not establish an error ceiling for a release item.

## Calendar exposure

|world|known stranger pairs|comparable stranger pairs|pairs with pattern|full-date comparisons|comparisons with pattern|theoretical rate|
|---|---|---|---|---|---|---|
|reg|19479|3254|1|3440|1|7.168944511597062e-05|
|fresh|19665|3184|0|3347|0|7.168944511597062e-05|
|small|13336|1711|0|1793|0|7.168944511597062e-05|
|large|83430|18998|4|20135|4|7.168944511597062e-05|
|crowded|268125|59668|4|62858|4|7.168944511597062e-05|
|double|19311|3319|2|3478|2|7.168944511597062e-05|
|half|19621|3146|0|3319|0|7.168944511597062e-05|
|shift|19866|3305|0|3451|0|7.168944511597062e-05|
|ofac|100|80|0|81|0|7.168944511597062e-05|
|tw-cec|100|100|0|100|0|7.168944511597062e-05|

The previous observation of no right clearance lost is limited by how often strangers exhibited this pattern. Pairs can supply multiple valid dates. The theoretical rate assumes independent uniform days throughout the synthetic birth range.

[Full counts, bounds, overlaps and calibration](SCORE-ITEMS-COUNTS.zip). [Generator assumptions](SCORE-CONTEXT.md). [Commands and scoring method](README.md#score-items-for-no_match-095).
