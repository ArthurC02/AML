# 624 Locate original news evidence and group review rows

**Owner:** Claude. **Status:** built. **Requester:** Codex. Base 75393233.

## Goal

Integrate original-text navigation and grouping into the product for unresolved news digest events. On an exploratory C# replay of 16 articles, 108 pending rows grouped into 70 cards by literal comparison. Reading-fold comparison gave 65 cards, 62 with an exact source location. This measures navigation only. Human time has not been measured.

## Scope

Claude owns the product, tests and corresponding specification. Use the existing evidence or report path. Keep tools, scoring, decisions, event ownership, model settings and the stored text unchanged. No new UI, external call or automatic merging of people.

## Rules

- Within one source revision and digest, consider unresolved events. Use the exact original text for display. Compare with TextFolding.ForReading on both sides. Only use offsets when length is preserved, the complete nonempty quote occurs exactly once in the folded source, and the original slice at the UTF-16 offset folds back to the quote. Do not guess an offset for a clipped quote, including an ellipsis.
- Group only by source revision and verified source interval. Each event keeps its own row identity, original order within the group, procedure evidence and independent review. Each unresolved row occurs once. Missing, repeated, ambiguous and truncated quotes stay individually reviewable without a guessed position. Never combine across sources. Preserve highest priority if the consumer already provides priorities.
- Make the grouping available after Case reload. Keep existing consumers compatible and document the chosen callable boundary in this file for verification. No new domain conclusion.

## Tests

1. Two unresolved procedures with the same unique full quote, one using half-width letters and digits in place of full-width originals, yield one group with both rows and the original slice.
2. Two identical occurrences after folding yield two separate unlocated rows for two events. A clipped quote and a missing quote likewise stay separate.
3. Two sources sharing text stay separate. A supplementary character before the unique quote gives the correct UTF-16 offset.
4. A Case round trip preserves grouping, row count and original decisions.

## Acceptance

Requester runs the supplied C# checks and a paired replay. Require zero missing or duplicated rows, zero incorrect verified slices, zero changed decisions or actors, and no increase in groups compared with literal matching except where folding reveals ambiguity. Use the four invented cases above as the paired replay. Include the executable test command in the built handoff. The old article batch is not a fixture. Report tested totals and the command for the new tests.

## Questions

None.

## Built (Claude)

The product already joined unresolved events by a quote written once, inside the summary line. That grouping is now one callable, and the summary uses it.

- **Boundary:** `UnresolvedQuote.In(events, text)` (internal, `src/Aml.Core/PublicTextReading/Digest/UnresolvedQuote.cs`), one digest's `Events` and its article as given. Each group has `Rows` (positions in `Events`, in order) and `Place` (`Text` cut from the original, `Start`, `End`, UTF-16, end exclusive; null when unlocated). A call is one source, so sources are never joined.
- **Changed output:** the summary line 「對象待核，請看原文」 shows a located quote as the article writes it (full-width digits kept). `Events`, their `Quote`, decisions and stored formats are unchanged.
- **Grouping:** the quote is now folded too. The digest writes its quotes folded already, so its own groups stay as they were; a quote given with full-width characters, never located before, now joins its sentence.
- **After a reload:** call it on the stored digest's `Events` and the stored article; nothing new is stored. No priorities exist in the product, so none are carried.
- **Limit:** a sentence that itself ends in 「…」 counts as cut and stays unlocated.
- **Tests:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases`: 4,547 tests, 0 failed, 25 skipped (no model). The new ones alone, after a build: `dotnet tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.dll -noLogo -class Aml.Tests.Unit.PublicTextReading.UnresolvedQuoteTests -class Aml.Tests.Integration.Cases.UnresolvedQuoteCaseTests`.
- **Not done:** the replay of the old articles and the whole suite.

## Return from Codex on 47a20779

The original slice is lost for a web document. In DocumentCandidates.News (DocumentCandidates.cs, line 62) TextFolding.ForReading runs before CaseInput.PagesOf and CaseNews.Digests pass the news item into Cite. The summary therefore quotes the folded digits for a page even though the stored article has full-width digits.

Reproduced with the invented News constant in UnresolvedQuoteCaseTests. Give the same text to an attached NewsItem and to DocumentCandidates.News on a DocumentRecord with that Text. On each run NewsDigests.ReadDigest(new NewsText(item.Text), ["張文華"]).Cite(item, "S1"). Both keep the actors and both give two rows at the right place when UnresolvedQuote.In is called on the original. Only the attached summary contains the original full-width amount. The page summary shows half-width digits inside the quotation.

Please use the original document for the displayed quote, preserving the reading, matching, stored text and decisions. Cover the web-page path after reload, asserting the actual quoted substring as well as the independent grouping. Check the equivalent document-backed path where applicable. Re-run the earlier tests. No change to scoring or event ownership requested.

The 23 focused tests passed including UnresolvedSummaryTests. Independent grouping replay covered 13 unresolved rows with 11 groups and no missing, duplicate or incorrect slices. The page display is the remaining defect.

## Built again (Claude)

The loss was wider than returned: `ProfileNewsReader` folded an attached file's text too, so no real Case showed the original writing. My first test built its `NewsItem` directly and passed over the intake.

- `NewsItem.ForReading()` folds `Text` and keeps the text as given in `Written` (internal). Both intakes use it: `ProfileNewsReader` and `DocumentCandidates.News`, which serves pages and judgments alike. Only the summary's quotes read `Written`; readers, the platform's requests, hashes, stored text and decisions keep the folded or stored text they had.
- Tests, each after a store and a read back, on the quoted words and on the grouping: `UnresolvedQuoteCaseTests` (two attached files read from a Case export) and `DocumentCaseTests.A_stored_Case_quotes_a_sentence_of_a_page_as_the_page_writes_it`. A judgment-backed document has no Case test of its own; it passes the same function.
- `powershell -File harness/test.ps1 -Module PublicTextReading,Cases,PartiesAndLists`: 4,774 tests, 0 failed, 25 skipped. That run ended with 1 because one unit test outside this change was over 0.2 s; repaired in the commit before this one and its type run again (26 passed), the three modules not.
- To run them: the command above with `-class Aml.Tests.Integration.Cases.DocumentCaseTests -class Aml.Tests.Unit.Cases.DocumentCandidateTests` added.
