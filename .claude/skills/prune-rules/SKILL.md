---
name: prune-rules
description: Try deleting or changing a legal-stage rule (src/Aml.Core/PublicTextReading/Stages) and decide by measurement whether it may go, with tools/stage-rules/prune.py and tools/Aml.StageEval; then delete it with its code, catalog entry, tests and docs. Use when trying to delete, simplify or change a stage rule, or when asked which stage rules the vote still needs.
---

# Prune or change a stage rule

Read first: [stage models](../../../docs/models/stage-models.md) ("What is judged" is the rule by which a stage rule goes or changes; "Decisions in force" names what stays although it moves no person), `docs/feature/public-text-reading/legal-stage-reading.md#adding-a-form`, and [tools/stage-rules](../../../tools/stage-rules/README.md). The skill `measure-stage` tells how to find the inputs and read the evaluator's output.

Pass `<answers>`, `onnx=` and `sets=` explicitly. If a location is missing or does not hold what is described, stop and ask; never point the tools at a held-back set's rows.

## Steps

1. `python -I -X utf8 tools/stage-rules/prune.py <answers> <answers> [only=<Unit,...>] [onnx=<dir>] [sets=<dir>]` from the repo root. It measures a temporary copy of this checkout unchanged, then with each unit switched off.
   - Verdicts: `no effect` (nothing moves on any set), `may go` (something moves, no set's precision falls), `precision falls`. The first two meet the rule, unless a Golden Case or the synthetic set needs the rule.
   - "patch does not apply" means `EXTRA` in `prune.py` is out of date with the code: update it first.
   - It takes no `out=`. To try several units together, delete them in a working copy and measure that with `Aml.StageEval`.
2. Delete what may go:
   - the rule function and its line in `RulingText.Answers` or `ReportText`, its constant in `StageBasis` and its `LEGAL_STAGE_BASIS` entry in `Core/PublicTextReading/Codes/ReadingCodes.cs` (`CodeCatalogTests` fails until constant and entry agree; nothing is edited there);
   - its rows in `tests/Aml.Tests/Unit/Cases/NewsConditionTests.cs` (`Legal_stage_from_news`, `Legal_stage_basis_from_news`) and `tests/Aml.Tests/Unit/PublicTextReading/LegalStageReadingTests.cs`, the texts they share in `tests/Aml.Tests/Support/RulingTexts.cs`, and any test naming its code. Keep or rewrite counter-example rows that still hold;
   - patterns and glossary words nothing else uses.
3. Build, format and the tests of the modules touched (`AGENTS.md`).
4. Measure the changed checkout with `Aml.StageEval` in its own `out=` folder and compare with the baseline; then, once and only for the final change, add `--heldback` and record the aggregate counts.
5. Update in the same change: `docs/feature/public-text-reading/legal-stage-reading.md#adding-a-form`, the baseline in [stage models](../../../docs/models/stage-models.md#decisions-in-force-and-their-evidence), and the line on the stage rules in `docs/decisions/sources-and-api.md#source-and-api-decisions`.

Report counts only. No name, quote or document text in code, docs, test names, commit messages or logs; CJK literals in tests are generic words or made-up names. To see which persons a change moves, use the ids and stages in the development `.tsv` rows, not the texts.
