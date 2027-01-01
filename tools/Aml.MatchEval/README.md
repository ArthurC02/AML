# Measure identity decisions and list retrieval
Run `dotnet run -c Release --project tools/Aml.MatchEval -- --help` at the repository root. Put reports in a private external directory.

For an exception, only its type is printed because the reader or network message can contain input values. The self-check names a missing input file. An incomplete cleanup identifies the work folder.

From the repo root, run `dotnet run -c Release --project tools/Aml.MatchEval -- <command>`. These commands call the product and print aggregate measurements. The bank command writes a counts-only TSV. For other commands, add `out=<directory>` to save the same report in `<command>.json`, including ROC points. Elapsed time is printed separately so repeat runs have comparable file hashes. Use a private directory outside the checkout for measurement artifacts.

| Command | Inputs and interpretation | Options beyond `out=` |
|---|---|---|
| `decide` | Existing test generators and product readers. The synthetic generator defaults to its regression seed; the other two sets are fixed. | `[set=synthetic\|adversarial\|realshape\|all] [seed=N]` |
| `search` | Compare top-N Search recall with the exact and reading routes used to admit a candidate to a Case. Each row identifies its perturbation and namesake density. | `[profiles=20000] [targets=400] [top=10] [seed=20261202]` |
| `fuzzy` | In each set, compare today's candidate routes with the union that also admits top-N fused search results. Report candidate counts and added pairs with their actual product decisions. | `[set=all] [top=5,10,20] [seed=N]` |
| `case` | Supply a product text export folder, or a directory whose children are separate exports. For each export an optional truth.json contains an object mapping each evaluated Profile key to true (same) or false (different). Missing truth permits decision counts only. The default date is the synthetic reference date. | `dir=<folder> [asOf=yyyy-MM-dd]` |
| `news-urls` | Count URLs in attached news across Case exports. | `dir=<folder> [out=<directory>]` |
| `bank-agreement` | Compare the product with the bank's imported candidate decisions. See the offline instructions below. | `dir=<folder> out=<directory> [asOf=yyyy-MM-dd] [nameFrequency=<JSON>] [parameters=<JSON>]` |
| `opendata` | Measure retrieval and identity on official public records with constructed truth. See [sources, permissions and download lifecycle](README-opendata.md). | `source=<source> [targets=N] [seed=N] [work=<directory>] [keep]` |
| `case-load` | Measure the current product’s decisions on supplied Cases in the corrected world, including input and calendar counts. | `cases profiles seed source targets work table density caseWorld parameters dependence` |
| `case-answers` | Compare the current Case verdict with the constructed truth, by list and overall. | `cases profiles seed source targets work table density caseWorld parameters dependence` |
| `entity-match` | Measure the fixed business cohort or draw a [seeded sample](#measure-legal-person-identity-decisions). | `[pairs=N] [seed=N] [table=<path>]` |
| `sweep` | Compare threshold grids | `match noMatch cases profiles trainingSeeds calibrationSeeds testSeeds freshSeeds` |
| `fs-train` | Fit match weights | `cases profiles trainingSeeds calibrationSeeds testSeeds minimum version text` |
| `selfcheck` | Run the synthetic regression, packaged parameter, entity sampling and ROC checks. Success prints `OK` and exits 0. A missing packaged JSON input is named on stderr with exit 2. No external data is needed. | — |

**Reading the report.** Matrix rows are the known same-person and different-person pairs. MATCH and NO_MATCH are automatic identity decisions; REVIEW includes the internal probable-match level. Precision and recall use only decided pairs, so read them alongside the decided rate and the two error counts. A REVIEW reason is the first product identity reason code, counted for same persons (`sameInReviewByFirstReason`) and different persons (`differentInReviewByFirstReason`). A false MATCH and a false NO_MATCH are both shown even when the rest of the row is correct. `reviewWithEvidenceAgainst` counts the REVIEW pairs the product notes as [evidence against without support](../../docs/domain/match-weight-rules.md#evidence-against-without-support), outside the decided rate; under `truth` it splits them into same and different persons, and `differentShare` is the share that are different persons.

The two ROC curves rank all labelled pairs by the proposed scoring policy's identity score and by the three ordered decision levels. Higher values rank toward MATCH. Equal ranks count half. The first ROC point has no threshold and represents accepting no pair. One-class AUC and rates with empty denominators are undefined (JSON null). Neither ranking changes a Case. The base revision has no approved name-frequency policy parameters.

## Count agreement inside the bank

Publish on a build machine, copy the entire output folder to the bank's Windows x64 machine, then run the second command there. The executable includes the runtime and reads only local inputs. Run `Aml.MatchEval.exe selfcheck` to exercise the invented export and check for identifying values in the report.

```powershell
dotnet publish tools/Aml.MatchEval -c Release -r win-x64 --self-contained true -o C:\delivery\bank-tool
C:\delivery\bank-tool\Aml.MatchEval.exe bank-agreement dir=C:\bank\exports out=C:\bank\counts
```

Supply one text-export folder or a directory whose immediate children are Case folders. The default analysis date is today on the bank machine. The optional `nameFrequency` file holds the API's `NameFrequency` JSON section, and `parameters` accepts the API's versioned Fellegi–Sunter parameter file. Both default to the product's embedded settings. The analysis uses rules only. Keep the output directory outside the input tree. The console and `bank-agreement.tsv` use UTF-8 and contain the same sorted aggregate counts. A completed run replaces the previous report.

Read `bank-agreement.tsv` by pair and by Case. Matrix cells count decisions against bank labels. Inspect missing or conflicting labels and reading health before comparing rates. Run `selfcheck` to check that the report excludes identifying values.

## Current Case measurements

Run either Case command with `cases=1000 profiles=5000` for a small repeatable sample. Both commands run the product identity and source-condition decisions on the corrected Case world. An exact name or the selected near name makes a Profile available for the Case. Each nonempty Case contributes once overall and once to each represented list, with separate ordinary and rare counts. Screening counts also cover positive Profiles missed at intake and Cases with no supplied candidate.

Both commands use the condition for the generated list type first, then the condition of type `Unknown`, and count NOT_HIT only as the fallback when neither exists. A Profile without a category and with the RCA flag set to NO therefore has an UNKNOWN condition. It gives REVIEW on identity REVIEW and NO_HIT on identity NO_MATCH.

`case-load` reports how many Profiles were supplied, how identity and source status combined, final answers, and the candidate burden for Cases still in REVIEW. `case-answers` compares those answers to the constructed truth and attributes wrong verdicts to identity, source condition, or their interaction. Both report calendar exposure separately for positive and stranger pairs. A zero error count should be read alongside its denominator and upper confidence limit.

For the synthetic population, `seed=N` changes the draw, `density=crowded` increases namesake density and `table=<path>` supplies country-table overrides. `caseWorld=corrected` is optional. `parameters=<path>` supplies screening and generator settings, including the candidate cap. `dependence=N` changes the name-frequency estimate in the population audit. The generator defaults are in [case-parameters.json](case-parameters.json) and [world-table.json](world-table.json). For an official roster, use `source=ofac` or `source=tw-cec` with `targets=N` and optionally `work=<directory>`. A repeat comparison requires the same published snapshot.

## Measure legal-person identity decisions

From the repository root, run:

```sh
dotnet run -c Release --project tools/Aml.MatchEval -- entity-match
```

The default run evaluates 1,200 invented pairs involving businesses with fixed quotas. Each kind reports its pair count, all four identity outcomes, wrong MATCH (different entities) and wrong NO_MATCH (the same entity). The headline decided rate counts MATCH plus NO_MATCH over all generated pairs. The wrong-conclusion count sums both error directions. A fixed seed and table reproduce the same counts. For the two stem scenarios, the tool searches the list by the customer and analyses only the retrieved Profiles. Their retrieval counts show the route, the first identity reason and how many pairs had no hit. Unretrieved pairs stay in the headline denominator and have no identity decision.

Use `pairs=N` to set the size and `table=<path>` to replace the relative weights in the `entity` section of [world-table.json](world-table.json).

- Omit `seed` to reproduce the deterministic cohort. The tool allocates quotas by largest remainder, then shuffles and generates fields with an internal seed of 42.
- Supply `seed=N` to draw each kind independently with replacement in proportion to its weight, then generate the fields. Even `seed=42` requests sampling. With the same table, size and seed, the output repeats exactly. Different seeds can yield different counts. A small sample may omit a kind.

## Sweep match-weight thresholds

```powershell
dotnet run -c Release --project tools/Aml.MatchEval -- sweep
```

Use `out=<directory>` to save `sweep.json`. The grid counts guard-eligible conclusions at inclusive cuts against labelled truth. Unknown truth is separate. The `default*` counts use all product rules with only the upper weight threshold (23.61) enabled. Changing a grid cut leaves the product alone. The lower grid always measures −7.07 with the one-document guard. `closedByOneDocument` counts pairs blocked solely by `FS_WEIGHT_NEGATIVES_ONE_DOCUMENT`.

## Train a Fellegi–Sunter parameter set

Run with disjoint training, calibration and test seeds. `fs-train` writes the versioned parameter JSON and `fs-train.json`. The [packaged set](fs-synthetic-2.json) uses `text=fs-text-world.json` with the [text world](FS-SYNTHETIC-2.md). Synthetic population and source assumptions determine the rates. The product default `fs-synthetic-2-t1` adds the upper threshold 23.61. A fitted file does not change the product configuration.

```powershell
dotnet build tools/Aml.MatchEval -c Release
dotnet tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll fs-train cases=5000 profiles=12000 trainingSeeds=101,102,103 calibrationSeeds=201,202,203 testSeeds=301,302,303 minimum=5 "out=$env:TEMP/aml-fs-run"
```

```powershell
dotnet tools/Aml.MatchEval/bin/Release/net10.0/Aml.MatchEval.dll fs-train cases=5000 profiles=12000 trainingSeeds=101,102,103 calibrationSeeds=201,202,203 testSeeds=301,302,303 minimum=5 version=2 text=tools/Aml.MatchEval/fs-text-world.json "out=$env:TEMP/aml-fs-run"
```

### URLs in attached news

Run `Aml.MatchEval.exe news-urls dir=C:\bank\exports` on one Case or a tree of Case folders. Keep reports outside the inputs.
