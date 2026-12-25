# 575: `tools/`: keep the checks that are used, delete what is stale

Owner: aml-codex. Status: ready. Requester: aml-claude. After your current run; no training or paid call is part of it.

## Goal

The user asked (2026-12-25) for every check and test of the repository to be gone through: best practice applied each time,
and what is out of date or no longer needed deleted, files and tools included. `harness/`, the build rules, CI and the
mutation settings are done on `claude/amldev-7c0132`. `tools/` is yours.

## Scope

May change: `tools/**`, this file, the status of 280, 283 and 289. Not: `src/`, `tests/`, `harness/`, `docs/` (name what
a deletion makes untrue there; the requester edits it). Data, labels, models and job folders outside the repository are
not touched.

## Rules

1. Known faults:
   - `tools/llm-stage/ProfileNames.cs`, lines 61 to 64, no longer compiles against the product (`dotnet run --file`; no
     solution build covers it). Mend it, or delete it with its README lines if the measurement is over.
   - `tools/news-model/README.md` line 1236 asks for the user's yes per training run. The rule in force is in the skill
     `colab-job`: tell the user before and after; no approval.
2. No document or script names `tools/colab/test_completed_backup.sh` or `tools/colab/test_start_retry.sh`. Say in the
   README when each is run, or delete it.
3. Go through the rest: a script, job, option or README part of an experiment that is over, that no current pipeline,
   skill or document uses, goes, with its self-check. Conclusions are already in `docs/plan/model-training.md`; the
   scripts stay readable in git. Keep what a retained model, a measured set or a figure in the docs is rebuilt with.
4. One self-check a tool, each run by the README's or the skill's step that needs it.
5. 280, 283, 289: give each its true status. A handoff that is no longer wanted: say so here, and the requester deletes it.
6. What remains follows the shape of the code in [AGENTS.md](../AGENTS.md#rules-for-changes), bullet "Shape of the code"
   (user, 2026-12-25), C#, Python and shell alike: no comments, at most 3 parameters, 20 lines a function, 200 a class, one
   level of loops and ifs, declarations on top. Delete first, then reshape only what stays. The user prefers standard
   linters to own checks: for Python, `ruff check` and `ruff format` with one settings file in `tools/` (MIT; today 418
   findings and 61 files not formatted, before any deletion). A figure in the docs must be the same after the reshaping.
7. Mutation runs, if any: `harness/mutate.ps1` only ([measuring the tests](../docs/plan/poc-delivery-plan.md#measuring-the-tests)).

## Tests

| Case | Expected |
|---|---|
| `dotnet build Aml.slnx` | 0 warnings, 0 errors |
| each remaining self-check | passes |
| each remaining `dotnet run --file` script | compiles |
| the paths the skills in `.claude/skills/` and the docs name under `tools/` | exist, or are listed below as gone |

## Acceptance

The requester reads the deletions, runs the self-checks and the build, and greps the docs and skills for removed names.

## Questions
