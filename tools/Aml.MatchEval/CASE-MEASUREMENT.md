# Measuring the supplied Case

Historical Case world. The corrected measurements and screening denominators are in [Case world corrections](CASE-WORLD-CORRECTIONS.md).

On regression the product gave 18 wrong NO HIT answers on Sanction Cases. Reading disagreement as evidence reduced this to one. At D < 0.01 the wrong NO HIT count across all list types fell from 80 to 23, while wrong HIT answers rose from 10 to 49 and REVIEW rose from 7,942 to 9,088. These are synthetic outcomes under the stated source mix.

## Cases as supplied

Among 10,000 regression Cases, 9,184 had one to three attached Profiles. The denominator for each list is the number of Cases arriving with a Profile on that list. Overall counts each customer once. The two bound columns use only answers in that direction with binary truth. The two uncertain columns retain conclusive answers whose truth could not be established.

| List | Arm | Cases | Wrong NO | Upper 95% | Right NO | Wrong HIT | Upper 95% | Right HIT | REVIEW | Answered | Uncertain NO / HIT | Review reads p50 / p95 | Source-only REVIEW |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Sanction | today | 2460 | 18 | 2.81% | 929 | 0 | 3.82% | 77 | 1435 | 41.67% | 1 / 0 | 1 / 1 | 31 |
| Sanction | conflict | 2460 | 1 | 6.51% | 70 | 0 | 3.82% | 77 | 2312 | 6.02% | 0 / 0 | 1 / 2 | 31 |
| Sanction | D-0.1 | 2460 | 1 | 6.51% | 70 | 0 | 1.34% | 222 | 2167 | 11.91% | 0 / 0 | 1 / 2 | 100 |
| Sanction | D-0.01 | 2460 | 1 | 6.51% | 70 | 0 | 1.56% | 190 | 2199 | 10.61% | 0 / 0 | 1 / 2 | 84 |
| PEP | today | 2744 | 35 | 5.40% | 819 | 4 | 46.05% | 13 | 1869 | 31.89% | 2 / 2 | 1 / 2 | 0 |
| PEP | conflict | 2744 | 27 | 18.31% | 171 | 4 | 46.05% | 13 | 2526 | 7.94% | 1 / 2 | 1 / 2 | 0 |
| PEP | D-0.1 | 2744 | 27 | 18.31% | 171 | 42 | 27.77% | 147 | 2330 | 15.09% | 1 / 26 | 1 / 3 | 0 |
| PEP | D-0.01 | 2744 | 27 | 18.31% | 171 | 20 | 25.53% | 89 | 2421 | 11.77% | 1 / 15 | 1 / 2 | 0 |
| RCA | today | 1935 | 6 | 1.68% | 695 | 0 | — | 0 | 1234 | 36.23% | 0 / 0 | 1 / 2 | 0 |
| RCA | conflict | 1935 | 0 | 0.82% | 365 | 0 | — | 0 | 1570 | 18.86% | 0 / 0 | 1 / 2 | 0 |
| RCA | D-0.1 | 1935 | 0 | 0.82% | 365 | 1 | 6.25% | 73 | 1496 | 22.69% | 0 / 0 | 1 / 2 | 13 |
| RCA | D-0.01 | 1935 | 0 | 0.82% | 365 | 0 | 7.05% | 41 | 1529 | 20.98% | 0 / 0 | 1 / 2 | 8 |
| News | today | 4538 | 32 | 5.58% | 733 | 6 | 58.03% | 11 | 3747 | 17.43% | 6 / 3 | 1 / 3 | 0 |
| News | conflict | 4538 | 2 | 6.91% | 87 | 6 | 58.03% | 11 | 4428 | 2.42% | 1 / 3 | 1 / 3 | 0 |
| News | D-0.1 | 4538 | 2 | 6.91% | 87 | 37 | 44.42% | 66 | 4336 | 4.45% | 1 / 9 | 1 / 3 | 0 |
| News | D-0.01 | 4538 | 2 | 6.91% | 87 | 21 | 50.15% | 34 | 4387 | 3.33% | 1 / 6 | 1 / 3 | 0 |
| Court | today | 2527 | 9 | 3.73% | 409 | 3 | 43.98% | 12 | 2090 | 17.29% | 3 / 1 | 1 / 2 | 0 |
| Court | conflict | 2527 | 0 | 4.79% | 61 | 3 | 43.98% | 12 | 2450 | 3.05% | 0 / 1 | 1 / 2 | 0 |
| Court | D-0.1 | 2527 | 0 | 4.79% | 61 | 21 | 31.83% | 69 | 2371 | 6.17% | 0 / 5 | 1 / 2 | 0 |
| Court | D-0.01 | 2527 | 0 | 4.79% | 61 | 8 | 25.59% | 45 | 2410 | 4.63% | 0 / 3 | 1 / 2 | 0 |
| overall | today | 10000 | 80 | 4.97% | 1850 | 10 | 14.42% | 104 | 7942 | 20.58% | 8 / 6 | 1 / 3 | 23 |
| overall | conflict | 10000 | 23 | 7.34% | 416 | 10 | 14.42% | 104 | 9440 | 5.60% | 1 / 6 | 1 / 5 | 23 |
| overall | D-0.1 | 10000 | 23 | 7.34% | 416 | 101 | 17.33% | 577 | 8842 | 11.58% | 1 / 40 | 1 / 5 | 92 |
| overall | D-0.01 | 10000 | 23 | 7.34% | 416 | 49 | 13.67% | 399 | 9088 | 9.12% | 1 / 24 | 1 / 5 | 76 |

