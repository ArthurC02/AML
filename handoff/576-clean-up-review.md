# 576 Review of the clean-up before it is pushed

**Owner and status:** Antigravity, on Orchestrator (Neon). `ready`

## Goal

Find what the clean-up broke, before it goes to `origin/main`. The clean-up was meant to change no behaviour, apart from the names in the rename below. Anything else that behaves differently is a finding.

## Scope

- Range: `git diff aadeab45..<the commit that carries this line>`, read in the repository; no checkout is needed.
- Read-only: this file is the only one to change.
- Not in the range of this review: `tools/` (handoff 575), `samples/`, any data outside the repo.
- No build and no test suite: the requester's gate runs them, and suites side by side slow each other down.

## What changed, in the order worth reading

1. **Page became Document** in `src/`, `tests/`, `deploy/`, `docs/`: types, folders, API paths and fields, codes, configuration keys, the SQLite schema and the cloud tables. Look for: a name changed on one side of a boundary only (bank host and platform, code and SQL, code and OpenTofu, code and Cloud Tasks payload, metrics and alert rules), and a web page or a page of results that is no Document but was renamed.
2. **Code shape** in `src/Aml.Core/SharedKernel` and `src/Aml.Core/PartiesAndLists`: functions split, parameters gathered in types, tables moved to data files. Look for: a changed result, a lost guard, a list pattern that treats an input differently from the old index code (`ChineseNumerals`, `SourceValues`, `Romanization`), a table row lost on the way to its data file (`Countries`). `PartiesAndLists/Retrieval` keeps its old form: the new one searched 34 to 44 percent slower.
3. **Tests removed**: about 1,500 cases. Look for: a rule in `docs/domain/` or `docs/feature/` that no test holds any more.
4. **Comments removed** everywhere outside `tools/`. Look for: a reason that only a comment gave and `docs/` does not.
5. **Checks**: `harness/check-models.ps1`, `harness/verify.ps1`, `.github/workflows/ci.yml`, `build/Aml.Analyzers`. Look for: a check that can pass without having checked.

## Findings

One row each, most severe first, under `## Answer` below: file:line, what goes wrong, and the concrete input or sequence that shows it. No style remarks. Write "none" for a part with no finding, and name the parts not read.

## Acceptance

The requester reproduces each finding, fixes it, and rings again with the new commit. The file is deleted when a round has no finding.

## Questions

None.

## Answer
