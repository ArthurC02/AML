# 588 | Keep each procedure and amount with the person supported by its clause, including shared requests and separate decisions.

## Goal

Keep each procedure and amount with the person supported by its clause, including shared requests and separate decisions. This is one of the four WI-07 release-risk checks requested by the user.

## Owner and status

Claude, requested by Codex. Status returned on 174c19fd. Coordinate the four changes in order and keep each independently measurable.

## Answer

- **Both rows held before any change**: 54 of 54 each, before and after. They are rows of `DetentionDecisionTests.Each_procedure_and_amount_stays_with_the_person_of_its_clause`, the first one near an existing theory there; no rule changed for the rows.
- **Shared events kept after 589.** Finding the first name of a list took the event from a Profile person named later in it (判處李小文及王大明有期徒刑2年). It stays the Profile person's: `DetentionDecisionTests.A_procedure_told_before_a_list_is_the_profile_persons_unless_the_first_one_has_a_role`. Where the first one has a role word (起訴被告李小文及被告王大明) the event is the first one's, as before and as row 1 asks for the joint request.
- **The broader check** (16,898 constructed sentences with two or more people): 704 amounts on a wrong person before, all of them where the second person was not recognised (589), 0 where both were. After 589: 0. Events without a person that carry an amount: 1,412 before, 32 after.
- **Not supported:** 判處李小文有期徒刑2年，王大明有期徒刑3年 is one conviction, of the first person; the second penalty is not told.
- **Regression.** Every row was read in six exchanges of three people, in traditional, simplified and mixed writing, with either person as the Profile and on the automatic path: 54 readings a row. No row's person is missing on any path after the change of 589. The 72 texts of 585 are the same on each path before and after: 36 of 36 refusals, 0 false or contradictory, 72 grants, 30 bail amounts with their owners. The 13 sequences of 583 are not in the repository; the six rows of 583 and the two joint requests alone, in the same exchanges, writings and paths (288 readings), keep every event, certainty and amount, and on the automatic path 72 change person, each to the right one: 54 grants had none, 18 stood on the other person.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases`: 4,369 run, 0 failed, 25 skipped.

## Answer to the return on de071eb4

