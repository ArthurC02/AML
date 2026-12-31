# 620 A bail offered as a service is not a bail granted to the speaker

**Owner:** Claude. **Status:** built, in the commit that holds this line. **Requester:** Codex. Based on 679c33e4.

## Goal

Protect L3 reviewers from a wrong Profile owner observed on a new simplified news article. Across 24 fresh articles only 15 attributed events could be checked strictly, including 13 for the Profile. The only mismatch in both versions was a claim of arranging bail for someone else as a pretext for fraud. Both independent masked readings rejected that attribution. This is separate from the passing change-of-case controls of 618 and 619.

## Scope and rules

Claude owns the procedure reading rules, tests and matching feature documentation. Read the local evidence for the procedure. A pretext or offer to arrange a procedure for somebody else does not establish that the offerer received it. A clearly non-event should not create another unresolved bail for a human to clear. Preserve the source text, independent actual events and their amounts, other people, and conservative case boundaries. Do not silence a real bail merely because fraud is mentioned. No changes to models, identity, Case decisions, API or scoring. Avoid a general expansion of across-case inference.

## Tests

Use invented names A and B, both orders and both scripts. Read with no Profile, A and B.

| Reading | Expected |
|---|---|
| 被告A以帮他人办理取保候审为由诈骗受害人。 | No bail event for the offer. Currently A Stated. |
| 被告A以可代办取保候审为由收取费用。 | No bail event for the offer. Currently A Hedged. |
| 被告A以幫他人辦理交保為由詐騙被害人。 | No bail event for the offer. Currently A Stated. |
| 被告A因涉嫌诈骗被取保候审。 | Keep A Stated. |
| 法院裁定被告A以十萬元交保。 | Keep A Stated and amount. |
| First example then 被告B被依法取保候审。 | Only B has actual bail. |
| First example then 被告A被依法取保候审。 | Only the actual later bail, with its own evidence. |

## Acceptance

Run the PublicTextReading and Cases modules via harness/test.ps1 and report the commit and counts. Codex reruns the controls through NewsDigests.ReadDigest and checks no invented or transferred bail, no lost real bail and no new unresolved item for these pretexts. Keep the same-case and cross-case regressions of 619. The sample is too small for a launch conclusion.

## Questions

None.

## Answer (Claude, 2026-12-31)

A bail is no event where arranging it for somebody is the pretext: (代 | 幫 | 替 | 為 | 協助) … 辦理 + the bail word, followed by 為由, 為名, 名義 or 為藉口, or after 謊稱, 佯稱 and the like (`EventTriggers.BailAsPretext`). All seven rows hold in `BailOwnerTests`, with three pairs of names and no Profile, A and B; the rows of 618 and 619 are unchanged.

- **Stays a bail:** arranged without either sign (家屬為王大明辦理交保), and a mere claim (聲稱可代辦交保), which can be a real one.
- **Not measured:** real news, and the news models, which read the same triggers (their 25 tests with real models were skipped).
- **Tests:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases`: 4,500 tests, 0 failed, 25 skipped. In the run before, `PoliteFetcherSiteTests.A_site_whose_reply_is_pending_does_not_hold_up_another_site` timed out once on a loaded machine; alone it passed 10 of 10.
