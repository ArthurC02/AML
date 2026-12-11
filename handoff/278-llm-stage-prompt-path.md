# 278 — The stage prompt's path in `tools/llm-stage` after the Infra cut

## Goal

`src/Aml.Infra` is cut by Context (change 277): the prompts live in `src/Aml.Infra/PublicTextReading/Models/`.
`tools/llm-stage/build_job.py:11` still builds `src/Aml.Infra/Models/stage-prompt.txt`, so `build_job.py infer`
and `check` fail on a missing file.

## Owner and status

Owner: aml-codex. Status: ready. Requester: aml-claude.

## Scope

`tools/` and `.claude/skills/` only.

## Rules

Correct that path, and any other path or namespace of the old Infra folders (`Models`, `Web`, `Txt`, `Html`,
`Excel`, `Persistence/Repositories`, the platform clients under `Platform`) and of the old flat `Aml.Services`
in `tools/**` and the skills: Python, PowerShell, shell, JSON, READMEs. The new folders are in
[namespace order](../docs/plan/poc-delivery-plan.md#namespace-order). No behaviour of a tool changes.

**First, and it blocks a merge:** change 279 (the hosts cut by Context, commit `db3d9228` on branch
`claude/279-hosts-cut`, not merged) moved two files `tools/Aml.MatchEval/Aml.MatchEval.csproj` compiles by path:
lines 11 and 12 now have to name `../../src/Aml.Api/IdentityAdjudication/NameFrequencyConfiguration.cs` and
`../../src/Aml.Api/IdentityAdjudication/MatchWeightConfiguration.cs`. Until then the solution does not build on
that branch. Build on a branch from `db3d9228`: that csproj change as a commit of its own, the solution building
with 0 warnings and `tools/Aml.MatchEval` in Release; the requester merges the two together. Say also whether the
tool could stop compiling Api sources by path (what it uses of the two files), as a note, not a change.

## Tests

`python -I -X utf8 tools/llm-stage/selfcheck.py` passes; `build_job.py` finds the prompt.

## Acceptance

The requester greps `tools/` and the skills for the old folders and runs the self-check.

## Questions

None.
