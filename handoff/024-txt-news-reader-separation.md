# 024 Separate news text reading

## Goal

Move news-file ordering and the article/court-release text parsers out of the main TXT case reader into a focused partial-class file.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit `b145e70`; 2,433 total, 2,416 passed, 1 flaky failure passed on automatic rerun, 16 skipped).

## Scope

May change: `src/Aml.Infra/Txt/TxtCaseReader.cs`, `src/Aml.Infra/Txt/TxtCaseReader.News.cs`, and this handoff. Based on integrated commit `bead8c6`.

No public API, serialized shape, parsed news values, finding codes, file ordering, identity decision, or screening behavior changes. No feature or plan documentation change is needed for this internal file split.

## Rules

- Move `NewsFilesOf`, `NewsFileName`, `MaxProviderLine`, `IsProviderLine`, `MediaHeaderLines`, `ReadNews`, `ReadArticle`, `ReadCourtRelease`, `ReleaseDateOf`, and `Body` to the new partial-class file.
- Move the news parser's generated regexes with their consumers: `NewsDate`, `NewsDocument`, `SourceCodeLine`, `LanguageLine`, `CopyrightLine`, `ReleaseDateLabel`, `VersionLine`, `ReleaseDate`, `ReleaseUnit`, `ReleaseTitle`, `ReleaseDownload`, and `AttachmentName`.
- Keep `ReadExport` orchestration, `ReadOrMalformed`, and the non-news Profile `Source` parser in the original file.
- Preserve method bodies, visibility, regex patterns, news-file ordering, date parsing, article trailer handling, court-release detection, and malformed-input behavior.
- Declare both files as `public static partial class TxtCaseReader`.

## Tests

| Existing suite | Expected |
|---|---|
| `CaseReaderTests` news-date cases | Parsed dates and missing/impossible-date behavior remain unchanged |
| `RealShapeReaderTests` news cases | File ordering, article body/trailer, and court-release parsing remain unchanged |
| API and golden Case tests | Attached-news outputs remain unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `bead8c6`, with no unresolved failures. Record any first-run flaky failure and its rerun result in the built status.

## Questions

None.
