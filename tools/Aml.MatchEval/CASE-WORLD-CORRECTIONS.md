# Corrected Case world

## Regression changes

Each cell reads legacy → corrected. The first two experiments use the full supplied Case. The bank experiments use the held-out 5% hit cohort with the matched prior. “Sanction” counts a wrongly cleared Case with at least one missed true Sanction hit; every other wrongly cleared Case appears in “other”. A wrong HIT with a matching-person wrong-source witness is counted on the source side. All other known wrong HITs appear on the identity side. The tables in the archive additionally expose any overlap.

|Experiment|Arm|Cases answered|Wrong NO HIT, Sanction|Wrong NO HIT, other|Wrong HIT, identity|Wrong HIT, source|REVIEW|
|---|---|---:|---:|---:|---:|---:|---:|
|087|today|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|087|conflict|560 → 371|1 → 2|22 → 2|0 → 0|10 → 0|9,440 → 9,306|
|087|D-0.1|1,158 → 808|1 → 2|22 → 2|4 → 2|97 → 0|8,842 → 8,869|
|087|D-0.01|912 → 590|1 → 2|22 → 2|0 → 0|49 → 0|9,088 → 9,087|
|088|today|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|narrow|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0 / 0.1|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0 / 0.01|2,058 → 1,515|18 → 3|62 → 15|0 → 4|10 → 0|7,942 → 8,162|
|088|N + 0.01 / 0|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0.01 / 0.1|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0.01 / 0.01|2,058 → 1,515|18 → 3|62 → 15|0 → 4|10 → 0|7,942 → 8,162|
|088|N + 0.001 / 0|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0.001 / 0.1|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0.001 / 0.01|2,058 → 1,515|18 → 3|62 → 15|0 → 4|10 → 0|7,942 → 8,162|
|088|N + 0.0001 / 0|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0.0001 / 0.1|2,058 → 784|18 → 3|62 → 15|0 → 0|10 → 0|7,942 → 8,893|
|088|N + 0.0001 / 0.01|2,058 → 1,515|18 → 3|62 → 15|0 → 4|10 → 0|7,942 → 8,162|
|090|today|1,045 → 839|0 → 0|4 → 4|0 → 0|0 → 0|1,070 → 2,428|
|090|0 / 0.99|1,050 → 858|0 → 0|4 → 4|0 → 0|0 → 0|1,065 → 2,409|
|090|0 / 0.999|1,046 → 847|0 → 0|4 → 4|0 → 0|0 → 0|1,069 → 2,420|
|090|0.01 / 0|1,150 → 1,582|0 → 0|4 → 5|0 → 0|0 → 0|965 → 1,685|
|090|0.01 / 0.99|1,155 → 1,601|0 → 0|4 → 5|0 → 0|0 → 0|960 → 1,666|
|090|0.01 / 0.999|1,151 → 1,590|0 → 0|4 → 5|0 → 0|0 → 0|964 → 1,677|
|090|0.001 / 0|1,048 → 991|0 → 0|4 → 4|0 → 0|0 → 0|1,067 → 2,276|
|090|0.001 / 0.99|1,053 → 1,010|0 → 0|4 → 4|0 → 0|0 → 0|1,062 → 2,257|
|090|0.001 / 0.999|1,049 → 999|0 → 0|4 → 4|0 → 0|0 → 0|1,066 → 2,268|
|090|0.0001 / 0|1,045 → 857|0 → 0|4 → 4|0 → 0|0 → 0|1,070 → 2,410|
|090|0.0001 / 0.99|1,050 → 876|0 → 0|4 → 4|0 → 0|0 → 0|1,065 → 2,391|
|090|0.0001 / 0.999|1,046 → 865|0 → 0|4 → 4|0 → 0|0 → 0|1,069 → 2,402|
|091|today|1,045 → 839|0 → 0|4 → 4|0 → 0|0 → 0|1,070 → 2,428|
|091|0 / 0.99|1,041 → 835|0 → 0|0 → 0|0 → 0|0 → 0|1,074 → 2,432|
|091|0 / 0.999|1,041 → 835|0 → 0|0 → 0|0 → 0|0 → 0|1,074 → 2,432|
|091|0.01 / 0|1,242 → 1,520|0 → 0|1 → 1|0 → 0|0 → 0|873 → 1,747|
|091|0.01 / 0.99|1,242 → 1,520|0 → 0|1 → 1|0 → 0|0 → 0|873 → 1,747|
|091|0.01 / 0.999|1,242 → 1,520|0 → 0|1 → 1|0 → 0|0 → 0|873 → 1,747|
|091|0.001 / 0|1,047 → 903|0 → 0|0 → 0|0 → 0|0 → 0|1,068 → 2,364|
|091|0.001 / 0.99|1,047 → 903|0 → 0|0 → 0|0 → 0|0 → 0|1,068 → 2,364|
|091|0.001 / 0.999|1,047 → 903|0 → 0|0 → 0|0 → 0|0 → 0|1,068 → 2,364|
|091|0.0001 / 0|1,041 → 835|0 → 0|0 → 0|0 → 0|0 → 0|1,074 → 2,432|
|091|0.0001 / 0.99|1,041 → 835|0 → 0|0 → 0|0 → 0|0 → 0|1,074 → 2,432|
|091|0.0001 / 0.999|1,041 → 835|0 → 0|0 → 0|0 → 0|0 → 0|1,074 → 2,432|
|091|calendar|1,041 → 835|0 → 0|0 → 0|0 → 0|0 → 0|1,074 → 2,432|

