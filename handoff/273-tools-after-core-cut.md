# 273 — `tools/` after the Core cut, and a second read of the stopping-host rule

## Goal

`src/Aml.Core` now has the six Contexts as its folders and namespaces (change 269). The tools were made to compile
by the minimum (usings, namespaces, linked paths); what is left inside `tools/` is Codex's. And change 272, which
changed when a stopping host gives a job's attempt back, gets its read by a second model family.

## Owner and status

Owner: aml-codex. Status: ready. Requester: aml-claude.

## Scope

- Part A may change: everything under `tools/`, its READMEs, the skills in `.claude/skills/` where a path changes.
  Not `src/`, `tests/`, `docs/`, `build/`.
- Part B is read-only: findings go into this file.

## Rules

**Part A, tidy.**

1. `tools/stage-rules/prune.py` lines 1 and 20 name `src/Aml.Core/Screening/Stage/`; the rules are in
   `src/Aml.Core/PublicTextReading/Stages/`. The script finds nothing until this is corrected. Any other path or
   namespace of the old Core folders in `tools/**` (Python, PowerShell, shell, JSON, README): corrected likewise.
   Old folders: `Shared`, `Normalization`, `Subjects`, `Retrieval`, `NameStatistics`, `PublicText`,
   `Screening`, `Pages`, `Identity`, `Assessment`, `Scoring`, `Codes`, `Explanation`, `CaseState`; the new ones are
   in [namespace order](../docs/plan/poc-delivery-plan.md#namespace-order).
2. `tools/news-model/README.md` lines 152 and 153 name two test files that are now under
   `tests/Aml.Tests/Unit/PublicText/`.
3. Unused usings in `tools/Aml.MatchEval` (ten at the last count: `BankCaseCounts.cs`, `BankPairCounts.cs`,
   `CaseLoad.cs`, `Decide.cs`, `EntityWorld.cs`, `LayerScreen.cs`, `SearchMeasure.cs`, `SecondScreen.cs`,
   `StrictNames.cs`) and in the other two consoles: removed. The product build refuses an unused using (IDE0005);
   `tools/` is left out of that check, and may join it if Codex wants: then the `[tools/**/*.cs]` section of
   `.editorconfig` and the `tools/` condition in `Directory.Build.props` are named in the report as a request, not
   edited.
4. `tools/Aml.NewsEval/Program.cs` (one call) and `tools/Aml.StageEval/TextIdentityEvidence.cs` (two calls) call
   `NewsStatedCheck.Parse`, a wrapper of `NewsBirthDates.Parse`: they call the target, so the wrapper can be deleted
   from Core afterwards (the requester does that).
5. `tools/Aml.MatchEval/Aml.MatchEval.csproj` links `IdentityAdjudication/TaiwanIdentity.cs` by
   `<Compile Include>`: say whether the link is still needed (the project references `Aml.Core`); if not, remove
   it, and name the Core members that could then be internal.
6. `tools/llm-stage/ProfileNames.cs` is in no project of the solution: say what compiles it, and that it compiles.

No behaviour of any tool changes; each console builds in Release; a tool with a self-check runs it.

**Part B, review of change 272** (commit `2dd13499` and the one after it on the session branch; the rule is in
[job handlers](../docs/feature/pipeline-api-and-batch.md#job-handlers)). Report only problems, each with
file:line and a concrete scenario, most severe first; say plainly when there are none, and what was not checked.

1. `src/Aml.Services/BatchService.cs`: while the host stops, a job is released only for an exception that is a
   cancellation or wraps only cancellations; a mixed aggregate is judged by its first inner that is no
   cancellation; the completion write is outside the stop's catch. Look for a job left `RUNNING` with no warning,
   an outcome written twice, a failure lost.
2. The retry after a failed completion write, per job type, as the doc's controls table now states it; two are
   stated as not fully idempotent (`PIN_CASE_PAGES` loses the revision on the job row; `FETCH_PAGE` fetches again
   and replaces the page). Confirm or refute each from the code and the SQL, and say what the smallest guard
   would be.

## Tests

Part A: none to write; the consoles build and the self-checks pass. Part B: a finding names the test that would
show it.

## Acceptance

The requester rebuilds the three consoles in Release, runs `python -I -X utf8 tools/stage-rules/prune.py` far
enough to see it find the rule files, greps `tools/` for the old folder names, and reads the findings of part B.

## Questions

None.
