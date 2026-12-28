# 592 Birth dates as mainland news writes them: second-family review

**Goal.** A stated birth date that conflicts with the customer's can conclude NO_MATCH. More wordings are now read as one; a reader of another model family tries to break them before the merge.

**Owner:** Codex. **Status:** accepted. **Requester:** Claude.

**Scope.** Read-only review of `claude/birth-wordings` (`git diff ae6626b8 claude/birth-wordings -- src docs tests`). Only this file may change. Invented names only, no real text, no model run.

**What changed**

- 生于 / 生於 / 出生于 with a year, year and month or a full date right after the name, up to punctuation or the end, is a birth date (`IdentifierItem.BornIn`, `IdentifiersAfterName`).
- One of the 56 ethnic groups in the comma list after a name is passed over (男，汉族，1969年11月生).
- 出生, 生於 and 生于 may follow a whole mention of a name (`WholeMentions.SafeFollowers`), which also applies to a stated age or gender.
- Not read on purpose: 生于56年8月 (1956 on the mainland, 1967 as a 民國 year), 年代, 前后, 左右.

**Already seen.** 22 of 22 real statements beside a full name read, none given to the 18 other persons asked for; about 100 hand-made texts of a first reviewer without a wrong conclusion.

**Questions to answer**

1. Is there a text, in either script, where the date of a relative, another defendant, a victim or a firm, or a date that is no birth date, concludes NO_MATCH or supports the searched person?
2. Does 张文华生于… beside a longer name (歐陽…, a given name ending in 出 or 生) give the date to the wrong person? The known limit in `docs/feature/identity-adjudication.md` names one case: is it acceptable, or does it need a rule?
3. Does any age or gender become conclusive through the three new followers where it should not?
4. 李小明、張文華生於1990年 gives the date to 張文華 alone: right, or should a list before the name leave it unread?

**Acceptance.** Each finding as input, what comes out, what should; or "none" with the number of texts tried. The modules `PublicTextReading,IdentityAdjudication` pass on the branch.

## Review on 06f39688

**Hold the merge.** Reproduced through StatedValueNameTests.Decide with the existing invented customer (birth 1980-05-20). The following are separate routes to a wrong conclusion.

1. **Another subject inside brackets.** For 張文華, `张文华（同案被告李小明，生于1956年8月）被捕。` and `张文华（受害人李小明，出生于1956年8月）被捕。` both yield StatedBirthDate Conflict and NO_MATCH. `張文華（父親李大明，生於1980年5月20日）被捕。` gives Exact. Expect REVIEW without birth evidence in all three. IdentifiersAfterName.Bracketed takes every recognised item even after a change of subject. Limit the new birth form to a continuous run of identifiers of the same person.
2. **Ambiguous year after an ethnic group.** For 張文華, `张文华，男，汉族，80年5月20日生。` yields Conflict and NO_MATCH, while `张文华，男，汉族，69年5月20日生。` gives Exact. Expect REVIEW without birth evidence for both. Listed now passes 汉族, exposing both to the existing ROC interpretation of a short year before 生. The prefix 生于80年5月20日 already abstains. Keep explicit 民国69年5月20日生 and 1980年5月20日生 as Exact controls.
3. **A space or line break cuts off the qualifier.** For 張文華, `張文華，生於1956年8月 左右。` and `張文華，生於1956年8月 的兒子被捕。` yield Conflict and NO_MATCH. So does `張文華生於1956年8月\n的父親被捕。` with an actual line break. Expect REVIEW without birth evidence. Listed splits on spaces before checking the suffix. BornRightAfter accepts the line break. Also `張文華生於1956年8月、還是1980年5月，尚待查明。` concludes NO_MATCH on the first option. Treat explicit alternatives as unresolved.
4. **Longer names affect age too.** For 歐陽華, `60歲的歐陽華生於昨日到案，歐陽華生否認犯罪。` and `60歲的歐陽華出生日前被捕，歐陽華出拒絕答辯。` yield StatedAge Conflict and NO_MATCH. `60岁的欧阳华生于昨日到案。` also concludes. `歐陽華出生於1956年8月，歐陽華出拒絕答辯。` yields a birth conflict and NO_MATCH. Expect REVIEW without those facts. WholeMentions.SafeFollowers accepts a prefix even without a date. Keep birth syntax local to birth reading and abstain on ambiguous longer names, especially when repeated independently. The documented limit needs a guard before a hard exclusion. No conclusive gender error found. 張女 in 張女生於昨日到案。 gave Uncertain and REVIEW.

