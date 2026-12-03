# Answers on attached Cases

Historical Case world. The corrected measurements and screening denominators are in [Case world corrections](CASE-WORLD-CORRECTIONS.md).

On Sanction, the regression produced 18 wrong NO HIT decisions in every arm. The new rules answered zero additional regression Cases. On the Taiwan CEC trials they lost one correct NO HIT to REVIEW. None of the score cuts earned support at the regression extremes. Keep the product rules in force.

## Transfer results

Answered counts include decisions with unknown truth. Error counts below use known truth only. Every scored arm reproduced narrow on the Case outcomes. A dash means the roster contains no Sanction stratum. The last two columns count Cases meeting the specified evidence criterion at each upper cut in every arm.

|World|Sanction wrong NO, today / narrow|Cases|Answered today / narrow|Wrong NO / wrong HIT, narrow|Ceiling 0.1 / 0.01|
|---|---:|---:|---:|---:|---:|
|reg|18 / 18|10000|2058 / 2058|80 / 10|3933 / 3731|
|fresh|15 / 15|10000|2019 / 2019|65 / 10|3989 / 3752|
|small|18 / 18|10000|2420 / 2420|90 / 10|4339 / 4156|
|large|18 / 18|10000|1611 / 1611|63 / 10|3255 / 2947|
|crowded|15 / 15|10000|686 / 686|26 / 9|1840 / 1456|
|double|22 / 22|10000|2055 / 2055|133 / 4|3824 / 3670|
|half|10 / 10|10000|2039 / 2039|55 / 12|4110 / 3881|
|shift|17 / 17|10000|2026 / 2026|67 / 6|3975 / 3749|
|ofac|0 / 0|1302|178 / 178|0 / 0|783 / 783|
|tw-cec|— / —|725|82 / 81|0 / 0|302 / 300|

## Regression REVIEW and errors

Each REVIEW Case enters the first applicable cause. Detailed missing fields, stopping rules and reason codes appear in the counts file.

|First cause|Truth HIT|Truth NO HIT|Undecidable|
|---|---:|---:|---:|
|Source unknown|0|13|10|
|Multiple open candidates|802|1120|208|
|Name only|409|576|484|
|Partial birth date|749|243|123|
|Comparable fields agree|862|511|116|
|Nonconclusive disagreement|748|613|110|
|Other|176|44|25|

All eight clerical switches touched zero right and zero wrong regression NO HITs. Among comparable candidate pairs, the date-digit pattern occurred on 190 REVIEW and 12 MATCH pairs, the month/day swap on 105 and 6, and multiple dates on 55 and 6. The other five patterns had zero pairs. The generated 11-year discrepancy falls outside the 1911/1912-year calendar exception. No lower cut answered a Case left open by a conflict rule.

## Calibration on the same attached candidates

Mean prediction and observed fraction are percentages. The interval is the corrected observed fraction’s 95% Wilson interval.

|Bin|Before n|Before predicted / observed|After n|After predicted / observed|After interval|
|---|---:|---:|---:|---:|---:|
|0.0–0.1|3226|2.45 / 6.73|5576|2.36 / 0.27|0.16–0.44|
|0.1–0.2|465|14.06 / 16.56|1866|14.04 / 3.05|2.37–3.94|
|0.2–0.3|249|24.39 / 20.08|1331|24.75 / 17.96|15.99–20.11|
|0.3–0.4|210|34.70 / 20.95|793|36.25 / 47.41|43.96–50.89|
|0.4–0.5|192|44.18 / 17.71|1155|43.80 / 60.78|57.93–63.55|
|0.5–0.6|252|55.59 / 42.46|194|53.52 / 58.25|51.21–64.96|
|0.6–0.7|272|65.21 / 23.90|1400|64.91 / 77.57|75.31–79.68|
|0.7–0.8|533|76.01 / 22.70|137|76.60 / 81.75|74.45–87.32|
|0.8–0.9|1206|85.41 / 16.92|292|84.05 / 94.86|91.70–96.86|
|0.9–1.0|8986|97.68 / 54.24|2847|98.03 / 98.91|98.46–99.23|

The 087 score put 4112 known different people above 0.9. The largest groups were same-name strangers (2,569), family or household (522), and near-name strangers (399). The full breakdown is in `highDifferent`. The corrected top bin still fails the interval check.

## Regression by list

All arms have the same results on this seed. A Case can contain more than one list type. The bounds apply to wrong answers among known answers in that direction.