## Transfer and rare constructions

Each cell gives wrong NO HIT / wrong HIT / REVIEW for the Case as supplied. Official rows cover constructed trials on the chosen roster. The CEC condition means membership in the 2022 election roster.

| World | Cases | Today | Conflict as evidence | D < 0.1 | D < 0.01 |
|---|---:|---:|---:|---:|---:|
| reg | 10000 | 80 / 10 / 7942 | 23 / 10 / 9440 | 23 / 101 / 8842 | 23 / 49 / 9088 |
| small | 10000 | 90 / 10 / 7580 | 27 / 10 / 9380 | 27 / 100 / 8783 | 27 / 49 / 9028 |
| large | 10000 | 63 / 10 / 8389 | 18 / 10 / 9540 | 18 / 100 / 8943 | 18 / 49 / 9188 |
| fresh | 10000 | 65 / 10 / 7981 | 15 / 10 / 9438 | 15 / 103 / 8835 | 15 / 63 / 9069 |
| double | 10000 | 133 / 4 / 7945 | 23 / 4 / 9494 | 23 / 66 / 9001 | 23 / 32 / 9205 |
| half | 10000 | 55 / 12 / 7961 | 25 / 12 / 9406 | 25 / 97 / 8720 | 25 / 56 / 8992 |
| shift | 10000 | 67 / 6 / 7974 | 14 / 6 / 9440 | 14 / 95 / 8757 | 14 / 70 / 8973 |
| crowded | 10000 | 26 / 9 / 9314 | 3 / 9 / 9793 | 3 / 123 / 9077 | 3 / 79 / 9322 |
| ofac | 1302 | 0 / 0 / 1124 | 0 / 0 / 1213 | 0 / 0 / 1112 | 0 / 0 / 1112 |
| tw-cec | 725 | 0 / 0 / 643 | 0 / 0 / 725 | 0 / 0 / 625 | 0 / 0 / 688 |
| reg ordinary | 9500 | 74 / 10 / 7465 | 20 / 10 / 8954 | 20 / 96 / 8393 | 20 / 48 / 8619 |
| reg rare | 500 | 6 / 0 / 477 | 3 / 0 / 486 | 3 / 5 / 449 | 3 / 1 / 469 |

## Supplementary searches on regression