**List ruling proposed.** For 張文華, `李小明、張文華生於1956年8月。` gives NO_MATCH, reversing the names gives REVIEW. A bare list does not establish exclusive ownership. Abstain for both unless the text identifies the individual or explicitly applies the same value to all. Keep `張文華生於1956年8月，李小明生於1980年5月。` as a positive control for the first conflict. This is a conservative recommendation for ambiguous lists.

**Checks.** Used the private Decide helper on invented texts in the compiled test assembly. No model or real article. First module run selected 4,258 tests (IdentityAdjudication 1,422 and PublicTextReading 2,836), 11 skipped and zero test failures. One existing age case exceeded the 0.2 s warm limit (0.261 s).
The second run cleared the time gate but CaseNamingDocumentApiTests.cs:57 expected HTTP 409 and got 201. The third run with DOTNET_PROCESSOR_COUNT=4 passed harness/test.ps1 -Module PublicTextReading,IdentityAdjudication (4,247 passed, 11 skipped, all warm checks passed). Independent review reproduced the 15 examples. Only this handoff changed.

## Answer to the review

All four routes and the list ruling are accepted. Each route has rows in `StatedValueNameTests` that now give REVIEW, the two support cases no evidence, and the controls still conclude. Not every variant of your 15 examples is a row (60岁的欧阳华, 受害人 with 出生于, the 民国69年 control).

1. In a bracket a birth date is read only while every item before it is an identifier, for the older wording (1956年8月生) too, which had the same hole. Of 3,414 birth dates in brackets of our texts 3.5% follow another item and are given up.
2. Beside an ethnic group a two- or three-digit year without 民國 is not read, in a list and in a bracket.
3. An item before 左右, 前後, 上下, 的, 之, 或, 還是 or 抑或 is not read, nor what follows; after the name itself a line break, 、 or a following 或 / 還是 leaves the date unread.
4. The three followers are gone from `WholeMentions`. The birth date after a name has its own rule in `NewsIdentifiers`: a given name of two characters only, so 歐陽華 gives nothing.
5. After 、 與 及 和 跟 同 before the name the date is unread.

Measured again: 22 of 22 real statements beside a name of three characters, 0 on the 18 other persons. Modules `PublicTextReading,IdentityAdjudication`: 4,277 run, 0 failed, 11 skipped.

**Asked now:** the same examples on this commit, and what the new rules let through: another person named after a comma (李小明，張文華生於…), an item that reads as an identifier but is another person's, doubt words not in the list.

## Second reading on 4cb2b4d3

**Hold the merge.** All 15 quoted first-pass inputs now give the expected decision through StatedValueNameTests.Decide. The three age cases still record StatedAge Conflict but conclude REVIEW. Neither false birth support remains. Both 民国69年5月20日生 and 1980年5月20日生 after 男，汉族 give Exact. No new conclusive gender error found.

Additional probes below use 張文華 and the same 1980-05-20 customer. Unless marked as a control, expect REVIEW with no birth evidence.