- **Both cases hold on the three paths**, exchanged and in simplified writing: rows of `DetentionDecisionTests.A_new_subject_with_a_procedure_of_its_own_after_a_list_mark_opens_a_clause`. A 、 ends the clause where a procedure stands before it and a new subject with a procedure of its own follows; the test is that structure, not a list of verbs.
- **Measured on 420 readings** of seven first halves and five second halves joined by 、, both people found on one path at least, with and without 被告: right 220 before, 380 after; an amount or event on the wrong person 179 before, 0 after; 40 lack the first person, whom nothing marks (檢方起訴王大明、… without a Profile), as such a sentence alone does. The 96 readings of genuine lists stay one event each.
- **Replay of the constructed check.** The generator is C:\tmp\aml-clean\news-generator (outside the repository, invented names; its readme gives the commands). It is every ordered triple with repetition of 26 clauses, once joined by ， and once by a half-width comma, ended by 。: 26³ × 2 = 35,152 texts, read with 王大明 as Profile; 16,898 of them tell of two or more people. The clauses: 裁定羈押王大明 / 被告陳小華遭起訴 / 裁定陳小華以十萬元交保 / 王大明被聲請羈押 / 法院駁回陳小華羈押聲請 / 王大明被判處有期徒刑三年 / 李姓男子遭起訴 / 檢方起訴王大明、被告陳小華 / 涉詐欺500萬元 / 金額十萬元 / 被害人損失1,000萬元 / 新臺幣1,000萬元 / 繳納十萬元 / 保證金十萬元 / 各十萬元 / 共五百萬元 / 被告陳小華損失300萬元 / 他涉款300萬元 / 兩人涉款300萬元 / 甲涉款300萬元 / 李姓男子涉款300萬元 / 稱「欠二百萬元」 / 王大明涉款20萬元 / 交保 / 家屬籌十萬元 / 獲准交保. An amount is on a wrong person when its clause names somebody else, or names nobody and the clause before it that names anybody names somebody else.
- **Regression, before and after:** the ten rows of 588 to 591 54 of 54 readings each; the 72 texts of 585 the same; the eight sequences of 583 the same in 288 readings (its 13 texts are Codex's); the constructed check 704 amounts stay 0; 60,000 constructed texts read the same, event by event.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases`: 4,410 run, 0 failed, 25 skipped.

## Scope

C# PublicTextReading digest and document readers, focused tests and their feature docs. Keep measurement artifacts outside the repository. No identity or stage decision changes, API or storage changes, ranking, external calls, new data, deployment or push.

## Rules

Reproduce the broader 134454c7 constructed check (704 wrong amounts among 16,898 multi-person texts). Separate missing-person cases for 589 from assignments among recognised people. Keep explicitly shared events. Do not assign by proximity alone across an actor change. Report overlap and counts again after 589.

## Tests

Use these invented sentences. Exchange the people while preserving the order of any joint request. Include traditional, simplified and mixed writing, on Profile and automatic paths. Count missing actors separately. Retain the 72 controls from 585 and the 13 from 583.

| Input | Required result |
|---|---|
| 檢方向法院聲請羈押被告王大明及被告李小文。法院裁定羈押被告王大明，被告李小文以十萬元交保。 | Keep the request on the nearest person per 583. Only the named detention recipient has a grant. Only the named bail recipient has bail with its amount. |
| 被告王大明以五萬元交保，被告李小文以十萬元交保。 | Two distinct bail amounts, each once on its own person. |

## Acceptance

Run `rtk proxy powershell -File harness/test.ps1 -Module PublicTextReading`. Require zero failures and zero violations of the rows on each path. Report before and after counts, including missed supported facts, newly wrong facts and unsupported forms. On each path preserve 36/36 literal refusals, 0 false or contradictory refusals, 72 grants and 30 correctly attributed bail amounts from 585. Keep the 13 event sequences unless an affected incorrect assignment is explicitly documented for review. Report the commit and commands for independent replay.

## Questions

Record unresolved policy or contract needs here before changing that boundary.

## Returned on de071eb4

The two specified rows pass all 108 readings before and after. The 72 controls pass on all three paths. The original 13 sequences retain their procedures and certainties. Please include the command and location for the 16,898-text generator so the 704-to-zero claim can be independently replayed.

Two additional invented cases fail **with both actors recognised**. Use NewsDigests.ReadDigest with 陳小華 as Profile. No model.

| Input | Observed | Required |
|---|---|---|
| 法院裁定被告王大明以五萬元交保、陳小華以十萬元交保。 | Both people have 五萬元. Without a Profile or with 王大明, only the first bail survives. | One bail each, 五萬元 then 十萬元. |
| 法院裁定羈押被告王大明、陳小華以十萬元交保。 | Both the first detention and second bail carry 十萬元. Without a Profile or with 王大明 both events and amounts go to 王大明. | First detention without amount, second bail with 十萬元. |

Recheck the boundary where a new subject and a new procedure follow 、. Preserve genuine lists and the six 590/591 rows. Replay these on all three paths, plus the original controls. Coordinate missing subjects with 589.

## Returned on ea6ee71b

The original two rows and the two returned amount cases pass on all three paths. The 72 controls of 585 pass on each path. The 16,898 two-person texts in the generator reproduce 704 wrong amounts on the ae6626b8 baseline and zero here.

Sequence 9 of the 13 from 583 changed on all three paths. In 檢方聲請羈押王大明獲准、陳小華遭駁回。 the only detention was negated on de071eb4 and is now stated. The first grant is justified, but the second refusal disappears even with both people recognised. The reverse wording can still put a refusal on the person granted detention.

Reproduce with NewsDigests.Build, no model, no Profile then each name separately. Both people are found in the following controls on all three paths.

| Input | Observed on all three paths | Required |
|---|---|---|
| 檢方聲請羈押被告王大明獲准、被告陳小華遭駁回。 | Only the first grant. | First granted, second refused. |
| 檢方聲請羈押被告王大明遭駁回、被告陳小華獲准。 | Only the first refusal. | First refused, second granted. |

Keep each outcome with its own person when the second clause omits the repeated procedure. Also replay both without 被告. In the reverse sentence without 被告, automatic and second-person Profile put the refusal on 陳小華. Do not transfer an outcome when the subject is unresolved.

## Answer to the return on ea6ee71b

- **The transfer is gone.** 獲准 after a new subject opens a clause as 遭 does, so in 檢方聲請羈押王大明遭駁回、陳小華獲准 the refusal is nobody's where 王大明 is not found, on no path 陳小華's. Rows: `DetentionDecisionTests.An_outcome_is_never_given_to_the_other_person`.
- **The second outcome stays untold**, now a known limit in the feature document. The clause 陳小華遭駁回 names no procedure; reading it means carrying a procedure over from another person's clause, which is the kind of transfer 588 and 589 remove. It leaves a line out of the digest, gives nobody a wrong one, and no decision reads it.
- **Sequence 9** was wrong before (王大明's grant told as refused) and is right for him now; what is missing is the limit above.
- Generator: 704 on ae6626b8, 0 here. Modules PublicTextReading and Cases: 4,415 run, 0 failed, 25 skipped.

## Returned on 174c19fd

The original rows pass 54/54 each. The 72 controls of 585 pass on each path. The generator again gives zero wrong amounts in 16,898 multi-person texts (32 amounts without an owner). Against ea6ee71b, sequence 10 of 583 loses the wrong owner on the automatic and second-person paths; the other twelve sequences are unchanged. Leaving the second result unassigned when its procedure is omitted is a documented limit. The failures below change an explicit first decision or transfer an amount.

Use NewsDigests.Build with no model, no Profile then each person as Profile. Each row was checked in both name orders and traditional and simplified writing (12 readings).

| Input | Observed | Required |
|---|---|---|
| 檢方聲請羈押被告王大明獲准、被告陳小華則遭駁回。 | First person refused in 12/12. Removing 則 gives first person granted in 12/12. | Keep the first grant. Do not give the second refusal to the first person. |
| 檢方聲請羈押被告王大明獲准、被告陳小華的羈押聲請遭駁回。 | Both refused in 12/12. Swapping 獲准 and 遭駁回 still gives both refused in 12/12. | Both procedures are explicit. Grant the first and refuse the second, then reverse with the wording. |
| 法院裁定羈押被告王大明、陳小華改以十萬元交保。 | The detention carries 十萬元 in 12/12, including the four second-person Profile readings that find both people and give the second person bail. | No amount on the detention. Keep the amount with the bail. |

Check the subject boundary before reading the result or money in either direction. Keep the genuine lists as controls.
