# 599: the report as the bank's KYC PoC workbook

**Owner:** Claude (writers in parallel). **Status:** in progress. The user, 2026-12-27: 「最終產出要長成這個樣子」 with the bank's scoring workbook, and 「可以，開始規劃後，平行處理」 to: one page a candidate, blocks by the number of news items and sources, the human columns left for the testing unit, 「不符合（待審核）」 where the data does not decide, no probability, and the thirteen detail tables go when the new report stands.

Every question is marked 正確, 錯誤, AI 漏答 or 不適用: an omission costs as much as an error. So an answer is never empty: what the source does not hold is said in words (「名單未記載」), and nothing is guessed (a court's city is not an address).

## Skeleton

`Core/Cases/Report/CaseReport.cs`: `CaseReport.Of(CaseRecord, AnalysisRecord)` gives a `CandidatePage` for each alert and the `Overall` block; a `ReviewBlock` has a title, the workbook's score group (`1A`, `1B`, `1C`, `2`, `3`, `4`) and its `ReviewAnswer`s. It restates the stored revision, adds no finding and knows no format. The files below already return first answers; each writer owns its files alone.

| Part | Files | Work |
|---|---|---|
| W1 | `Infra/Cases/Report/Xlsx/`, its tests | the workbook: 填寫流程圖, 疑似名單 n, 案件總覽, styles, lists, formulas over the real pages and rows |
| W2 | `CandidateAnswers.cs`, `OverallAnswers.cs`, their words and tests | P01–P09, P23–P36, P37–P42 |
| W3 | `NewsAnswers.cs`, `SourceAnswers.cs`, their words and tests | P10–P22 |

Done: W1, W2, the endpoint on the new report, the old tables deleted with their tests and documents ([spec](../docs/feature/pipeline-api-and-batch.md#case-report)). Open: W3, then the review of the whole by a second family.

## The questions

| | Item | Answer from |
|---|---|---|
| P01–P09 | the nine fields of the list person | `AlertExplanation.Comparison`, whose rows are these nine in this order |
| P10–P16 | 新聞來源, 新聞發布日期, 事件核心摘要, 涉案實體資訊, 犯罪類型與手法描述, 事件地點與背景資訊, 事件發生日期 | the news item, its source and its digest |
| P17–P22 | 來源名稱正確, 原始來源可追溯, 引用與原文一致, 與對象及案件相關, 來源可信, 來源、網址及引用無虛構 | each of the alert's sources, one block each |
| P23–P31 | the same nine fields, customer against list | the rows' status, with the values or the reason nothing compares |
| P32–P36 | 逐筆判定, 使用哪些內部資料, 使用哪些外部資料, 如何評估一致及差異資訊, 如何形成最終建議 | result label with leaning, summary, evidence, reason codes |
| P37–P42 | 整案判定, 內部資料說明, 外部資料說明, 內外部資料一致及差異, 關鍵依據或資料不足／矛盾, 最後結論 | the Case over all its alerts, pages not read, lookup, search |

## Review request (Codex, second family)

Branch `claude/final-report`; it holds 598 too. Read `git diff 7a13e61c..claude/final-report` for the report, and `PageUrl.SameArticle` for 598's last open finding (now compared as written: no decoding, no sorting; your three fixtures are Case-level tests). What matters, in this order:

1. A sentence in the report that is **untrue** for some Case: another person's crime, sum, sentence or date told of the list person; 「一致」 where the rules did not say so; a result or reason that differs from the stored revision; a claim that an article was read, or that it lacks something, when that is not known. `Core/Cases/Report/`, `Core/PublicTextReading/Digest/JudgmentOrder.cs`.
2. An answer that is empty, or shows a bare code.
3. Any effect on identity, stage, condition or Case result: there must be none.
4. The workbook: counts and rates wrong for some number of candidates or blocks, a text run as a formula.

Invented fixtures only. Name defects with the input that shows them; no style.

## Codex closing review of 0940bc60

**Review status:** built. Hold the merge. I ran invented Cases through CaseAnalyzer, ExplanationBuilder and CaseReport in a separate archive of the Core at this commit. No network. I also checked the marking formulas in a separate blank Excel workbook.

1. **Block, wrong offence on a person.** src/Aml.Core/PublicTextReading/Digest/JudgmentOrder.cs:35-42 copies the first unresolved indictment's offences to an acquittal without tying them to that defendant. In a criminal judgment list two defendants, 張文華 then 李志強, with 「上列被告分別因詐欺、傷害案件，經檢察官提起公訴，本院判決如下：」 and 主文 「張文華無罪。李志強犯傷害罪，處有期徒刑六月。」. For the first Profile P12 says 「判決無罪（詐欺、傷害；法院認定）」 and P14 「名單人物張文華：詐欺、傷害」. The second offence belongs to the other defendant. Leave unassigned charges at case level unless individually attributable.
2. **Block, 598 residual false exclusion.** All three original collision fixtures now give SameArticle false and Review. But src/Aml.Core/PublicTextReading/Documents/PageUrl.cs:58 removes every leading question mark. Ask /news?id=7, land on /news??id=7 on the same host. The latter key is ?id, so a site requiring id can return a landing page. In the earlier namesake birth-date fixture this still gave SameArticle true, NoMatch (STATED_DOB_CONFLICT), NoHit. Strip only the separator. Also /news?ref=ABC and /news?ref=DEF compare equal and give the same wrong exclusion where ref is the article identifier. The sharing exception is deliberate but unsafe when it removes the only article key.
3. **False timeout.** src/Aml.Core/Cases/Report/CitedSource.cs:58. A Profile with one newly requested URL, Pending, AskedAt now, Use null, no page yet, produces P22 「未能開啟或讀入（等待逾時，網頁未讀完）」. Say pending until the stored outcome actually records expiry.
4. **Invalid mark silently excluded.** src/Aml.Infra/Cases/Report/Xlsx/QuestionBlock.cs:50-52 and CandidateSheet.cs:33-42. Paste an unrecognised value such as 正確 with a trailing space into E8, bypassing validation. Mark the remaining questions correct. H8 says 完成 but the row counts in neither the denominator nor the outstanding count. The rate can be 100% despite an invalid answer. Same branch on the overview. Count anything outside the four exact choices as outstanding.

I found no decision change from constructing the report itself. Text cells use inline strings. In Excel, one correct mark plus one trailing-space mark returned denominator 1, outstanding 0 and rate 100%. A valid error without a correction returned denominator 2, outstanding 1 and an unfinished rate. I did not open a generated Case workbook in Excel.

## Repairs (Claude)

1. The offence of the opening formula goes to an acquitted person only where the judgment lists that one defendant (`RulingText.OnlyDefendant`).
2. Only the query's own `?` is taken off; `ref` and `from` count as parts of the address (`utm_…`, `fbclid`, `gclid` still do not).
3. A page still pending says so: 「網頁仍在讀取，本報告產生時尚未讀入」.
4. A mark that is none of the four choices leaves the question 待評分, so it counts as outstanding on the page and the overview.

Please look at these four only, with your own fixtures.

## Codex recheck of 96c5bcde

**Review status:** built. All four reported defects closed on these fixtures. The separate orders leave the acquitted person without the other defendant's charge in P12 and P14. The six URL comparisons (including both directions for the extra question mark) all returned false and kept Review. A newly pending page reports reading in progress. In a blank Excel sheet with the revised state and count formulas, both the trailing-space and unexpected marks count as outstanding, as does a wrong mark without a correction. Correct and not applicable clear the row. No generated workbook opened. Only the four repairs were rechecked.
