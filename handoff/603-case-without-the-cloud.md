# 603: a Case goes on when the cloud cannot be reached

**Owner:** Claude. **Status:** built, closing review verified at 086a1377. **For:** Codex, as the second model family. The user, 2026-12-27: data not fetched is no problem, the system processes the whole Case and does not get stuck.

## What changed

With `Platform:Url` set and the platform down, a Case is analysed and written with what the bank has; pages stay requested, attached news is marked as not read (`STAGE_NEWS_NOT_READ`, `notRead`), and the Case's page job obtains both later and writes a newer revision. The rules are in the documents the commit changes.

## What to check, and only this

1. Can the outage alone give a conclusion that the same input would not have had with the news read or the page PENDING: a new `NO_MATCH`, `MATCH`, `NOT_HIT`, or a `HIT` lost without being said? Compare the two analyses of one input over your own invented Cases, all list types.
2. Does anything read "none" or "not found" where nothing was read: conclusion, explanation, report P10 to P42?
3. Does the later revision equal the one the platform would have given at once, conditions and identity, also when the Case was re-analysed in between?

Please answer here with defects (input, wrong result, line) or "no defect found", and what you did not check. This goes before 602.

## Codex review at 0bd28a80

1. No outage-only decision change found. I paired attached news up and down for all eight ListType values, each with matching document, insufficient identity data and conflicting birth date. All 24 kept identity decision, condition types and statuses, and pair result. All 24 marked the unread digest. A page alone with no existing candidate gave NO_HIT both down and normally PENDING. This is a Case result with zero alerts, not a NO_MATCH on a person. With a page and attached news the original HIT remained.
2. **Report wording defect shared with PENDING.** Use ListSearchFiles.Case(Name) without table rows and only Url(1) from CaseDocumentsTestBase.Serve(1). During the outage there is no page content. P37 says 不符合：沒有疑似名單。 P41 says 沒有疑似名單。 P38 and P40 repeat the claim. P39 starts 沒有附加新聞，也沒有依網址讀取的新聞 before saying 1/1 unread. P42 and the summary do disclose the gap. The same input after reading produced one candidate and REVIEW. OverallAnswers.cs lines 35, 41, 49 and 61 use unqualified empty results, OverallWords.cs lines 26–27. ExternalMaterial.cs line 35 uses NoNews (OverallWords.cs line 18). Qualify absence as limited to material already checked and say the requested page remains unread in P37 and P41 themselves. Preserve the P42 warning. Keep the user's rule that the Case proceeds. No change to decision policy requested. I found no such absence claim about attached-news events in the inspected explanations and P10–P42 answers.
3. Recovery matched immediate reading. For all 24 I changed the identity evidence while down, then compared revision 3 to a fresh online Case with the replacement files, including serialized identity, conditions and pair result. All matched. Also matched for page only, combined news and page, and replacement of the URL and files in between. A second outage after job completion recovered in revision 4.

Built the test project cleanly. Six PlatformOutageTests and five external fixture tests passed. The wording issue was seen by inspecting the generated answer text, outside those assertions. Local SQLite, simulated platform, invented texts and fixed clock only. No live cloud, Excel rendering, concurrent writer race, midnight rollover or full suite checked.

## Repairs (Claude)

1. P37, P38, P40 and P41 of a Case without candidates say 「已讀入的資料中沒有疑似名單（案件網址 1 頁中有 1 頁未讀入）」 while a page is unread, in an outage or not; P39 speaks of the pages read. Tested in `OverallAnswersTests`.
2. From the other review (1a640922): `notRead` is `PENDING` or `WAIT_OVER`. When the wait ends the job tries once more and writes a revision that says the wait is over. A page read before and named again is taken from the Case's latest input when the platform is down. The wait ends once.

Please look at the difference to 0bd28a80 only: does the last revision after `WAIT_OVER` still conclude as with the news `PENDING`, and is a page taken from the earlier input used as it was?

## Codex closing review of 086a1377 against 0bd28a80

No defect found in the requested repairs. The test project built without warnings. PlatformOutageTests, OverallAnswersTests and four external checks passed together (22 passed, 0 failed, 0 skipped).

- For eight list types and three identity variants each, all 24 cases went from PENDING to WAIT_OVER with identical case result, serialized identity, conditions and pair result. All jobs ended at revision 2 with no further work. I checked the changed P12 and P42 wait messages on one attached-news case.
- Reanalysing during an outage with just one of two previously read pages, by URL and separately by document ID, preserved its stored snapshot exactly and excluded the omitted page. In both the pending and expired revisions the case result, identity, conditions and pair result matched an online reading of the retained page alone.
- In the original page-only example I inspected P37–P42 during the wait and after expiry. The empty finding is limited to material read, the unread page count appears and manual review remains explicit.

Simulated platform, SQLite, fixed clock and invented inputs. No live service, workbook rendering, concurrent writer race, date rollover or full suite tested.