The legacy intake always attached its planted targets. Its zero gained true hits is withdrawn. The [corrected supplementary-search table](CASE-WORLD-CORRECTIONS.md#supplementary-searches) measures gains from observable intake.

## Calibration and population

| Probability bin | Labelled attached residuals | Same | Mean prediction | Observed same |
|---|---:|---:|---:|---:|
| 0.0–0.1 | 3226 | 217 | 2.45% | 6.73% |
| 0.1–0.2 | 465 | 77 | 14.06% | 16.56% |
| 0.2–0.3 | 249 | 50 | 24.39% | 20.08% |
| 0.3–0.4 | 210 | 44 | 34.70% | 20.95% |
| 0.4–0.5 | 192 | 34 | 44.18% | 17.71% |
| 0.5–0.6 | 252 | 107 | 55.59% | 42.46% |
| 0.6–0.7 | 272 | 65 | 65.21% | 23.90% |
| 0.7–0.8 | 533 | 121 | 76.01% | 22.70% |
| 0.8–0.9 | 1206 | 204 | 85.41% | 16.92% |
| 0.9–1.0 | 8986 | 4874 | 97.68% | 54.24% |

The high-probability bin is substantially overconfident. The Case comparison leaves the posterior floor disabled. The frozen historical pair experiments retain their old floors to quantify the effect of correcting the world.

| Population world | Scorer / sampler p05 | Median | p95 |
|---|---:|---:|---:|
| reg | 6.15 | 85.90 | 32666.67 |
| small | 6.15 | 81.82 | 32666.67 |
| large | 6.15 | 85.94 | 32666.67 |
| fresh | 6.15 | 86.29 | 32666.67 |
| double | 6.15 | 86.29 | 32666.67 |
| half | 6.15 | 86.29 | 32666.67 |
| shift | 1.51 | 39.44 | 32666.67 |

Each population run includes the table of expected against published full-name holders in `populationAudit.fullNamesByRank`. The independent sample is recorded alongside the quantiles. The CEC file has 14,021 candidate rows. Its primary-name multiplicity histogram has 13,344 singletons, 277 pairs, 30 triples, seven groups of four and one group of five. No alias-held-out trial is possible on this file.

The frozen 083 and 084 OFAC comparisons use the 2026-11-23 snapshot (6ffb23f8c0b92518f15317010ec1d41a96bda876760690e5c76da8f38221e0a9), with 1,314 trials. The Case run uses the 2026-12-02 snapshot (9f16afc9ae4af5bd81f984ceccc81774dbd3218def62bcd553dfd1e3aea87274), with 1,302 trials. Compare configurations within a snapshot. The CEC archive checksum is 84740535b1f4a9a8fec8ebfe8f7577889837b7639cd7f5e40ef8826c6ab2f69a.

## Replay

Build the console in Release, then run the following in PowerShell. The model records below preserve the original 083 and 084 selections. The JSON for each Case run contains every list, arm and group, the candidate assessment matrix and both supplementary searches. The signed changes in the historical pair diagnostics are in [WORLD-CORRECTIONS.json](WORLD-CORRECTIONS.json).

```powershell
$tool = 'tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll'
$report = Join-Path $env:TEMP 'aml-case-replay'
dotnet $tool case-load caseWorld=legacy "out=$report/reg"
dotnet $tool case-load caseWorld=legacy seed=27 "model=$report/reg/case-load.json" "out=$report/fresh"
dotnet $tool case-load caseWorld=legacy source=tw-cec "model=$report/reg/case-load.json" "out=$report/cec"
dotnet $tool opendata source=tw-cec targets=100 "out=$report/roster"
$models = (Get-Content tools/Aml.MatchEval/WORLD-CORRECTIONS.json -Raw | ConvertFrom-Json).models
foreach ($experiment in 'third','fourth') {
    $models.$experiment | ConvertTo-Json | Set-Content "$report/$experiment-fit.json" -Encoding utf8
    dotnet $tool $experiment "model=$report/$experiment-fit.json" "out=$report/$experiment-reg"
    dotnet $tool $experiment source=tw-cec "model=$report/$experiment-fit.json" "out=$report/$experiment-cec"
}
```

The small and large runs request 7,500 and 500,000 background Profiles. Fresh uses seed 27. Double, half and shift add the corresponding third-world table at seed 27. Crowded uses the crowded fixture. Snapshot checksum and date are recorded in each official run.