|List|Cases|Right NO / HIT|Wrong NO / HIT|Unknown truth NO / HIT|REVIEW|Upper error bound NO / HIT|Ceilings|
|---|---:|---:|---:|---:|---:|---:|---:|
|Sanction|2460|929 / 77|18 / 0|1 / 0|1435|2.81% / 3.82%|1515 / 1419|
|PEP|2744|819 / 13|35 / 4|2 / 2|1869|5.40% / 46.05%|1469 / 1447|
|RCA|1935|695 / 0|6 / 0|0 / 0|1234|1.68% / —|908 / 877|
|News|4538|733 / 11|32 / 6|6 / 3|3747|5.58% / 58.03%|1739 / 1672|
|Court|2527|409 / 12|9 / 3|3 / 1|2090|3.73% / 43.98%|1035 / 991|
|overall|10000|1850 / 104|80 / 10|8 / 6|7942|4.97% / 14.42%|3933 / 3731|

Replacing identity with truth repairs all 80 wrong NO HITs, including 55 of the ROC-conversion kind. Replacing the source decision with truth repairs all 10 wrong HITs.

## Measured disagreement rates

Pooled training counts across the two complementary fits, divided by all comparable observations in the same field and identity class. The score uses the fold-specific smoothed counts in the accompanying tables.

|Field and comparison|Same people|Different people|
|---|---:|---:|
|Gender different|6/3168 (0.19%)|836/5593 (14.95%)|
|Nationality different|85/2261 (3.76%)|8/3410 (0.23%)|
|Partial birth year partial-gap-1|6/3037 (0.20%)|47/4568 (1.03%)|
|Partial birth year partial-gap-2|0/3037 (0.00%)|49/4568 (1.07%)|
|Partial birth year partial-gap-3|1/3037 (0.03%)|54/4568 (1.18%)|
|Partial birth year partial-gap-4|0/3037 (0.00%)|48/4568 (1.05%)|
|Partial birth year partial-gap-5|0/3037 (0.00%)|51/4568 (1.12%)|
|Partial birth year partial-gap-6|0/3037 (0.00%)|40/4568 (0.88%)|
|Partial birth year partial-gap-7|0/3037 (0.00%)|57/4568 (1.25%)|
|Partial birth year partial-gap-8|0/3037 (0.00%)|40/4568 (0.88%)|
|Partial birth year partial-gap-9|0/3037 (0.00%)|48/4568 (1.05%)|
|Partial birth year partial-gap-10|0/3037 (0.00%)|35/4568 (0.77%)|
|Partial birth year partial-gap-11|0/3037 (0.00%)|44/4568 (0.96%)|
|Partial birth year partial-gap-12|0/3037 (0.00%)|40/4568 (0.88%)|
|Partial birth year partial-gap-13|0/3037 (0.00%)|26/4568 (0.57%)|
|Partial birth year partial-gap-14|0/3037 (0.00%)|51/4568 (1.12%)|
|Partial birth year partial-gap-15|0/3037 (0.00%)|34/4568 (0.74%)|
|Partial birth year partial-gap-16|0/3037 (0.00%)|29/4568 (0.63%)|
|Partial birth year partial-gap-17|0/3037 (0.00%)|31/4568 (0.68%)|
|Partial birth year partial-gap-18|0/3037 (0.00%)|45/4568 (0.99%)|
|Partial birth year partial-gap-19|1/3037 (0.03%)|34/4568 (0.74%)|
|Partial birth year partial-gap-20|0/3037 (0.00%)|36/4568 (0.79%)|
|Partial birth year partial-gap-21|0/3037 (0.00%)|31/4568 (0.68%)|
|Partial birth year partial-gap-22|0/3037 (0.00%)|32/4568 (0.70%)|
|Partial birth year partial-gap-23|0/3037 (0.00%)|29/4568 (0.63%)|
|Partial birth year partial-gap-24|0/3037 (0.00%)|39/4568 (0.85%)|
|Partial birth year partial-gap-25|0/3037 (0.00%)|35/4568 (0.77%)|
|Partial birth year partial-gap-26|0/3037 (0.00%)|30/4568 (0.66%)|
|Partial birth year partial-gap-27|0/3037 (0.00%)|32/4568 (0.70%)|
|Partial birth year partial-gap-28|0/3037 (0.00%)|27/4568 (0.59%)|
|Partial birth year partial-gap-29|1/3037 (0.03%)|29/4568 (0.63%)|
|Partial birth year partial-gap-30|0/3037 (0.00%)|23/4568 (0.50%)|
|Partial birth year partial-gap-31|0/3037 (0.00%)|28/4568 (0.61%)|
|Partial birth year partial-gap-32|0/3037 (0.00%)|22/4568 (0.48%)|
|Partial birth year partial-gap-33|0/3037 (0.00%)|25/4568 (0.55%)|
|Partial birth year partial-gap-34|0/3037 (0.00%)|21/4568 (0.46%)|
|Partial birth year partial-gap-35|0/3037 (0.00%)|14/4568 (0.31%)|
|Partial birth year partial-gap-36|0/3037 (0.00%)|24/4568 (0.53%)|
|Partial birth year partial-gap-37|0/3037 (0.00%)|19/4568 (0.42%)|
|Partial birth year partial-gap-38|0/3037 (0.00%)|18/4568 (0.39%)|
|Partial birth year partial-gap-39|0/3037 (0.00%)|30/4568 (0.66%)|
|Partial birth year partial-gap-40|1/3037 (0.03%)|15/4568 (0.33%)|
|Partial birth year partial-gap-41|0/3037 (0.00%)|13/4568 (0.28%)|
|Partial birth year partial-gap-42|0/3037 (0.00%)|16/4568 (0.35%)|
|Partial birth year partial-gap-43|0/3037 (0.00%)|13/4568 (0.28%)|
|Partial birth year partial-gap-44|0/3037 (0.00%)|13/4568 (0.28%)|
|Partial birth year partial-gap-45|0/3037 (0.00%)|16/4568 (0.35%)|
|Partial birth year partial-gap-46|0/3037 (0.00%)|13/4568 (0.28%)|
|Partial birth year partial-gap-47|0/3037 (0.00%)|19/4568 (0.42%)|
|Partial birth year partial-gap-48|0/3037 (0.00%)|21/4568 (0.46%)|
|Partial birth year partial-gap-49|0/3037 (0.00%)|9/4568 (0.20%)|
|Partial birth year partial-gap-50|1/3037 (0.03%)|12/4568 (0.26%)|
|Partial birth year partial-gap-51|0/3037 (0.00%)|7/4568 (0.15%)|
|Partial birth year partial-gap-52|0/3037 (0.00%)|14/4568 (0.31%)|
|Partial birth year partial-gap-53|0/3037 (0.00%)|9/4568 (0.20%)|
|Partial birth year partial-gap-54|0/3037 (0.00%)|5/4568 (0.11%)|
|Partial birth year partial-gap-55|0/3037 (0.00%)|3/4568 (0.07%)|
|Partial birth year partial-gap-56|0/3037 (0.00%)|10/4568 (0.22%)|
|Partial birth year partial-gap-57|0/3037 (0.00%)|3/4568 (0.07%)|
|Partial birth year partial-gap-58|0/3037 (0.00%)|3/4568 (0.07%)|
|Partial birth year partial-gap-59|0/3037 (0.00%)|4/4568 (0.09%)|
|Partial birth year partial-gap-60|0/3037 (0.00%)|2/4568 (0.04%)|
|Partial birth year partial-gap-61|0/3037 (0.00%)|1/4568 (0.02%)|
|Partial birth year partial-gap-62|0/3037 (0.00%)|1/4568 (0.02%)|

