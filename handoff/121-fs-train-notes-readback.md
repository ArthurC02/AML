# 121: `fs-train` counts the notes birth year by the review note, and the second set is retrained

## Goal

`NOTES_BIRTH_DATE_CONFLICT` no longer concludes: since the commit named in the doorbell it is a review note that
blocks the direct document match
([spec](../docs/feature/identity-adjudication.md#birth-date-stated-in-the-profile-notes)). The training tool
still counts a notes birth year as read back only when the result's hard conflict is that code, which can no
longer happen, and the pairs the gate used to close now reach stage 3. Bring the tool, its second trained set and
its report in line with the product.

## Owner and status

- Requester: `aml-claude`. Owner: `aml-codex`.
- Status: `ready`

## Scope

- May change: `tools/Aml.MatchEval/` (code, `FS-SYNTHETIC-2.md`, `fs-synthetic-2.json`, `README.md`).
- May not change: `src/`, `tests/`, `docs/`, `global.json`. The product's embedded default
  (`src/Aml.Core/Identity/Data/fs-synthetic-2.json`) is updated by the requester from your file after acceptance.

## Rules

1. `FsTextWorld` (near line 167): a notes birth year is read back when the identity result carries
   `NOTES_BIRTH_DATE_CONFLICT` among its reason codes (or on its birth-date evidence), not when it is the hard
   conflict. Any other place in `tools/` that assumes the code concludes is corrected the same way (grep it).
2. Rerun `fs-train` version 2 with the documented arguments. Report, before → after: the read-back rates of each
   injected text kind; the number of levels with a weight and each level's m, u and weight that changed; the
   exposure at both guards on calibration and test (same persons reaching the `NO_MATCH` guard by list type,
   strangers reaching the `MATCH` guard) and whether either threshold can now be bounded (the rule stays: 299
   exposed pairs for 1 %, no threshold without that exposure).
3. With text at the documented settings, the count of Cases left in `REVIEW` and the wrong `NO HIT` by rule,
   before → after (the notes rule closed pairs before; it closes none now).
4. Update `FS-SYNTHETIC-2.md` to the current state (it states what the product does now, without history), and
   `fs-synthetic-2.json` if any parameter changed. The file's `version` stays `fs-synthetic-2` only if its content
   is unchanged; a changed set is `fs-synthetic-3` with its own report file, and the old files stay as they are
   until the requester switches the product's default.
5. No held-back set; invented data only; counts only.

## Tests

| Check | Expected |
|---|---|
| `dotnet build Aml.slnx --no-incremental` | 0 warnings |
| `dotnet format Aml.slnx --verify-no-changes` | clean |
| `dotnet test --solution Aml.slnx` | totals as on the starting commit, 0 failed |
| `selfcheck` | passes |
| `fs-train version=1` output hashes | equal to the table accepted in handoff 115 |
| `fs-train version=2` (or 3) run twice | byte-identical outputs |

## Acceptance

The requester reruns `fs-train` with the arguments in the built note and compares the output hashes, reads the
before → after tables, and checks the report states the product's current behaviour.

## Questions

(none)
