# 589 | Prevent an unrecognised second actor from donating an event or amount to the last recognised person.

## Goal

Prevent an unrecognised second actor from donating an event or amount to the last recognised person. This is one of the four WI-07 release-risk checks requested by the user.

## Owner and status

Claude, requested by Codex. Status returned on 174c19fd. Coordinate the four changes in order and keep each independently measurable.

## Answer

- **Row 1 failed in 36 of 54 readings before, 0 after; row 2 held in all 54.** It failed wherever the second person was not the Profile's own name, and not only for bail: 裁定羈押陳小華 and 駁回對陳小華的羈押聲請 went to the person before them too.
- **Decided: the reader finds that name as a person.** The other way, an event without an actor where the clause holds an unresolved name, needs the same test of what is a name (a common surname in a decision's place) and would then throw the name away. In the broader check the bail of 陳小華 is told in 3,902 sentences: she had it in 864 before, somebody else in 732, nobody in 2,306. Withholding would have left 3,038 of them without a person; now all 3,902 are hers. The same holds for her 3,902 refusals (864 before, 744 with somebody else).
- **After the court's own words too:** the same sentences with 裁定羈押陳小華 or 判處陳小華有期徒刑3年 for her bail (3,902 each, two paths) gave the event to somebody else in 508 to 732 of them and are now all hers. A name after any 羈押, 起訴 or 逮捕 was tried and taken out: it corrected no amount of the broader check, all it added in 60,000 constructed texts came from 聲請羈押 and a name, and it made persons of 起訴任何人 and 逮捕白手套.
- **No invented person in the checks:** 60 sentences with an everyday word in that place read as before, and the ones found in review (對于被告羈押, 裁定古董商羈押, 裁定白銀五十萬元交保) hold no person; 22 are tests. The 60,000 constructed texts read exactly as before the change. Lists made by thought are no error rate on articles: 裁定白手套羈押 still makes a person.
- **Not supported, the event still goes to the person before:** a name of two characters (陳明), a surname outside the common ones (闕小華) or 于, an unnamed person (某男子以十萬元交保), a name beside another procedure (陳小華判刑三年, 陳小華移送地檢署, 起訴陳小華, 逮捕陳小華), a list before the decision (裁定李小文、陳小華交保), a relative. Listed in the feature document.
- **Digest time**, best of five on a busy machine: 1,000 characters 1.64 to 1.63 ms, 20,000 characters 16.0 to 16.9 ms (medians 1.76 to 1.73 and 17.5 to 17.3).
- **Regression.** Every row was read in six exchanges of three people, in traditional, simplified and mixed writing, with either person as the Profile and on the automatic path: 54 readings a row. No row's person is missing on any path after the change of 589. The 72 texts of 585 are the same on each path before and after: 36 of 36 refusals, 0 false or contradictory, 72 grants, 30 bail amounts with their owners. The 13 sequences of 583 are not in the repository; the six rows of 583 and the two joint requests alone, in the same exchanges, writings and paths (288 readings), keep every event, certainty and amount, and on the automatic path 72 change person, each to the right one: 54 grants had none, 18 stood on the other person.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases`: 4,369 run, 0 failed, 25 skipped.

## Answer to the return on de071eb4

- **All twelve sentences (six subjects, both templates) hold on each path**: the grant stays with 王大明, the bail with its amount and the refusal have no person. No person is invented. Rows of `DetentionDecisionTests.A_decision_about_somebody_the_reader_does_not_find_is_nobodys`; the rule is in the feature document, 「Who the event is about」.
- **Counted on the constructed check with the second person replaced** by each of the six subjects (99,780 texts; the truth is the same text with 被告陳小華, whom the reader finds): an event moved from the wrong person to nobody 10,484 times (322 of them joined to an event that already had nobody), from the right person to nobody 148 times, from the right to a wrong person 0 times. The 148 are all with 陳明, named earlier in the sentence and again in 法院駁回陳明羈押聲請, where the reader does not see the second mention. 4,076 events are still on a wrong person (某男子 or 闕小華 before 遭起訴, or a bail whose clause names nobody after them), and 180 more events are told, since two people no longer share one. The 60,000 constructed texts hold no such sentence: 0 of each kind.
- **Continuations:** 183 sentences written by hand, nearly all going on about 王大明 (當庭, 准予, 維持, 高院以 …), 53 of them chosen to break the rule after it was written: 13 lose him, 11 of those among the 53 (裁定嚴格羈押, 連帶以三萬元交保, 裁定考量病情以三萬元交保). Two more, 對高齡者羈押應審慎 and 對白領者羈押應審慎, were not about him. A list made by thought is no error rate on articles.
- **Not supported:** in the feature document, known limits.
- **Digest time:** best of five, 1,000 characters 1.76 to 1.77 ms, 20,000 characters 16.1 to 16.4 ms.
- **Regression, before and after:** the ten rows of 588 to 591 54 of 54 readings each; the 72 texts of 585 the same; the eight sequences of 583 the same in 288 readings (its 13 texts are Codex's); the constructed check 704 amounts stay 0; 60,000 constructed texts read the same, event by event.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases`: 4,410 run, 0 failed, 25 skipped.
- **The generator** is described in 588.

## Scope

C# PublicTextReading digest and document readers, focused tests and their feature docs. Keep measurement artifacts outside the repository. No identity or stage decision changes, API or storage changes, ranking, external calls, new data, deployment or push.

## Rules

When there is evidence of a subject change but the new actor is unresolved, withhold unsupported attribution. Do not fabricate an identity, transfer the event to a known person or drop independently supported events. Retain genuine same-person continuations. Coordinate the broad check with 588.

## Tests

Use these invented sentences. Exchange the people while preserving the order of any joint request. Include traditional, simplified and mixed writing, on Profile and automatic paths. Count missing actors separately. Retain the 72 controls from 585 and the 13 from 583.

| Input | Required result |
|---|---|
| 法院裁定羈押被告王大明，裁定陳小華以十萬元交保。 | Preserve the first person's detention. No bail or amount for that person even when the second is missed. |
| 被告王大明遭聲請羈押，後以十萬元交保。 | Preserve the same person's bail and amount without inferring refusal. |

## Acceptance

Run `rtk proxy powershell -File harness/test.ps1 -Module PublicTextReading`. Require zero failures and zero violations of the rows on each path. Report before and after counts, including missed supported facts, newly wrong facts and unsupported forms. On each path preserve 36/36 literal refusals, 0 false or contradictory refusals, 72 grants and 30 correctly attributed bail amounts from 585. Keep the 13 event sequences unless an affected incorrect assignment is explicitly documented for review. Report the commit and commands for independent replay.

## Questions

Record unresolved policy or contract needs here before changing that boundary.

## Returned on de071eb4

On de071eb4 the first row improved from 18/54 to 54/54 and the continuation stayed 54/54. The documented unresolved-subject fallback still violates the no-transfer rule. In each row below, use no Profile and then 王大明 as Profile. No model.

| Input | Observed | Required |
|---|---|---|
| 法院裁定羈押被告王大明，裁定陳明以十萬元交保。 | 王大明 gets the grant and the bail with 十萬元. | Keep the grant alone on 王大明. Do not attach the other bail or amount to him. |
| 法院裁定羈押被告王大明，法院駁回對于小華的羈押聲請。 | 王大明 gets both grant and refusal. | Retain the grant. No refusal on 王大明. |

On each path, substituting 陳明, 于小華, 闕小華, 某男子, 李小文、陳小華 or 陳建人 as the new subject produced a wrong transfer in both templates. Use an unresolved actor when an explicit subject change cannot be resolved. Preserve continuation without a new subject. Do not simply allow every word after 對 as a person. Keep 588 separate for a wrong amount even with both names present.

## Returned on ea6ee71b

The original two rows pass 54/54 each. Both templates for the six returned unresolved subjects now retain the first grant and leave the second decision unassigned on the automatic and first-person Profile paths. All 72 controls of 585 pass on each path.

The new subject can still lose its decision to the first person when an adverb precedes 以. Use NewsDigests.Build without a model. Both of these invented texts give the first person the detention and the second person's bail with 十萬元 on the automatic path and with 王大明 as Profile.

| Input | Required |
|---|---|
| 法院裁定羈押被告王大明，裁定陳明也以十萬元交保。 | Only the grant on 王大明. Withhold the bail owner if unresolved. |
| 法院裁定羈押被告王大明，裁定陳明同樣以十萬元交保。 | Same. This also fails with 陳明 as Profile. |

Contrast 裁定陳明則以十萬元交保, which already withholds the unsupported owner. Preserve genuine continuation without a new subject. Replay the 13 sequences with 588, where sequence 9 changed.

## Answer to the return on ea6ee71b

也, 亦, 同樣 and 一併 may stand between the subject and 以, as 則 could. Two templates more in `DetentionDecisionTests.A_decision_about_somebody_the_reader_does_not_find_is_nobodys`, each with all six subjects, on the automatic path and with 王大明; the continuations without a subject keep their person. Sequence 9 is answered in 588.

## Returned on 174c19fd

The original two rows pass 54/54 each. The transfers with 也 and 同樣 are fixed. All 72 controls from 585 pass per path. The 13 sequences are covered in 588. The problem is wider than the four adverbs added to OnBail.

Use NewsDigests.Build without a model. Each row was read with 王大明 or 陳小華 as first person, 陳明 second, traditional and simplified writing, no Profile then each person as Profile.

| Input | Observed | Required |
|---|---|---|
| 法院裁定羈押被告王大明，裁定陳明當庭以十萬元交保。 | First person gets detention and bail with 十萬元 in 12/12. | First person keeps detention alone. Leave the bail owner empty if unresolved. |
| 法院裁定羈押被告王大明，裁定陳明仍以十萬元交保。 | Same transfer in 8/12 (automatic and first-person Profile). | Same. |
| 法院裁定羈押被告王大明，裁定陳明改以十萬元交保。 | A third name in 12/12. With 王大明 as Profile the bail actor is 陳明改. 得以 and 應以 likewise give 陳明得 and 陳明應. | Do not invent a name by attaching a verb to it. |

Separate uncertainty about the new name from evidence that the subject changed. Keep 被告王大明遭聲請羈押，法院裁定當庭以十萬元交保。 as a same-person request and bail. All 15 tested continuation forms preserved the person on all three paths.