## Read or reproduce the tables

[Counts for every world](CASE-ANSWERS-COUNTS.json) contain the Case-level rows by list and ordinary/rare group. Look up the arm in `armTable`, then its `tables` entry. Identical tables share one entry. Each row gives the error bounds, counts with unknown truth, review burden and both ceilings. Each table also breaks down every known wrong answer by list, answer, repair and generated kind. Zero-count sparse breakdown cells are omitted. `causes` splits REVIEW by list, group, truth and first cause. Regression `fits` contains both frozen parameter tables. [Method and formula](README.md#calibration-and-counting).

From the repo root, run the following with output outside the repo.

```powershell
dotnet build -c Release tools/Aml.MatchEval
$tool = "tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll"
dotnet $tool case-answers caseWorld=legacy "out=$env:TEMP/088-reg"
$model = "model=$env:TEMP/088-reg/case-answers.json"
dotnet $tool case-answers caseWorld=legacy $model "out=$env:TEMP/088-repeat"
dotnet $tool case-answers caseWorld=legacy $model seed=27 "out=$env:TEMP/088-fresh"
```

Other transfers replace `seed=27` with `profiles=7500`, `profiles=500000`, `density=crowded`, `source=ofac` or `source=tw-cec` and use separate output directories. For double, half and shift, keep `seed=27` and add `table=tools/Aml.MatchEval/third-world-<name>.json`. The official-list hashes and publication dates are in the counts file. The repeat reproduced every regression result. The unchanged 087 regression JSON reproduced SHA-256 `980f02e5aed10aa93e09aa51f26c242e1fe404a2a4d2a8f8d89a0794e5bd6078`.
