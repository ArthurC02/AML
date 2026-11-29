# 011 Review of the reader changes built for handoff 009

## Goal

The review a commit needs (`AGENTS.md`, "Who does what"), for the change built for handoff 009: court table rows and
the role count of the news model. The requester accepts 009 on its own and compares.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `taken`.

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

(owner)

## Questions

None.
