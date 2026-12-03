# Bank-mix Case results

Historical Case world. The corrected measurements and screening denominators are in [Case world corrections](CASE-WORLD-CORRECTIONS.md).

## Regression at 5% true hits

Each arm sees the same held-out Cases. Lower and upper values are probabilities of the same person. “Other” excludes Sanction. Support requires safe-side calibration for each active direction. A missing tail sample has no support.

|Lower / upper|Wrong NO HIT, Sanction / other|Wrong HIT|REVIEW|Prior alone would clear|Supported, Sanction / pooled|
|---|---:|---:|---:|---:|---|
|today|0 / 4|0|1070|0|— / —|
|0 / 0.99|0 / 4|0|1065|0|yes / yes|
|0 / 0.999|0 / 4|0|1069|0|yes / yes|
|0.01 / 0|0 / 4|0|965|0|yes / yes|
|0.01 / 0.99|0 / 4|0|960|0|yes / yes|
|0.01 / 0.999|0 / 4|0|964|0|yes / yes|
|0.001 / 0|0 / 4|0|1067|0|no / yes|
|0.001 / 0.99|0 / 4|0|1062|0|no / yes|
|0.001 / 0.999|0 / 4|0|1066|0|no / yes|
|0.0001 / 0|0 / 4|0|1070|0|no / yes|
|0.0001 / 0.99|0 / 4|0|1065|0|no / yes|
|0.0001 / 0.999|0 / 4|0|1069|0|no / yes|

## Transfers and prevalence

The combined 1% lower / 99% upper arm is shown to expose the trade-off of the broadest cuts. The archive includes all 12 arms. In the three prevalence columns, each cell gives REVIEW with today’s rules / the combined arm with the matching list prior / the same arm with the fixed 5% prior. The error deltas compare the combined arm with today at 5%.

|World|1%|5%|20%|Change in wrong Sanction NO HIT / ordinary HIT at 5%|
|---|---:|---:|---:|---:|
|reg|1038 / 774 / 927|1070 / 960 / 960|1216 / 1171 / 1098|0 / 0|
|fresh|1034 / 745 / 901|1083 / 950 / 950|1242 / 1197 / 1111|0 / 0|
|small|908 / 653 / 792|942 / 828 / 828|1099 / 1060 / 976|0 / 0|
|large|1390 / 1140 / 1265|1417 / 1289 / 1289|1562 / 1505 / 1429|0 / 0|
|crowded|2245 / 1963 / 2061|2286 / 2106 / 2106|2423 / 2310 / 2232|0 / 0|
|double|1045 / 776 / 922|1083 / 962 / 962|1224 / 1189 / 1113|0 / 0|
|half|1030 / 757 / 903|1073 / 940 / 940|1217 / 1170 / 1091|0 / 0|
|shift|1069 / 777 / 923|1112 / 970 / 970|1256 / 1215 / 1128|0 / 0|
|ofac|2 / 2 / 2|3 / 3 / 3|10 / 10 / 10|0 / 0|
|tw-cec|7 / 7 / 7|9 / 9 / 9|17 / 17 / 17|— / 0|

No arm satisfied the criteria in every world. Leave the cut decision open. On the 5% regression, the combined arm moved REVIEW from 1070 to 960 among 2115 Cases. Its Sanction wrong NO HIT count was 0, with a one-sided 95% upper error bound of 1.27% among known Sanction NO HIT decisions. Its overall wrong HIT count was 0, with an upper bound of 25.89%. In the crowded 20% world with a matched prior, one of 235 eligible candidates in the 0.01%–0.1% bin was the same person (0.426% observed versus 0.053% predicted). This violates safe-side calibration for the 1% lower cut. In that world, keeping the prior at 5% also raises the combined arm’s wrong NO HIT count from 10 to 12.

At 5% the combined arm left 73 REVIEW Cases with an open identity lacking any comparable non-name field. Bypassing the safeguard on such candidates would answer 0 additional Cases on the prior alone. The 088 evidence ceilings in the same cohort are 1721 and 1707 Cases at E < 0.1 and E < 0.01. These count cases meeting the specified evidence criterion.

## What the official lists establish

Both rosters exercise existing fields and membership against designated trials. They carry no synthetic appointment, historical-document or honorific supplement. The natural replay includes unknown identities and preserves the original roster trial count. The prevalence-controlled replay includes only labelled, eligible trials. Counts below distinguish measured outcomes with known truth from answers whose identity truth was unavailable.