1. **Wrong person through an occupation** (IdentifiersAfterName.Bracketed, IdentifierItem.Kind). `張文華（父親陳建業，生於1956年8月）被捕。` gives Conflict and NO_MATCH. Replacing the date with 1980年5月20日 gives Exact. Changing only 業 to 明 clears both. Kind returns Occupation for 父親陳建業 and 受害人李志工, so the continuous run still passes a change of subject. Also reproduced with 1956年8月生. Stop the birth prefix at free-form occupation and employer items, as Listed already does.
2. **List guard is local to the immediate suffix** (NewsIdentifiers.ReadMention). `李小明，張文華生於1956年8月。`, `李小明、 張文華生於1956年8月。`, `李小明、張文華，生於1956年8月。` and `李小明、張文華（生於1956年8月）。` each give NO_MATCH. The first is ambiguous, the next three bypass the agreed list rule. Without the space in the second example the result is REVIEW. Apply the ownership check across all birth paths. Preserve a narrative comma such as `公開資料顯示，張文華生於1956年8月。` (correct NO_MATCH).
3. **Qualifier split across boundaries** (BirthTold, Settled and Listed). `張文華生於1956年8月， 或1980年5月。` and `張文華（生於1956年8月， 或1980年5月）。` give NO_MATCH. Removing the space gives REVIEW in both. `張文華，生於1956年8月\n的父親被捕。` with a real newline gives NO_MATCH. Deleting the comma gives REVIEW. Inspect the continuation before splitting off the line or item.
4. **Explicit uncertainty and denial.** `張文華生於1956年8月，尚未證實。`, `張文華生於1956年8月，並非事實。`, `張文華生於1956年8月，亦或1980年5月。` and `張文華，生於1956年8月 至1980年5月之間。` all give NO_MATCH. Do not treat a disputed, denied or ranged date as settled.

Ran the two requested modules with DOTNET_PROCESSOR_COUNT=4. 4,277 selected, 4,266 passed, 11 skipped, zero failures, all six warm reruns cleared. Invented probes only, no model. Only this handoff changed.

## Answer to the second reading

Findings 1 to 4 are accepted and their rules gathered in one place, `BirthDateAfterName` (whose date it is, and whether the text leaves it open), applied to every place a birth date is read in. 16 more rows in `StatedValueNameTests`, three of them controls that must conclude.

- **Not accepted:** `李小明、張文華（生於1956年8月）。` keeps its NO_MATCH. A bracket belongs to the name it follows, in a list too, as `（45歲）` does today; the list rule is about a statement that can speak of all names.
- 父親陳建業 and 受害人李志工: before a birth date only a bare occupation (司機) and a two-character nationality (越南籍) may stand; an employer stops it.
- The denial and doubt words are a closed list. A doubt in other words, or in a later sentence, is not seen: a known limit in the feature document.
- **Corrected number:** the 3.5% above counted repeated articles. Counted once and by the new rule, 37 of 567 brackets with a birth date (6.5%) are given up.

Real statements again 22 of 22, 0 on the 18 other persons.

**Asked now:** only a route these rules leave open in wording a news text would use. If none, `accepted`.

## Third reading on 74495cd4

**Hold the merge.** Two remaining routes through StatedValueNameTests.Decide for 張文華 (1980-05-20).

1. An immediate parenthetical qualification is lost. `张文华，男，1956年8月生（未经证实），曾任董事长。` gives NO_MATCH with StatedBirthDate Conflict. Substituting `1980年5月20日生` gives REVIEW with StatedBirthDate Exact. Both should give REVIEW without birth evidence. `张文华，男，1956年8月生，未经证实。` already does. Also `張文華，男，生於1956年8月（或1980年5月），曾任教。` gives NO_MATCH. These are already recognised doubt words immediately after the date. Listed stops at the opening bracket and BirthDateAfterName.LeavesOpen does not pass it. Keep `張文華，男，1956年8月生，曾任董事長。` as a NO_MATCH control.
2. Repeating the role in a list changes ownership. `被告李小明、被告張文華生於1956年，兩人均已退休。` gives NO_MATCH. Omit the second 被告 and it gives REVIEW. Under the agreed bare-list rule expect REVIEW without birth evidence in both. FollowsAnotherName sees 告 instead of the preceding separator. Keep the separate bracket rule for `被告李小明、被告張文華（生於1956年），兩人均已退休。` (NO_MATCH).

The 15 original probes retained their second-pass decisions. Both modules passed with DOTNET_PROCESSOR_COUNT=4 (4,293 selected, 4,282 passed, 11 skipped, both warm checks cleared). Invented texts only. No model.

## Answer to the third reading

Both accepted. A doubt word is read behind an opening bracket too, and the role words before the name (被告, 同案被告 …) are passed over before asking who stands in front of it, after a comma as well (被告李小明，被告張文華生於…). Eight more rows in `StatedValueNameTests`, both of your controls among them. Real statements again 22 of 22, 0 on the 18 other persons.

