# Measure identity decisions and list retrieval

For an exception, only its type is printed because the reader or network message can contain input values. The self-check names a missing input file. An incomplete cleanup identifies the work folder.

From the repo root, run `dotnet run -c Release --project tools/Aml.MatchEval -- <command>`. These commands call the product and print aggregate measurements. The bank command writes a counts-only TSV. For other commands, add `out=<directory>` to save the same report in `<command>.json`, including ROC points. Elapsed time is printed separately so repeat runs have comparable file hashes. Use a private directory outside the checkout for measurement artifacts.

| Command | Inputs and interpretation |
|---|---|
| `decide [set=synthetic\|adversarial\|realshape\|all] [seed=N]` | Existing test generators and product readers. The synthetic generator defaults to its regression seed; the other two sets are fixed. |
| `search [profiles=20000] [targets=400] [top=10] [seed=20261202]` | Compare top-N Search recall with the exact and reading routes used to admit a candidate to a Case. Each row identifies its perturbation and namesake density. |
| `fuzzy [set=all] [top=5,10,20] [seed=N]` | In each set, compare today's candidate routes with the union that also admits top-N fused search results. Report candidate counts and added pairs with their actual product decisions. |
| `case dir=<folder> [asOf=yyyy-MM-dd]` | Supply a product text export folder, or a directory whose children are separate exports. For each export an optional truth.json contains an object mapping each evaluated Profile key to true (same) or false (different). Missing truth permits decision counts only. The default date is the synthetic reference date, 2026-11-26. |
| `news-urls dir=<folder> [out=<directory>]` | Count URLs in attached news across Case exports. |
| `bank-agreement dir=<folder> out=<directory> [asOf=yyyy-MM-dd] [nameFrequency=<JSON>] [parameters=<JSON>]` | Compare the product with the bank's imported candidate decisions. See the offline instructions below. |
| `opendata source=<source> [targets=N] [seed=N] [work=<directory>] [keep]` | Measure retrieval and identity on official public records with constructed truth. See [sources, permissions and download lifecycle](README-opendata.md). |
| `case-load` | Measure the current product’s decisions on supplied Cases in the corrected world, including input and calendar counts. |
| `case-answers` | Compare the current Case verdict with the constructed truth, by list and overall. |
| `entity-match [pairs=N] [seed=N] [table=<path>]` | Measure the fixed business cohort or draw a [seeded sample](#measure-legal-person-identity-decisions). |
| `selfcheck` | Run the synthetic regression, packaged parameter, entity sampling and ROC checks. Success prints `OK` and exits 0. A missing packaged JSON input is named on stderr with exit 2. No external data is needed. |

**Reading the report.** Matrix rows are the known same-person and different-person pairs. MATCH and NO_MATCH are automatic identity decisions; REVIEW includes the internal probable-match level. Precision and recall use only decided pairs, so read them alongside the decided rate and the two error counts. A REVIEW reason is the first product identity reason code, counted for same persons (`sameInReviewByFirstReason`) and different persons (`differentInReviewByFirstReason`). A false MATCH and a false NO_MATCH are both shown even when the rest of the row is correct. `reviewWithEvidenceAgainst` counts the REVIEW pairs the product notes as [evidence against without support](../../docs/domain/identity-rules.md#evidence-against-without-support), outside the decided rate; under `truth` it splits them into same and different persons, and `differentShare` is the share that are different persons.

The two ROC curves rank all labelled pairs by the proposed scoring policy's identity score and by the three ordered decision levels. Higher values rank toward MATCH. Equal ranks count half. The first ROC point has no threshold and represents accepting no pair. One-class AUC and rates with empty denominators are undefined (JSON null). Neither ranking changes a Case. The base revision has no approved name-frequency policy parameters.

## Count agreement inside the bank

Publish on a build machine, copy the entire output folder to the bank's Windows x64 machine, then run the second command there. The executable includes the runtime and reads only local inputs. Run `Aml.MatchEval.exe selfcheck` to exercise the invented export and check for identifying values in the report.

```powershell
dotnet publish tools/Aml.MatchEval -c Release -r win-x64 --self-contained true -o C:\delivery\bank-tool
C:\delivery\bank-tool\Aml.MatchEval.exe bank-agreement dir=C:\bank\exports out=C:\bank\counts asOf=2026-12-05
```

Supply one text-export folder or a directory whose immediate children are Case folders. The default analysis date is today on the bank machine. The optional `nameFrequency` file holds the API's `NameFrequency` JSON section, and `parameters` accepts the API's versioned Fellegi–Sunter parameter file. Both default to the product's embedded settings. The analysis uses rules only. Keep the output directory outside the input tree. The console and `bank-agreement.tsv` use UTF-8 and contain the same sorted aggregate counts. A completed run replaces the previous report.

* **Pairs.** Each evaluated Profile counts once per Case. Duplicate rows with agreeing labels count once. Pairs with no recognized label or conflicting labels are counted separately. All four identity decisions appear in the matrix. The decided-rate denominator is all labelled pairs; the two agreement denominators are automatic MATCH and NO_MATCH respectively. Divide the reported numerator by its denominator; zero exposure leaves a rate undefined. Bank reason text maps to distinct listed categories per pair; a reason can contribute to multiple categories.
* **Evidence.** Reason codes are counted once per pair. Evidence tables distinguish absent groups. A weight bin is its lower whole-bit boundary, including for negative weights. Score bins have width ten. Complete MATCH and NO_MATCH guard eligibility is measured by opening each numeric threshold separately through the product using the same subject, news, date and parameters. The weight bins, guard bins and threshold curves group pairs by the identity decision with both weight thresholds disabled. To evaluate a proposed cut, add the REVIEW and PROBABLE_MATCH rows at that edge. The MATCH and NO_MATCH rows show the pairs that other rules already settle. The threshold curve counts conclusions, conclusions opposite to the bank, and blocked pairs at each observed integer edge. Both inequalities include equality. The full curve is exploratory: the product accepts a positive MATCH threshold and a negative NO_MATCH threshold. The term table splits each weight by evidence group, level and bank label.
* **Cases.** `case/all` compares the product Case answer with the bank: any positive row means positive; all rows must be explicitly negative for a negative answer. Otherwise the answer is unknown. `case/<family>` stratifies that whole-Case result by represented family. `case-by-family` compares the applicable conditions and bank rows within each family. A positive on a row spanning multiple families cannot identify which family matched. The candidate histogram includes unevaluated Profiles.
* **Reading health.** `files/read` means bytes successfully read, even if the resulting Case was malformed. Unreadable Cases contribute an exception type and no analytical counts. Container-level files and reserved page/list-search snapshots are skipped; symbolic links are not followed. An inaccessible or linked Case file prevents a partial Case being analysed. Findings use fixed field labels and collapse arbitrary suffixes. Profile field shares use present / (present + absent) among evaluated Profiles. Native names are names containing Han characters. Customer-nationality counts use one observation per Case whose screened subject is a customer.

## Current Case measurements

When a person and a company share a name in the synthetic Case world, a separate generator draws the company number to preserve the population's random stream.

For a same-name collision, the generator samples a name conditional on two independent people sharing it, which requires squared name weights or rejection sampling from the population.

The neutral subject “當事人” keeps an edge Case narrative tied to its record even when the registered name changes later.

Run either Case command with `cases=1000 profiles=5000` for a small repeatable sample. The default is 10,000 synthetic customers and 50,000 list Profiles, seed 20261202. Both commands run the product identity and source-condition decisions on the corrected Case world. An exact name or the selected near name makes a Profile available for the Case. Each nonempty Case contributes once overall and once to each represented list, with separate ordinary and rare counts. Screening counts also cover positive Profiles missed at intake and Cases with no supplied candidate.

Both commands use the condition for the generated list type first, then the condition of type `Unknown`, and count NOT_HIT only as the fallback when neither exists. A Profile without a category and with the RCA flag set to NO therefore has an UNKNOWN condition. It gives REVIEW on identity REVIEW and NO_HIT on identity NO_MATCH.

`case-load` reports how many Profiles were supplied, how identity and source status combined, final answers, and the candidate burden for Cases still in REVIEW. `case-answers` compares those answers to the constructed truth and attributes wrong verdicts to identity, source condition, or their interaction. Both report calendar exposure separately for positive and stranger pairs. A zero error count should be read alongside its denominator and upper confidence limit.

For the synthetic population, `seed=N` changes the draw, `density=crowded` increases namesake density and `table=<path>` supplies country-table overrides. `caseWorld=corrected` is optional. `parameters=<path>` supplies screening and generator settings, including the candidate cap. `dependence=N` changes the name-frequency estimate in the population audit. The generator defaults are in [case-parameters.json](case-parameters.json) and [world-table.json](world-table.json). For an official roster, use `source=ofac` or `source=tw-cec` with `targets=N` and optionally `work=<directory>`. A repeat comparison requires the same published snapshot. Earlier experiments and their reports are available at Git revision `8285036`.

## Measure legal-person identity decisions

From the repository root, run:

```sh
dotnet run -c Release --project tools/Aml.MatchEval -- entity-match
```

The default run evaluates 1,200 invented pairs involving businesses with fixed quotas. Each kind reports its pair count, all four identity outcomes, wrong MATCH (different entities) and wrong NO_MATCH (the same entity). The headline decided rate counts MATCH plus NO_MATCH over all generated pairs. The wrong-conclusion count sums both error directions. A fixed seed and table reproduce the same counts. For the two stem scenarios, the tool searches the list by the customer and analyses only the retrieved Profiles. Their retrieval counts show the route, the first identity reason and how many pairs had no hit. Unretrieved pairs stay in the headline denominator and have no identity decision.

Use `pairs=N` to set the size and `table=<path>` to replace the relative weights in the `entity` section of [world-table.json](world-table.json).

- Omit `seed` to reproduce the [published cohort](../../docs/plan/poc-delivery-plan.md). The tool allocates quotas by largest remainder, then shuffles and generates fields with an internal seed of 42.
- Supply `seed=N` to draw each kind independently with replacement in proportion to its weight, then generate the fields. Even `seed=42` requests sampling. With the same table, size and seed, the output repeats exactly. Different seeds can yield different counts. A small sample may omit a kind.

Within each run the four edge cases rotate, and the two-number pairs alternate between the same and different entities.

| Kind | Default weight | Pair |
|---|---:|---|
| same-valid | 50 | Same entity, matching valid Taiwan uniform numbers labelled 統一編號 on the Profile |
| long-stem | 5 | Same company and stem of at least four characters, different legal forms, no Profile number. ORG_STEM retrieves it for REVIEW with ENTITY_NAME_AGREEMENT. |
| short-stem | 5 | Same company with a stem under four characters and different legal forms, no Profile number. The name search returns no hit. |
| generic-label | 5 | Same company and equal valid number, Profile labelled Registration Number (PROBABLE_MATCH) |
| proprietor | 5 | Individual proprietor screened against the business holding the same valid number (no MATCH) |
| missing | 15 | Same entity, registration missing from the Profile |
| formatted | 5 | Same entity, number formatted differently on one side |
| renamed | 5 | Same entity, changed company name |
| different | 10 | Different entities with similar names and distinct valid numbers |
| branch | 5 | A branch with its own valid number |
| two-numbers | 5 | One of two Profile numbers agrees; half of these pairs represent different entities |
| edge | 5 | Invalid check digit, foreign customer, vessel record, or a number field containing only text |

## Sweep match-weight thresholds

```powershell
dotnet run -c Release --project tools/Aml.MatchEval -- sweep
```

The command evaluates all pairs in the three `decide` sets and all attached candidate pairs in the generated worlds. It reports each set, all sets pooled, and the non-training pool. On each labelled pair it counts one of the four baseline identity decisions with both weight thresholds disabled (MATCH, PROBABLE_MATCH, REVIEW, NO_MATCH), then asks the product whether each side can conclude by opening just that side’s threshold. The `default*` counts cover decisions from all rules under the embedded policy. Only its upper weight threshold (23.61) is enabled. Every pair counted in `defaultNoMatch` was therefore decided by another rule; the weight contributes zero. At each grid point `concluded` counts the guard-eligible pairs reaching the inclusive threshold and `wrong` counts those contradicting the identity truth. The `directMatches` counts use only the first reason on the baseline decision. Each direct rule reports labelled pairs concluded and known strangers among them. Unknown truth is counted separately and excluded from both the grid and baseline decision counts. The grid includes the requested measurement cuts (tool defaults `match=23.61 noMatch=-7.07`). Changing either argument changes only the grid. The lower grid always measures -7.07 with the one-document guard, including when a different lower cut is requested. At each lower cut, `closedByOneDocument` counts labelled pairs reaching the cut for which the product recorded `FS_WEIGHT_NEGATIVES_ONE_DOCUMENT` as the sole remaining block.

Defaults are 5,000 Cases and 12,000 background Profiles per seed. Override them with `cases` and `profiles`. The text worlds use the delivered error setting (5%) and `trainingSeeds=101,102,103`, `calibrationSeeds=201,202,203`, `testSeeds=301,302,303`, and `freshSeeds=501,502,503`. The plain fresh world reuses the fresh seeds without added text. Supply `out=<directory>` to save the aggregate report as `sweep.json`.

## Train a Fellegi–Sunter parameter set

The released default can itself decide by match weight, so measuring a disabled threshold requires a separate decision with that threshold disabled.

The hit mix takes a prefix of each stratum, so both the plain and text worlds shuffle with seed 109 to keep a low target share from drawing its positives only from the first seed.

`fs-train` reads observations from the product’s identity result on generated Cases. The [first trained set](fs-synthetic-1.json) and its [held-out results](FS-SYNTHETIC-1.md) are included. Supply an output directory. It writes the versioned parameter JSON accepted by the API and a separate `fs-train.json` with aggregate counts and rates.

```powershell
dotnet build tools/Aml.MatchEval -c Release
dotnet tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll fs-train cases=5000 profiles=12000 trainingSeeds=101,102,103 calibrationSeeds=201,202,203 testSeeds=301,302,303 minimum=5 "out=$env:TEMP/aml-fs-run"
```

Each draw uses the corrected population generator and the same candidate attachment as `case-load`. The seeded bank intake selects one represented list per nonempty Case. A positive Case has at least one same-person source HIT. A negative has only known strangers and at least one candidate whose name is within the bank’s near-name grade. The report counts exclusions. Sampling the 1%, 5% and 20% hit mixes keeps the same number of Cases per list, rounds the target number of hits to the nearest integer (midpoints away from zero), and samples without replacement. These are target shares, so actual counts are shown.

Training uses every known-identity pair from the single-list intakes on the training seeds, including same persons with an unknown or inactive source. Prevalence sampling applies to the held-out Case comparisons. The denominator for each side is the number of pairs on which the product compared that group. Each catalogue level and the residual compared-but-unweighted outcome get half an observation. A level must have at least `minimum` observations on each side and an informative ratio in the expected direction. The product applies the trained set to the original evidence, including the nationality-specific name-frequency u for an exact name when available and the correction for several Profile birth dates. The per-level log ratio is the reference weight before these pair-specific adjustments. An [agreement has a floor of zero](../../docs/domain/identity-rules.md#safe-bounds-of-the-parameter-set) when the adjusted u exceeds m. A zero contribution leaves the level available to other pairs. A second pass with the product checks each retained level’s effective weights and withholds a level if any training pair gives it the opposite sign. Use `version=N` to label a new release when changing fitting inputs, and compare the SHA-256 in the aggregate report to identify the exact parameter file.

Calibration and final testing use separate seeds. Calibration asks the product whether each pair could reach each band under its guards, then checks integer-bit cuts on whole Cases. The estimate of false clearance counts exposed same-person pairs separately for Sanction and other lists. The estimate of false identification counts exposed strangers. A candidate cut must produce zero new errors and pass the exact one-sided 95% upper bound. The limits are 0.5% for Sanction clearance and 1% for other clearance and false identification. The final margin is one bit. A side with insufficient exposure stays null. Independent test seeds can veto a selected side on an error or an insufficient bound, without searching for a replacement cutoff. Both the exposed-pair bound and the bound counting each exposed Case once must pass. A newly wrong whole-Case decision on the independent seeds also vetoes the triggering side. The historic source and population assumptions of these synthetic Cases determine the rates.

### The text world

Each Profile consumes 18 random draws regardless of which fields are written. All three error settings therefore use the same draws.

Add `text=<settings>` to train on a world that also carries the text the product reads, as the [second set](fs-synthetic-2.json) was ([results](FS-SYNTHETIC-2.md)):

```powershell
dotnet tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll fs-train cases=5000 profiles=12000 trainingSeeds=101,102,103 calibrationSeeds=201,202,203 testSeeds=301,302,303 minimum=5 version=2 text=tools/Aml.MatchEval/fs-text-world.json "out=$env:TEMP/aml-fs-run"
```

[fs-text-world.json](fs-text-world.json) states, by list type and each with its reason, how often an attached item states a gender, an age or a birth date beside the name, and how often English notes state a birth year or date an act. Every value is written for the Profile's own person before any customer is compared; for a same person's Profile that person is the customer, so the text agrees with the customer unless an error applies (the model, not a leak: the writer never learns which customer a Profile meets or whether the pair matches). News text goes only into the first attached item and only when its date is day-precise; a person of unknown gender gets no gender text. Then three error kinds apply to every Profile alike at each setting's rate: a wrong gender word, an item or notes sentence about another person of the same name (birth date uniform over the world's birth-year range, female at the world's female share), and a one-digit slip in the year. The three settings (0.5, 2 and 5 %) are an order of magnitude apart to show how the thresholds move with the assumption, not measured rates; the high one is delivered as the cautious one ([assumptions](FS-SYNTHETIC-2.md#the-text-world)). Each generated sentence is read back through the product on a probe pair built from what it says, and the report counts how often the expected level or rule appears. The command trains once per error setting and writes the set of the `deliver` setting. The report gives each setting's thresholds, which terms brought pairs to each guard, each wrong Case, and what the delivered set does on the same test seeds without the added text. Without `text`, `fs-train` runs exactly as before.

### URLs in attached news

Run `Aml.MatchEval.exe news-urls dir=C:\bank\exports` on one Case or a tree of Case folders. The tool finds Case information files, then reads each Case through the product export reader. A Profile is counted once per Case with attached news. Each news item counts once: any accepted URL takes precedence over refused links, followed by items without a link. Shares are fractions of all items and are zero for an empty set. Distinct URLs use the canonical value from PageUrl.Read across the whole run. Published counts include no input values. An unreadable Case stops the run.

The scan recognises scheme:// links and the javascript:, mailto:, data:, tel:, urn:, news: and file: forms in the reader's output. Prose punctuation is trimmed outside quoted or angle-delimited URLs. PageUrl.Read checks syntax and policy on schemes, ports and credentials. A syntactically accepted private-address URL counts as accepted here; the separate fetch-time guard controls whether it could be retrieved. This command performs no network lookup.

## Reproducibility and inputs

The console reuses the public generators from the tests without acting as a test application. The synthetic retrieval pool has invented characters and readings. A variant leaves the official spelling unchanged and counts a kind at most once per target. Transliteration requires a known independent spelling for each character. For the CEC roster a shared Han prefix is a constructed probe because the source supplies only a full name.

The text world retains a person's original gender even when the bank or list omits it. Training uses nonempty Cases, keeps identity and source truth separate, and uses a common denominator across the three hit shares without repeating customers. The Case stage readings use rules alone. Bank reports stay outside the inputs to avoid replacing a source or reading the report as a Case on a later run. Explicit non-web schemes count towards refused-only links.
