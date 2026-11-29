# 009 Take over the pending reader changes: court table rows and the role count of the news model

## Goal

Two finished changes to product code were left uncommitted by an earlier Claude session, from before the agents'
areas were divided. The docs on main already describe both as in force, so main is behind its own docs. Their owner
takes them over, checks them and brings them to main. A third change in the same files is not adopted and stays out.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `built` (implementation commit
`53feb2da98b0dd0913cf4a74338a649b24bbefbb`; staged harness: 2,414 passed, 0 failed, 16 skipped of 2,430,
up nine from 2,421). The three reviewed court-row defects reproduced before the fixes; the new service test
also failed when row forwarding was removed. The role-count test uses synthetic token tensors, not model files.

## Scope

Source of the changes: the transfer commit `d6cc4c7` (branch `claude/pending-work-transfer`, one commit on `aaca568`;
`git diff aaca568 d6cc4c7 -- src tests`). The whole suite passed on that tree: 2,431 tests, 2,415 passed, 16 skipped.
The transfer commit is a vehicle, not a reviewed change: it is not merged as it is.

May change: `src/Aml.Infra/Web/MainText.cs`, `src/Aml.Infra/Web/MainText.CourtRows.cs` (new),
`src/Aml.Infra/Web/WebPages.cs`, `src/Aml.Core/Pages/PageReading.cs`, `src/Aml.Services/PageService.cs`,
`src/Aml.Core/Explanation/NewsDigest.cs`, `src/Aml.Core/Explanation/NewsModelReading.cs`,
`src/Aml.Infra/Models/OnnxNewsModel.cs`, and the tests `tests/Aml.Tests/Unit/Extraction/WebTextTests.cs`,
`tests/Aml.Tests/Unit/Extraction/NewsModelTokensTests.cs`, `tests/Aml.Tests/Unit/Screening/NewsModelReadingTests.cs`;
a new test where rule 4 asks for one.

May not change: anything under `tools/` (handoff 010 takes those files of the transfer commit), `global.json`, any doc.

## Rules

1. **Court table rows** come over from `d6cc4c7` with the three corrections below. The rule in force is
   [court tables](../docs/feature/external-sources.md#main-text-of-a-web-page) (the paragraph "Court tables"): the HTML reader
   records each physical row's character range and the defendant names in it for a table whose first column is 被告
   and whose headers include 宣告罪名 and 宣告刑; the rows travel with the page text to `NewsModelReading`, which asks a
   row as one more event question for a uniquely tagged suspect within the budget left, and keeps the stronger reading.
   With it comes `WebPages.ReadBody(byte[], string)`, the page extraction taken out of `WebPages.Fetch` unchanged so
   that offline measurement reads a stored page the same way (`tools/Aml.NewsEval`, `rawpages=`, handoff 010): keep it.
   The user approved three corrections to the transfer: take offsets during rendering from the physical row rather
   than searching the finished page text; include rendered rows when main text starts inside the table; and do not
   attribute a row to a different canonical name just because the tagger merged the row's name into it.
   Equivalent spellings of a masked name still count as the same name.
2. **Role count of the document-role head** comes over as it is: `OnnxNewsModel` takes the number of roles from the
   model's configuration instead of a fixed count, so a seven-role and an eight-role (witness) model both load. The
   retained model has seven roles; nothing else about the reader changes.
3. **Not adopted, leave out:** in `NewsModelReading`, the loop in `Entities` that keeps two listed names apart when
   one is a prefix of the other (with the `found` tuple widened to carry start and length for it), and the change to
   `Clean` that keeps a parenthesised qualifier inside a name, with their two theories in `NewsModelReadingTests`
   (`Separately_listed_prefix_names_keep_both_identities`, `Name_cleanup_preserves_an_internal_qualifier`).
   `docs/plan/model-training.md` ("What was tried and left out") records the first as an experiment kept offline; the
   second has no measurement of its own there, and an unmeasured change to names does not enter the reader. After this
   handoff `Entities` and `Clean` are as on `aaca568`.
4. The pass-through of the rows in `PageService` and `PageReading` has no test of its own in the transfer commit: add
   the lowest-layer test that fails when the rows are dropped on the way.
5. No name, id or quote from supplied material in code or tests: check every literal the transfer commit adds and
   replace anything that is not an invented person (house example 張文華).

## Tests

| Case | Expected |
|---|---|
| the tests of `d6cc4c7` for rules 1 and 2 (table offsets, ambiguous rows, the budget, the bounds, suspect-only reading; the token theory with 7 and with 8 roles) | pass unchanged |
| the two theories of rule 3 | absent |
| a page with one court table read through `PageService` | the rows reach the reading (rule 4) |
| a valid table whose body is selected as main text | all three rendered disposition rows have metadata |
| a plain-text copy of the table before the table itself | the offset points to the physical row |
| separately tagged defendants with prefix names, and a conviction read only in the longer name's row | no conviction is attributed to the shorter name |
| a test of `aaca568` that covers `Entities` or `Clean` | passes unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED. The requester reads the diff against `d6cc4c7`, checks
that `Entities` and `Clean` are byte-identical to `aaca568`, and that each kept test fails when its part of rule 1 or
2 is reverted. Antigravity reviews the built commit before acceptance.

## Questions

Resolved: the user authorized fixing the three reproduced court-row problems (recorded at `b548a2e`), keeping
`Entities` and `Clean` byte-identical to `aaca568`.