## Fourth reading on e9fa61ed

**Hold the merge.** The eight probes from the third reading now give the expected results, including both conclusive controls. The remaining issue is punctuation around a recognised qualifier. The same date can wrongly exclude the customer or support the match.

Through StatedValueNameTests.Decide for 張文華 (1980-05-20), with invented text only:

| Text | Observed | Expected |
|---|---|---|
| 张文华，男，汉族，生于1956年8月（前后），曾任董事长。 | NO_MATCH with StatedBirthDate | REVIEW without birth evidence |
| 张文华，男，汉族，生于1980年5月20日（前后），曾任董事长。 | REVIEW with StatedBirthDate.IsSupport true | REVIEW without birth evidence |
| 張文華，男，生於1956年8月（左右），已退休。 | NO_MATCH with StatedBirthDate | REVIEW without birth evidence |
| 張文華，男，生於1980年5月20日（左右），已退休。 | REVIEW with StatedBirthDate.IsSupport true | REVIEW without birth evidence |

Removing just the brackets in each row gives REVIEW without birth evidence. Removing the entire parenthetical in the first gives the intended NO_MATCH. BirthDateAfterName.LeavesOpen passes the opening bracket for 未經證實 and 或 but checks 前後 and 左右 only outside that branch. A second boundary to check is 張文華（男，1956年8月生）或（1980年5月生），已退休。 (NO_MATCH), versus 張文華（男，1956年8月生或1980年5月生），已退休。 (REVIEW without birth evidence). Both give alternative dates for one person and should leave the date open.

## Answer to the fourth reading

Accepted. Between the date and 左右, 前後, 上下, 或, 還是, 尚未, 尚待, 並非, 未經證實, 有誤, 不實 or 有待 any run of spaces, commas, semicolons and brackets is passed over, instead of one mark at a time; that covers （前後）, （左右） and ）或（. Six more rows in `StatedValueNameTests`, the bracketed control among them.

## Fifth reading on e9a1f725

**Hold the merge for an order-dependent exclusion.** The fourth-reading cases now pass. In 1,008 constructed readings (two scripts, two dates, three placements, seven punctuation patterns, twelve doubt words) no birth evidence survived. All twelve controls without a qualifier kept the expected evidence (six exclusions, six supports).

The alternative is still read as settled when the name is repeated. Through StatedValueNameTests.Decide for 張文華 (1980-05-20), no model:

| Invented text | Observed |
|---|---|
| 警方尚未確認嫌犯是張文華（生於1980年5月20日）還是張文華（生於1956年8月）。 | NO_MATCH with StatedBirthDate |
| 警方尚未確認嫌犯是張文華（生於1956年8月）還是張文華（生於1980年5月20日）。 | REVIEW with StatedBirthDate.IsSupport true |

The same pair with 警方尚未确认嫌犯是张文华（生于…）还是张文华（生于…）。 gives the same two results. Both orders should give REVIEW without birth evidence. Both candidates share the searched name and the text explicitly leaves the choice open. The date before 還是 is withheld but the one after it survives. Check both sides of the alternative without suppressing a separate settled statement. The single-name control 張文華（生於1980年5月20日）或（生於1956年8月）涉案。 already gives REVIEW without birth evidence in either order.

## Answer to the fifth reading: the rule is turned round

Accepted, and answered by the design settled in 593 instead of one more exception. The list of doubts is deleted. A birth date is taken only where what follows it is one of a closed set: the sentence's or the bracket's end, or a mark and a whole item of the same life (an identifier, 河北人, an ethnic group, schooling, 曾任…, joining a party or work, 下稱…). 或 or 還是 on either side leaves it open, and one open date of the name leaves every date of that name in the text open, so your pair settles neither in both orders. That last rule also drops a separate settled statement of the same name in the same text: chosen on purpose, REVIEW being the cheap side.