The regression generated 10,000 customers. Observable screening supplied 9,677 nonempty Cases and left 323 empty. Among customers with a known same-person positive-source target, all positive targets were missed for 1,353 and at least one was reached for 3,718. A customer with a missed true hit can still have strangers attached. Its attached-Cases result and screening miss answer different questions.

## Wrong NO HIT by reason

Counts below are distinct wrongly cleared Cases per reason on the complete regression intake under the product today. One Case can have more than one reason. Differences include the changed intake and source oracle as well as the role fix. `reasons.csv` includes every arm, list, group, share and world.

|Reason|Legacy|Corrected|
|---|---:|---:|
|DOB_CONFLICT|3|2|
|FULL_DOB_CONFLICT|54|12|
|GENDER_CONFLICT|2|4|
|IMPOSSIBLE_AGE_AT_REPORTED_EVENT|21|0|

## Source-rule questions for the requester

The following are Profile counts before screening, each Profile counted once. “Rule” is an independent fixture expectation from the current specification. “Read” comes from the product. These discrepancies between the previous scenario label and the documented rule are excluded from corrected identity errors. These are product-policy questions for the requester; changing a disposition requires a separate ruling.

|List and intended scenario|Generator|Rule|Read|Regression Profiles|Question for the requester|
|---|---|---|---|---:|---|
|Acquittal on court Profile|NotHit|Hit|Hit|2,249|Keep court-list membership positive after acquittal?|
|Court disposition unstated|Unknown|Hit|Hit|1,119|Keep court-list membership positive when disposition is unavailable?|
|Acquittal on adverse-news Profile|NotHit|Hit|Hit|4,226|Keep adverse-list membership positive after acquittal?|
|Adverse-news disposition unstated|Unknown|Hit|Hit|2,212|Keep adverse-list membership positive when disposition is unavailable?|
|Former PEP|NotHit|Hit|Hit|2,407|Retain HIT after a role ends?|
|PEP without role details|Unknown|Hit|Hit|1,262|Retain HIT on the PEP designation with no role detail?|
|Inactive sanction|NotHit|Unknown|Unknown|1,641|Keep an inactive entry UNKNOWN until an active measure is confirmed?|

## Supplementary searches

