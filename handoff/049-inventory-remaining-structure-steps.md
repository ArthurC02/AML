# 049 Inventory for the remaining structure steps

## Goal

Three parts of [domain structure](../docs/plan/poc-delivery-plan.md#domain-structure) are not yet handed over. Each
was a finding of handoff 032 (commit `4e0f796`). Handoffs written from a full inventory (044, 046, 047) were built
without a question; those written without one (033, 043, 004) came back two and three times. This handoff asks for
the inventories, so that the three handoffs can be written complete while the builder is busy with handoff 004.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `ready`.

## Scope

- Read: the repository at the commit named in the doorbell. Write: this file, under [Result](#result), only.
- Not opened: `samples/`, anything outside the repo.

## Rules

1. **Step 3, second half: the explanation repeats comparisons.** For every call from `src/Aml.Core/Explanation/`
   into `Identity`, `Normalization` or `Screening` that computes rather than formats (`NameComparison.CompareNames`,
   `HardConflictGate.MinAgeAt` / `MaxAgeAt`, `EvidenceBuilder.IsEmployer`, `EvidenceBuilder.NotesHintPrefix`,
   `NativeNames.In`, `IdentityDecisionPolicy.NotesBirthDiffers`, `IdentityDecisionPolicy.Contrast`,
   `HardConflictGate.ValidatedReasonCodes`, and any other you find): file:line, what it computes, whether the same
   value already exists on `IdentityResult`, `Evidence` or another result the builder is given (name the member),
   and if not, where in the identity code it is computed first. Then: which of them could be read from an existing
   result today with no change of stored format, and which would need a new field on a stored record (a contract
   change).
2. **Step 6, second half: text extraction inside `Identity`.** For `NotesEvents.cs`, `StatedAgeCheck.cs`,
   `NewsStatedCheck.cs` and `DocumentAgeWords` / `NotesEventWords`: list each member as one of word list or limit,
   pattern, reading of text into a structured value, or identity rule on structured values; its callers (file:line,
   `src/`, `tests/`, `tools/`); and which members read public text only (candidates for `PublicText`) against those
   that read the vendor's Profile notes. Name the members of `HardConflictGate.cs` that are volatile parameters
   (`MinimumRoleAge`, `AdultOnlyTitles`, `AdultAgeChangeYear` and any other) with their callers.
3. **Step 7: the cycles and the clock.** With `CoreDirectionTests` as it is now (23 rows): list every pair of Core
   namespaces that still reference each other, each direction with the files and members that make it (file:line),
   and for each cycle the smaller side (fewest references) with what moving those members would touch. List every
   read of `DateTime.UtcNow` / `DateTimeOffset.UtcNow` in `src/Aml.Core` and `src/Aml.Infra/Txt`, the callers that
   reach it without passing a date, and the tests that would have to pass one.
4. For each of the three parts, end with the rows that could be added to `CoreDirectionTests` once it is done.
5. Counts and locations only; no names, ids or quotes from data. No redesign: what is, and what each move requires.

## Tests

None.

## Acceptance

| Check | Expected |
|---|---|
| `git diff --stat` of the built commit | this file only |
| Each of rules 1 to 4 | answered with file:line |
| Six entries picked by the requester, two from each part | match the code |

## Questions

None.

## Result

(Antigravity writes here.)