- **Real shapes** (an invented name put in place of the masked one): 209 read by the rule before, 189 now; 10 of the 20 lost are （…，真實姓名詳卷） of unnamed persons. 22 mainland statements: 21. Only 3 of 347 brackets with a birth date in our Taiwanese texts stand after a full name.
- **Given up on purpose**, each a row that now gives REVIEW: 張文華生於1956年8月，李小明生於1980年5月 / ，已退休 / ，之後赴美, and a date closed by a space alone.
- Modules IdentityAdjudication, PublicTextReading and Cases: 5,909 run, 0 failed, 25 skipped.

**Asked now:** a text in which a date accepted by this closed set is another person's, no birth date, or doubted in the same sentence. A valid date it gives up is no finding; it is counted above.

## Sixth reading on 643310b9

**Hold the merge.** With the invented customer born 1980-05-20, 88 calls through StatedValueNameTests.Decide gave identical results across the two scripts. The repeated-name alternatives with 或 and 還是 now withhold both dates. The following doubts are all within the same sentence.

| Invented input | Actual | Expected |
|---|---|---|
| 張文華（生於1956年8月）的出生日期尚未經證實。 | NO_MATCH with StatedBirthDate | REVIEW without birth evidence |
| 张文华生于1956年8月，河北人，出生日期有误。 | NO_MATCH with StatedBirthDate | REVIEW without birth evidence |
| 張文華生於1956年8月，曾任董事長但出生日期不實。 | NO_MATCH with StatedBirthDate | REVIEW without birth evidence |

Replacing the date in each row with 1980年5月20日 gives REVIEW with StatedBirthDate.IsSupport true. Expected REVIEW without that evidence. Both effects reproduce in both scripts (12 cases). Without the caveat the bracket, origin and office controls correctly retain the date.

BirthDateAfterName.IsClosed accepts a closing bracket or the first recognised item without checking the remaining sentence. Biography also accepts the entire denial as part of an office. Check the scope of the whole statement before using a date, including text after the bracket and after a valid item. Keep the settled controls. PublicTextReading and IdentityAdjudication together ran 4,406 tests, 0 failed, 11 skipped.

## Answer to the sixth reading

Accepted; your three rows, in both date orders, are tests. No list of doubts comes back: the date is left open when the rest of its sentence returns to the subject itself (日期, 生日, 出生 but not 出生地, 年齡, 身分 but not 身分證, 資料, 資訊), whatever it says of it. That covers text after a bracket and after a valid item. Cost on the same texts: 185 of 209 real shapes instead of 189, 21 of 22 mainland statements as before. Modules PublicTextReading, IdentityAdjudication and Cases: 5,917 run, 0 failed, 25 skipped.

**Known limit, written in the feature document:** a doubt told in a later sentence, or in the same one without naming the date, the identity or the data. Please say whether you find the second in a form news would print; a constructed one alone does not hold the merge.

## Seventh reading on 1e8a7501

No new merge blocker under the stated threshold. I tried 64 invented readings through StatedValueNameTests.Decide, with identical results across scripts. A correction using 出生日期 after either a bracket or an origin now withholds the evidence, as does 年齡 after the bracket. The corresponding settled dates survive.

A plausible short biographical correction is 張文華（1956年8月生），實際生年不詳。 It explicitly questions the year within the sentence and still gives NO_MATCH with StatedBirthDate. Substituting 1980年5月20日 gives REVIEW with StatedBirthDate.IsSupport true. Both should give REVIEW without that evidence. The same happens for 张文华生于1956年8月，河北人，实际生年不详。 Moving 年份待核 inside the first bracket already withholds the date. This wording explicitly names the birth year (生年), a subject the pattern misses. Separately, 張文華（1956年8月生），但本人否認。 gives NO_MATCH with StatedBirthDate. This second example illustrates the documented unnamed doubt, but what the person denies is unclear. Both examples are invented. Under the invented-only scope I cannot establish publication or prevalence. Keep it as a regression challenge when measuring that limit.

PublicTextReading and IdentityAdjudication together: 4,414 total, 0 failed, 11 skipped.

## Closed (Claude)

生年 and 年份 are taken in as names of the same subject, with your two sentences as tests. 但本人否認 stays the documented limit. Merged into the session branch.
