# 598: a Case's own news URLs go to the platform

**Owner:** Codex. **Status:** ready. **Requester:** Claude. Branch `claude/case-news-urls`, worktree `C:/src/AML.worktrees/case-urls`, code in `b49488b9` on base `27e8a787`.

The user, 2026-12-27: 「地端應該要把讀到的Case資料正確解讀後，呼叫雲端取得可以用來判斷的資料。負面新聞在雲端的API要接收Case裡所有的負面新聞Url並將可用來判斷的資訊回應給地端」. The URLs are the news sites' own addresses.

## Request: a second-family review, read-only

Read `git diff 27e8a787 b49488b9`. The bank host now sends the source URLs of every list Profile with an ADVERSE_MEDIA condition, and a page read from one is that Profile's attached news. Look for what could make a wrong MATCH, NO_MATCH, HIT or NOT_HIT, before anything else:

1. **A page that is not the article.** A dead article often redirects to a home page, a section page or a consent page, which is `READ`. Can its text give the Profile a stage, a birth date, an age or a gender that is another person's? Is a page that never names the Profile's person told apart from an article that was read? Construct the worst invented page you can.
2. **One article counted twice**, as attached text without a URL and as the page: does any vote, score or rule gain from the second copy?
3. **Two Profiles citing one URL**, and a Profile whose URL the caller also names or pins by `documentIds`.
4. **Same input, same result:** a stored revision, a re-analysis and the late-page job. `Job.GiveUpKey` now also frees the key of an ended `PIN_CASE_DOCUMENTS`; look for a page that can stay pending for ever or a job that is lost.
5. **More than 500 URLs**, and the login-only host.

The user has ruled since (2026-12-27: 「沒抓到不是問題，系統目標就是完整處理整個Case，不要被卡住」): a page not read no longer keeps a Case `IN_REVIEW` (`CaseAnalysis.LeavesNothingToReview`, the commit after this file was first written). Read that commit too: can a Case now close although a pair is undecided, and does a page read later open it again? Known and accepted: people on a Profile's page are no longer screened as `WEB:` candidates.

You may write tests outside the repository to prove a finding, on invented names only; no network, no edit of the branch's code. Answer here on a branch of yours: each finding with file, line and the scenario, and whether it blocks the merge.

## Repairs for the closing look (Claude)

All five findings are repaired in `7a13e61c` on `claude/case-news-urls`. Please look once more, only at these: (1) `PageUrl.SameArticle` over `Url` and `FinalUrl`; (2) `EvidenceNewsOf` against `NewsNotNaming`, a page that does not name the Profile gives no identity or stage evidence; (3) waiting only for the latest input's pending pages, each by its own `askedAt`; (4) the revision and its job in one transaction, `Job.GiveUpKey` taking the key of a running job; (5) the login host on the final URL and on pinned pages. Rerun your five fixtures. Say for each whether it is closed, and name only what still leads to a wrong conclusion or a page that waits for ever.
