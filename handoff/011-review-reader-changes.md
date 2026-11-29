# 011 Review of the reader changes built for handoff 009

## Goal

The review a commit needs (`AGENTS.md`, "Who does what"), for the change built for handoff 009: court table rows and
the role count of the news model. The requester accepts 009 on its own and compares.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `built` (branch `antigravity/011-review-reader-changes`).

## Scope

Under review: the diff `git diff aaca568 53feb2d -- src tests` (8 files under `src/`, 4 under `tests/`). The
specification is `handoff/009-pending-reader-changes.md` as of `5c8cbd5`
(`git show 5c8cbd5:handoff/009-pending-reader-changes.md`); the rule in force for court tables is the paragraph
"Court tables" of `docs/feature/external-sources.md`. The change started from the transfer commit `d6cc4c7`
(`git diff d6cc4c7 53feb2d -- src tests` shows what the owner changed in it: three corrections to the court rows, the
unadopted name changes left out, one new test).

May change: this file only (status and the Result section), on the owner's own branch.

May not change: every other file. Nothing under `samples/` is opened.

## Rules

1. The `reviewer` role of `AGENTS.md` ("How work is done") is the one played here.
2. Review the diff against the rules and tests of handoff 009. Look for:
   - a court-table behaviour that differs from the "Court tables" paragraph or from 009 rule 1 with its three
     corrections (offsets taken from the physical row while rendering; rows kept when the main text starts inside the
     table; no row attributed to another canonical name because the tagger merged the row's name into it);
   - an input on which the row offsets point outside the page text or at the wrong row, or on which a row's reading is
     given to a person the row does not name;
   - `NewsModelReading.Entities` or `Clean` differing from `aaca568` (009 rule 3 leaves both unchanged);
   - `OnnxNewsModel` reading a model whose configuration gives a role count it cannot serve, without a clear failure;
   - a test that would still pass with its part of the change reverted; a missing test for a row of 009's table;
   - a name, id or quote in code or tests that is not an invented person;
   - a change outside 009's scope.
3. Building and running tests is allowed in a temporary checkout of `53feb2d`, removed afterwards; nothing is
   committed from it.
4. Do not read the requester's pane, the owner of 009's pane or any other review of this change.
5. Report only problems. Each finding has: `file:line` at `53feb2d`; the rule or test row of 009 it concerns; a
   concrete failing scenario with invented values; severity (`wrong result`, `missing test`, `doc`,
   `unrequested change`). No finding is also a result: say so plainly.

## Tests

None: this handoff changes no code.

## Acceptance

The owner sets `taken` on starting, writes the findings under Result, sets `built`, and rings the requester. The
requester, who has by then written down its own findings for 009, checks each of the owner's findings against the code
(a finding is confirmed when its scenario reproduces at `53feb2d` with the stated inputs).

## Result

### Findings (owner)

1. **`tests/Aml.Tests/Unit/Extraction/NewsModelTokensTests.cs:121-150` (and `src/Aml.Infra/Models/OnnxNewsModel.cs:344`, `:358`) — `missing test`**
   - **009 reference:** Rule 2 (role count of the document-role head) and Tests row 1 ("the token theory with 7 and with 8 roles"); Acceptance ("each kept test fails when its part of rule 1 or 2 is reverted").
   - **Problem and failing scenario:** In `Document_roles_share_source_forms_and_adjust_B_and_I_without_changing_other_tokens(includeWitness: true)`, `probabilities` only puts non-zero weights on indices `0`, `1` (`B-PER-Suspect`), and `3` (`B-PER-Victim`) — never on role 8 (`B-PER-Witness`/`I-PER-Witness`, indices `15`/`16`) — and `RoleGroups` only forms one group (`"甲 甲 乙"`, `groups.Count == 1`, so `g == 0`). Reverting BOTH `OnnxNewsModel.cs:344` (`j < roleCount` back to `j < 7`) and `OnnxNewsModel.cs:358` (`g * (1 + classes / 2)` back to `g * 8`) at `53feb2d` still passes all 29 tests in `NewsModelTokensTests` (reproduced). Concrete failing scenarios not caught by the test:
     - With an 8-role model (`labels.Length == 17`) and a token having `probabilities[0, 15] = 0.8f` (`B-PER-Witness`), `j < 7` leaves `features[0, 0, size + 8] == 0f` instead of `0.8f`.
     - With an 8-role model (`classes == 17`) and two mention groups (`"甲 乙"`, `groups.Count == 2`, `biases` length `18`, `biases[9 + 1] = 3f` for group 1's `PER-Suspect` and `biases[8] = 5f` for group 0's `PER-Witness`), `g * 8` makes group `g = 1` read `biases[8 + (j + 1) / 2]` instead of `biases[9 + (j + 1) / 2]`, shifting every role bias of group 1 by one slot (applying group 0's `PER-Witness` bias to group 1's `O`).

### Verification

Checked `git diff aaca568 53feb2d -- src tests` and `git diff d6cc4c7 53feb2d -- src tests` against `5c8cbd5:handoff/009-pending-reader-changes.md` and `docs/feature/external-sources.md` ("Court tables"). Built and tested in a temporary detached worktree at `53feb2d` (removed afterwards; local `global.json` adjusted in that temporary worktree only from `10.0.303` to installed SDK `10.0.301`):

- Scope: exact 12 files of 009 (`8 src/`, `4 tests/`); no `tools/`, `global.json`, or doc changes.
- `NewsModelReading.Entities` and `Clean`: byte-identical to `aaca568`; the two unadopted theories of rule 3 are absent.
- Names/quotes in code and tests: invented names only.
- `dotnet build Aml.slnx --no-incremental`: 0 warnings, 0 errors; `dotnet format Aml.slnx --verify-no-changes`: clean; `dotnet test --solution Aml.slnx --no-build`: total 2430 (+9), passed 2414, failed 0, skipped 16.
- Mutation check (reverting `OnnxNewsModel.cs:344` to `j < 7` and `:358` to `g * 8` in the temporary checkout): `NewsModelTokensTests` passed 29/29, 0 failed.
- No `wrong result`, `doc`, or `unrequested change` findings.

## Questions

None.