The historical zero gained true HITs is withdrawn. The corrected search can retrieve true Profiles omitted by the name screen. These results count new Case HITs supported by an added known positive candidate. A changed answer alone does not count.

|087 arm|Additional search|Cases changed|New true HITs|Answered to REVIEW|
|---|---|---:|---:|---:|
|today|product routes|495|15|480|
|today|strict routes|783|15|768|
|conflict|product routes|337|15|322|
|conflict|strict routes|455|15|440|
|D-0.1|product routes|407|100|307|
|D-0.1|strict routes|525|100|425|
|D-0.01|product routes|367|52|315|
|D-0.01|strict routes|485|52|433|

## Effect on the 091 conclusion

The earlier 091 comparison selected calendar plus a 1% lower cut. The following rows carry that exact arm forward at a matched 5% prior. The final column tests its lower tail on the corrected data; sparse or empty tails do not establish support.

|World|Cohort size|REVIEW, today|REVIEW, calendar + 1%|Wrong NO HIT, calendar + 1%|Corrected lower cut supported, overall / Sanction|
|---|---:|---:|---:|---:|---|
|reg|2,115 → 3,267|1,070 → 2,428|873 → 1,747|1 → 1|yes / yes|
|fresh|2,155 → 3,322|1,083 → 2,508|883 → 1,848|2 → 2|yes / yes|
|small|2,021 → 3,088|942 → 2,444|761 → 1,716|1 → 2|yes / yes|
|large|2,456 → 3,506|1,417 → 2,527|1,232 → 2,074|2 → 1|yes / yes|
|crowded|3,409 → 3,214|2,286 → 2,480|2,067 → 2,101|0 → 0|yes / yes|
|double|2,103 → 3,461|1,083 → 2,596|890 → 1,853|0 → 2|yes / yes|
|half|2,094 → 3,181|1,073 → 2,362|862 → 1,678|2 → 1|yes / yes|
|shift|2,149 → 3,308|1,112 → 2,463|896 → 1,785|0 → 0|yes / yes|
|ofac|44 → 44|3 → 3|3 → 3|0 → 0|no / no|
|tw-cec|48 → 32|9 → 5|9 → 5|0 → 0|no / —|

In the corrected 5% regression cohort, calendar plus the 1% lower cut left 1,747 Cases in REVIEW against 2,428 today, a reduction of 681. The cut passed the overall and Sanction calibration checks on regression, but the frozen OFAC transfer had zero labelled eligible candidates for either lower-tail check. The regression result alone therefore does not establish a transferable decision threshold.

The synthetic Taiwan Han given-name tail starts at the smallest published two-character count in each sex stratum. The male starting count changes from 324 to 4,094 and the female from 824 to 8,002. Non-Han styles bypass this estimator. Nationality frequencies use reference Profiles with a stated citizenship.

## Reproduction

[All-arm comparison, error reasons, screening misses, supplementary searches and corrected tables](CASE-WORLD-COUNTS.zip). `comparison.csv` pairs the before and after counts by world, experiment, arm, prevalence, configured prior, group and list. An empty cell means that scope has no measured Cases. `audits.json` contains all source-label cells and the screening ledgers. The per-world JSON retains all four corrected result tables; shared training parameters are stored once on the regression world. Published roster hashes and dates are retained for checking official comparisons. [Case construction, error attribution and switches](README.md#corrected-case-world-092).

```powershell
dotnet build -c Release tools/Aml.MatchEval
$tool = "tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll"
dotnet $tool case-world "out=$env:TEMP/case-reg"
dotnet $tool case-world seed=27 "model=$env:TEMP/case-reg/case-world.json" "out=$env:TEMP/case-fresh"
dotnet $tool case-world caseWorld=legacy-audit "out=$env:TEMP/case-before"
```

For the original per-command JSON, run the individual command with `caseWorld=legacy` and use a legacy fit for transfers. On this checkout all four historical regression JSON files reproduced byte for byte. The corrected experiment changes measurement fixtures and scoring inputs only.
