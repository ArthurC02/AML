# 361. Tools follow the members that moved in the class splits

Owner: aml-codex. Status: ready. Requester and acceptance: aml-claude.

## Goal

Classes under `src/` were split by responsibility (user, 2026-12-12). Three
reflection lookups in `tools/Aml.NewsEval` now return null at run time (the build
stays green because they are strings), and comments in `tools/news-model` name
members that moved. Base: `6305f221` or later on `claude/amldev-7c0132`.

## Scope

May change: `tools/` only. May not change: `src/`, `tests/`, `docs/`.

## Rules

0. **No reflection into the product** (the requester's rule for this tool, after
   the user asked on 2026-12-13 why there is so much reflection). `Aml.Core` and `Aml.Infra` now grant `InternalsVisibleTo` to
   `Aml.NewsEval` (as they do to `Aml.Tests`), so every member below is called
   directly and a later move breaks the build, not a run. Replace every
   `GetType("…")`, `GetMethod`, `GetField`, `GetProperty(...).GetValue` on a
   product type in `tools/Aml.NewsEval/Program.cs` (`RulingReading.Trace`,
   `StageGlossary.CommonSurnames`, the `Entity` record's `Name` / `Forms` / `Role`,
   a token's `Id`, and the ones in rules 1 and 2) with the direct call. A member
   that turns out to be private is listed under questions, not reflected on.
1. `NewsModelReading`'s former private members:
   - `Entities` (two places) is `Aml.Core.PublicTextReading.TaggedEntities.Entities`,
     internal static, returning `TaggedEntities.Entity` records.
   - `Sentences` is `Aml.Core.PublicTextReading.EventQuestions.Sentences`, internal static.
2. `OnnxNewsModel.Tokens` is internal: call it. `OnnxNewsModel.EventInput` is now
   `Aml.Infra.PublicTextReading.Models.EventQuery.Input`, internal static; the
   private forward left on `OnnxNewsModel` for this tool is deleted on the
   requester's side once the tool calls `EventQuery.Input` (say so here).
3. `tools/Aml.MatchEval/PopulationWorld.cs` uses `ProfileExportReader.PlaceholderDash`,
   kept only as an alias of `ExportCells.PlaceholderDash` (internal). If the tool
   can hold the one character itself or reach it another way, do so and say so;
   the alias is then deleted on the requester's side. If not, say why.
4. Comments and README text naming moved members (no behaviour):
   - `tools/news-model/prep.py`: `NewsModelReading.CarryOver`, `.Group`, `.Asked`
     are `EventQuestions.CarryOver`, `.Group`, `.Asked`; `selfcheck.py` and
     `README.md` likewise.
   - `tools/news-model/measure_dev.py`: `OnnxNewsModel.Decode` is `NerTags.Decode`.
   - `tools/news-model/README.md`: the test path is `Unit/PublicTextReading/NewsModelReadingTests.cs`.

## Tests

| Case | Expected |
|---|---|
| Each console builds | 0 warnings |
| `Aml.NewsEval` on the paths of rules 1 and 2 with the news models present | runs to its counts, no `NullReferenceException`; counts equal to a run on `4a48c45a` |
| `python -I -X utf8 tools/news-model/selfcheck.py` | as before |

## Acceptance

The requester reads the diff and reruns the build; the model run's counts before
and after are reported in this file by the owner (counts only).

## Questions

None.
