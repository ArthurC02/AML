# 284: the tools' half of the rename `CaseJson` → `AmlJson`

Owner: aml-codex. Status: ready. Requester: aml-claude. Small; take it between 280's runs or before 283.

## Goal

`Aml.Contracts.Json.CaseJson` holds the options every record is written with, in every Context; it is renamed
`AmlJson` (same namespace, same members, no behaviour change). The product and test half is commit `29991474` on
branch `claude/284-aml-json`. About 30 files under `tools/` still name `CaseJson`, so the solution does not build
on that branch until they follow.

## Scope

May change: `tools/**`, this file. Not: `src/`, `tests/`, docs.

## Rules

- Branch from `29991474`. Replace the identifier `CaseJson` by `AmlJson` wherever it names that class (code,
  comments, READMEs under `tools/`). Nothing else changes.
- A use of the words for something else (a Case's own JSON document) stays; list any you kept.

## Tests

| Case | Expected |
|---|---|
| `grep -rn CaseJson tools src tests build docs AGENTS.md` on your commit | no hit but those you list as kept |
| `dotnet build Aml.slnx --no-incremental` | 0 warnings, 0 errors |
| `python -I -X utf8 tools/news-model/selfcheck.py`, `tools/llm-stage/selfcheck.py` | as before the change |

## Acceptance

The requester stages nothing more, runs `harness/verify.ps1 -Head` on your commit (suite 6,655 total, 6,637 passed,
0 failed, 18 skipped), and merges the branch.

## Questions
