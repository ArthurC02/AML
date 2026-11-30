# 027 The Profile reading of the text export reader in its own file

## Goal

`TxtCaseReader.cs` (762 lines) both runs the reading of a whole Case export and parses one list Profile. Move the
Profile parsing into its own file of the same partial class, as handoff 024 did for the news reading, so that the first
file holds the Case reading alone. The user asked for this round of structure work on 2026-11-30.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `built`.

Implementation: `5110c73`. The staged harness printed `VERIFIED`: 2,433 total, 2,417 passed, 16 skipped, 0 failed.
Independent review found no issues. All 303 moved lines match exactly and the member order is unchanged.

The Profile-only `ByteOrderMark` and `BankDocumentTypeOfProfileId` also moved from outside the tail block. `KeyLine`
moved because only `ReadProfileSections` calls it. `Cells`, `IsNumberedRow` and `Country` stay shared; `Date`,
`DocumentType`, `IssuingCountry` and its `CountryCode` regex stay with the Case reading alone.

## Scope

May change: `src/Aml.Infra/Txt/TxtCaseReader.cs`, the new `src/Aml.Infra/Txt/TxtCaseReader.Profile.cs`, this file.
Based on `e92f222`.

May not change: any other file under `src/`, any test, any doc. No public member, serialized shape, parsed value,
finding code, note line number or content hash changes.

## Rules

1. Both files declare `public static partial class TxtCaseReader`. No new type, no new member, no forwarding method:
   `TxtCaseReader.ParseProfile` and `TxtCaseReader.ProfileExportText` keep their names and callers.
2. Moved: `ProfileExportText`, `ParseProfile` and every member only they reach, at `e92f222` the block from
   `ProfileExportText` to the end of the class: the Profile key and row-width constants, `ProfileTables`,
   `DeceasedKey`, `DeceasedFlag`, `NotesLines`, `ReadProfileSections`, `NotesStart`, `KnownProfileKeys`, `EndsNotes`,
   `NoteLabel`, `MaxNotesCharacters`, `FieldTruncated`, `ReadNotes`, `ReadNames`, `ReadDatesOfBirth`,
   `ReadDateOfDeath`, `ReadRoles`, `RoleDate`, `IsOpenTermEndingInFutureYear`, `ReadRelationships`, `ReadDocuments`,
   `ReadOfficialList`, `ReadOtherIdentifiers`, `CountriesOfKind`, `MappedAddressCountries`, `AddressLine`, `Source`,
   `SourceUrl`.
3. A member the Case reading also uses stays where it is (for example `Cells`, `IsNumberedRow`, `Country`, `Date`,
   `DocumentType`, `IssuingCountry`, and `KeyLine` if both sides use it). Where this list and rule 2 disagree with the
   code, the test is the use: reached only from the Profile reading moves, reached from both stays; name each such
   difference in the built status.
4. Every moved line is unchanged: bodies, accessibility, attributes, regex patterns, comments, and the order of the
   members among themselves. The first file loses exactly those lines and the `using` lines nothing left needs.

## Tests

No test is added or changed; the behaviour is held by the existing ones.

| Existing suite | Expected |
|---|---|
| `CaseReaderTests`, `RealShapeReaderTests` | parsed Profiles, findings and note line numbers unchanged |
| `ListImportTests` | list import through `ParseProfile` unchanged; the same Profile as TXT and as HTML is one revision |
| API, golden Case and contract snapshot tests | unchanged, no snapshot updated |

## Acceptance

The requester checks at the built commit:

1. `harness/verify.ps1 -Head` prints VERIFIED with 2,433 tests in total, none failed.
2. `git diff e92f222 <built> --stat` names the two source files and this file only.
3. The lines removed from `TxtCaseReader.cs` and the lines added to `TxtCaseReader.Profile.cs`, each sorted, are equal
   apart from the new file's `using` lines, namespace and class declaration.
4. No member remaining in `TxtCaseReader.cs` is reached only from the new file.

## Questions

None open.
