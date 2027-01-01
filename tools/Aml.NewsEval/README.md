# Evaluate news readers
Run `dotnet run -c Release --project tools/Aml.NewsEval -- --help` from the repository root.
Use the [news reader pair](../news-model/README.md) and a separate writable output directory per comparison.

## Read annotated documents

Pass an absolute pair directory, an explicit split and the mode after `--`. Use `out=<directory>` or `AML_EVAL` outside both the checkout and the data bundle. Relative paths, caches and diagnostic dumps resolve there. Supply absolute input paths. Create the work directory first. Missing work directories and unrecognized flags exit with code 64. The default split is **test**, so always specify `dev` or `train` (dev2) for development. The reader opens `<split>.jsonl` unless given `docs=<file>` outside KYC.

Use `e2e` for automatic people and `profile` for each labelled suspect. Keep both scores separate. See `Program.cs` for additional switches including `perlabel`, `kyc-counts=` and `prior=`.

In `e2e` mode, `identities=<file>` writes entity roles, hashed name forms, scoring IDs and event offsets and probabilities as JSONL.
To score a frozen annotation revision, add `profile-members min=0.4 dump=profile.tsv` to the evaluator's `profile`
mode and pass that TSV with `--profile` to `score_role_event.py` alongside the same pair's strict `.pv` dump.
Set `AML_DATA` to the frozen label root. The Profile-person gate uses the evaluator's recorded group of party IDs
and the selected revision's labels. The strict score uses the union of typed links in both case scopes and a
separate prior marker per party. Historical recall separately counts recovered prior-only typed keys and prior
markers, without inferring a case scope for the reader's typed prediction.
An event marked `"undetermined": true` carries uncertain ownership for its party. In each scoring view a key
supported solely by such an event contributes nothing whether emitted or absent. Definite evidence for the
same key takes precedence, including after Profile aliases or KYC case facts are grouped.
The evaluator compares Core names, identifier values and quotes in the product’s length-preserving reading fold.
Annotation IDs and exact gold event ownership stay as supplied. Cached tag spans are selected by document ID;
legacy event entries are matched by folded mention and sentence. The fragment scorer folds archived text before
looking up a predicted name hash. Quote offsets still index the source’s UTF-16 text. To check cached lookup,
quote locations, descriptor scoring and KYC roles on invented documents, run
`python -I -X utf8 tools/Aml.NewsEval/selfcheck.py <Release Aml.NewsEval.dll> <aml43-pair>`.

For KYC, pass `dev kyc=dev` or `train kyc=dev2` on the complete matching split. Omit `docs=`, `rawpages=` and `unwrap`. A split violation fails before scoring. Missing `labels=<dir>` or `min=<threshold>` exits 1. Without a mode it reports the tagger and the events per row. `cached` reads tagger spans and event answers through
`cache=<dir>` (`tags-<split>.jsonl`, `evcache-<split>.tsv`; new answers are appended).

## Check WI-07

Pass `wi07` after the project separator. Keep held-back data closed. Invalid options or a failed WI-07 check exit with code 64. For the development gate set `AML_DATA` to the revision-09 root containing `labels/` and `AML_TRAIN` to the external training root. The gate checks model, corpus, label and membership pins. Under `AML_TRAIN/measurements`, use `aml43-pair` and `wi07-280/evaluation` (`train.jsonl` is dev2).

| Check | Purpose and inputs |
|---|---|
| selftest | Invented cases without a model |
| bare wi07 / live | Cached readings / fresh ONNX readings on the same development sets |
| paired | Fresh paired readings using `wi07-joint568/ner568-event43` and `wi07-live536/{evidence,reference.json}` under measurements |
| parity | Compare live readings with cached outputs |
| compare | Compare production readings with the reuse control |
| families | Compare by case family using `wi07-465/fam.json` under measurements |
| diversity | Use the same family assignment to examine ownership, wording or missing evidence |
| trace | Locate missed Profile events |
| coverage | Check development coverage |
| evidence | Check procedure evidence |
| order | Rank existing quotes from a local UTF-8 JSON Lines file. No event decision changes. |

Keep exported diversity manifests private. Never send them to blind readers. Shared rows can support several keys, so review them together and do not add family counts across views. Cite the original sentence, never a joined query.

Paired evidence is [off by default](../../docs/feature/public-text-reading/news-model-reading.md#paired-evidence-opt-in). Agreement on reused development sets cannot establish generalisation. Confirm rights for the full training corpus before release.

Example input for `wi07 order <file>`

```json
{"Route":"profile","Input":{"Text":"甲聲請。法院駁回。","Name":"甲","Terms":["羈押","聲押","駁回"]},"Start":4,"End":9}
```