|Roster|Natural Cases|Natural REVIEW, today / broad arm|Unknown truth among broad-arm answers|Controlled 5% Cases / actual hits|
|---|---:|---:|---:|---:|
|ofac|1302|1124 / 1124|0|44 / 2|
|tw-cec|725|643 / 640|7|48 / 2|

## Error changes when the hit share changes

The same combined cuts are evaluated at each true share. Entries show wrong NO HIT / wrong HIT on all known outcomes. The denominator is the number of known answers in each direction in the accompanying full table. The matched-prior and fixed-prior arms at a given share see identical Cases.

|World|True share|Today|Matched prior|5% prior|
|---|---:|---:|---:|---:|
|reg|0.01|2 / 0|2 / 0|2 / 0|
|reg|0.05|4 / 0|4 / 0|4 / 0|
|reg|0.2|12 / 0|12 / 0|12 / 0|
|fresh|0.01|0 / 0|0 / 0|0 / 0|
|fresh|0.05|2 / 0|2 / 0|2 / 0|
|fresh|0.2|9 / 0|9 / 0|10 / 0|
|crowded|0.01|0 / 0|0 / 0|0 / 0|
|crowded|0.05|1 / 0|1 / 0|1 / 0|
|crowded|0.2|10 / 0|10 / 0|12 / 0|

## Evidence frequency on the 5% regression

Rates are observed among comparable values within each truth class; missing comparisons are excluded. Small denominators explain why some disagreements cannot establish an operating cut. Exact level counts, including missing and each partial-year gap, are in the archive.

|Observation|Same people|Different people|
|---|---:|---:|
|name (OneError, TwoErrors, ShortTwoErrors, SameReading)|21/107 (19.63%)|1014/2462 (41.19%)|
|country (different)|0/63 (0.00%)|55/1755 (3.13%)|
|birth (partial-gap-1, partial-gap-2)|1/70 (1.43%)|38/1523 (2.50%)|
|role-age (different)|1/40 (2.50%)|215/861 (24.97%)|
|document (different)|3/22 (13.64%)|50/50 (100.00%)|
|title-gender (different)|0/19 (0.00%)|212/429 (49.42%)|

## Reproduction and full Case tables

[Full counts by world, list, arm and prior](BANK-MIX-COUNTS.zip) and [generator and scoring method](README.md#bank-intake-context-and-accumulated-evidence-090). In each JSON, select `results.scenarios[trueShare/configuredPrior]`. Each `cases[arm/group/list]` includes both ceilings, both upper error bounds, REVIEW burden, missing evidence and the prior-only counterfactual. `wrong` gives each wrong answer by kind and deciding evidence. `causes` gives the ordered 088 cause and truth for every REVIEW. `calibration` includes occupied and empty tail bins by list and pooled. Zero-count sparse breakdown cells are omitted. Regression includes the fit used unchanged by all transfers. The selected default cut grid was fixed before the sweep.

From the repository root, use a separate output directory for every run.

```powershell
dotnet build -c Release tools/Aml.MatchEval
$tool = "tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll"
dotnet $tool bank-mix caseWorld=legacy "out=$env:TEMP/bank-reg"
$fit = "model=$env:TEMP/bank-reg/bank-mix.json"
dotnet $tool bank-mix caseWorld=legacy $fit "out=$env:TEMP/bank-repeat"
dotnet $tool bank-mix caseWorld=legacy $fit seed=27 "out=$env:TEMP/bank-fresh"
dotnet $tool bank-mix caseWorld=legacy $fit shares=Sanction:0.01,PEP:0.2 "out=$env:TEMP/bank-custom"
```

Each run measures all three shares. For a distribution shift use seed 27 and `table=tools/Aml.MatchEval/third-world-{double,half,shift}.json`, selecting one file. For other worlds use `profiles=7500`, `profiles=500000`, `density=crowded`, `source=ofac` or `source=tw-cec` with the frozen fit. Natural official results appear under `natural/0.05`. The regression replay reproduced every result. The 087 and 088 regression files were byte-identical to their previous deliveries (SHA-256 `980f02e5aed10aa93e09aa51f26c242e1fe404a2a4d2a8f8d89a0794e5bd6078` and `4608ea0030bcf18b241969f47f33265ab3c21984a4fc622800c38f80b9576ec2`).
