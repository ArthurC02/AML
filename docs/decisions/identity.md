# Identity decisions

Why identity is decided the way it is, and what each ruling forbids. The rules are in [identity rules](../domain/identity-rules.md), [comparison rules](../domain/comparison-rules.md), [match weight rules](../domain/match-weight-rules.md), [legal persons](../domain/legal-persons.md) and [stated values](../domain/stated-values.md); their code starts in `Core/IdentityAdjudication`.
"(user)" marks a ruling only the user may change; an unmarked decision is the project's own and stands until the user rules otherwise.

## What decides

- **Two independent questions.** "Is this Profile our customer?" and "does this Profile carry a condition?" are computed apart and combined only by one matrix ([pair result](../domain/pair-result.md)), the same for every list type. Merged, a strong source condition would push identity, or a non-match would erase a source fact. So a Profile can be HIT while identity is REVIEW, and NO_MATCH while its own condition stays HIT.
- **The rules decide; the score is the complete account of the evidence** (user). One similarity number cannot say why a pair matched, hides conflicting facts, and lets many weak agreements outweigh one reliable difference. The score never concludes, ranks or holds a pair, and no threshold of it exists. What a high sum alone would have concluded is written as a direct rule instead.
- **No model's verdict** (user). The same inputs under the same rule version give the same decision and score. A model may only read fields and facts from text upstream; what it reads enters a rule marked as model-read, and the rule fixes its worth. A missing model answer stays missing.
- **Every decision is recorded as evidence**: the evidence, veto, unknown fields, reason codes and versions that ran. Retrieval scores rank candidates only.
- **Vetoes first.** Weak supporting attributes never offset a confirmed hard conflict. Each hard-conflict rule carries its own validation status, given by a Golden Case or the user; only a validated rule closes a pair, a pending one holds it at REVIEW and never hides a validated one beside it.
- **Decisiveness is a goal** (user): a system that leaves everything to review is worthless. REVIEW is the remainder, not the default. The decided rate is the primary identity measure, guarded by the precision of the automatic MATCH and NO_MATCH. A missing value never counts against a pair.
- **Undecided policy numbers are decided from the statistics of the existing data** (user), since real labelled Cases cannot be supplied.
- **No blanket human review for any list type** (user). An identity NO_MATCH gives NO_HIT on a Sanction, PEP or RCA condition too, and an automatic MATCH is not held either. Accepted cost: a wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make. What stands against it is only that NO_MATCH needs a validated hard conflict with its downgrades, or the match weight under its guards and a lower threshold that no set in force has; neither is checked on a real Sanction or PEP Golden Case. A raised Sanction condition still makes a REVIEW pair HIGH priority.
- **The system identifies; humans decide.** Reviewer and approver roles, human decisions, approvals, final disposition, close or reopen and a user interface are not modelled: they add scope without testing identification.
- **No AML risk score** (user), no risk level graded after the decision: no caller could supply a bank-approved policy for one.

## NO_MATCH

- **Birth dates within two years agree, further apart conclude** (user), on the Profile's own field. Accepted cost: a same-name stranger born within two years agrees on the birth date, a Profile date entered more than two years wrong excludes the right person, and a stated age counted another way can close the same person.
  - A birth date that news or a page states beside the name is neutral within two years (user); further apart the two-year conflict on stated values applies.
  - Full dates exactly 11 years apart on the same month and day are no conflict and stay REVIEW (user): a two-digit 民國 year read as 19yy gives exactly that error.
- **A birth date the Profile's own notes state concludes nothing** and blocks every automatic MATCH. A NO_MATCH on it was tried and withdrawn: after each narrowing, reviews constructed same-person pairs it closed (a retraction, a range, a hedge, a wife styled with her husband's name). Restoring it is the user's decision.
- **Opposite genders in the Profile's own field conclude** (user), on a Person record. HIGH or UNIQUE support holds the pair at REVIEW, since the same number with opposite genders is more likely a data error. A gender stated in a text never concludes. Accepted: a wrong gender field with only LOW or MEDIUM support closes the same person.
- **A death before the customer's birth, and two different Taiwan national IDs, conclude** (user): the first is impossible by logic, the second number is issued once for life. Reviews added conditions stricter than the ruling, which the user may relax: both numbers pass the check digit and differ in at least three positions (about one typing error in ten passes the check digit), the Profile does not contradict itself, and the death is more than two years before the birth. A person whose number was lawfully changed is not covered; an agreeing full birth date keeps that pair in REVIEW.
- **A differing passport or other identification stays a pending conflict**, since a passport is reissued with a new number. So does a role the person cannot have held at the reported time: it rests on an inference about the office.
- **The customer's national ID written anywhere in the Profile's numbers cancels the national-ID conflict** (user), also with a label, a note or a second number beside it, or inside a longer number: a wrong NO_MATCH costs more than a REVIEW. It removes only the conflict and never adds support.
- **A resident certificate number is compared only when it is real** (user). A number that fails is missing, as a national ID is: it neither supports nor stands against.
- **An inactive list record is shown, not concluded on** (user): why a vendor sets a record inactive is not known, so excluding the person could miss a true match.
- **A child named as the accused or the officer of a dated item is a hint, not a conclusion** (user). The rule reads natural language with closed word lists known to be incomplete; it may conclude only after its error rate is measured on real labelled Cases.
- **A key field not filled in concludes nothing; the REVIEW says 資料不足** (user). A missing field hardly tells the two apart: of open pairs missing one on the customer's side, 22 % are the same person, against 25 % of all open pairs. The label counts only a field the record holds (user).

## MATCH of a person

- **Direct key evidence concludes MATCH** (user): when the key evidence is right and nothing strong stands against it, the system must decide. A list identification agreeing in number, type and issuing country, with the name prerequisite, concludes for every identification type (a limit to types never reissued was suggested and is no part of the ruling). Known limit, accepted with it: a number reissued to another person, on a record carrying nothing else.
- **A suspect date of death holds that match at REVIEW** (user): such a record is no sound basis for a MATCH.
- **Notes that were cut or could not be read block the automatic MATCH** where the notes rules read them: what the unread part says is unknown.
- **The same identification and full birth date conclude MATCH although the name is not exact** (a married surname, a homophone, a slip of one character). It is a direct rule and not a score threshold, because the direct evidence concluded those pairs, not the sum. Known limit of its measurement: generated worlds give a same person an agreeing identification and birth date by construction, so they cannot show how often a stranger shares both.
- **Name and full birth date conclude MATCH for a name that is not common** (user): Chinese name, full birth date, gender and nationality all agree. The risk left, a namesake born the same day, grows with how common the name is, so common names stay REVIEW.
  - The rule is parameterised per country (user), because the system will be used in Japan or Vietnam: a country brings a profile (which names its statistics describe, how a name splits, the tables and their population) and its two numbers as settings. Taiwan is the only country registered; other nationalities stay REVIEW.
  - The Taiwan limit is 100 estimated namesakes (by the user's ruling on statistics): the lowest estimate of a different person the guard could have let through was 236, and a margin of two leaves at most 118.
- **A birth date on 1 January never concludes MATCH on name and birth date** (user), neither by that rule nor by the match weight: on the official lists about nine in ten such dates are padded year-only values. The cost is under 1 % of the rule's right MATCHes.

## Match weight

- **The weight concludes under guards, with parameters trained on generated Cases** (user), because real labelled Cases to calibrate it cannot be supplied. It is computed for every person against a Person record and concludes only on a side whose threshold is set. The guards exist because the parameters are the generator's assumptions, and "zero wrong" on generated data proves little.
- **The direct rules run first.** The weight does not conclude MATCH on a pair the direct name and birth match applied to and refused; otherwise it would raise the common-name limit.
- **The trained set `fs-synthetic-2-t1` is the default** (user), MATCH at 23.61 or above: one bit beyond the worst wrong pair of any measured set.
- **The lower threshold stays unset.** Behind the guard against a NO_MATCH resting on one document (`FS_WEIGHT_NEGATIVES_ONE_DOCUMENT`) it concluded none of the measured pairs, and a document id is not an origin: excerpts or an update of one report, or two reports about the same namesake, split the stated facts across ids and pass the guard.
- **Everything that is a judgment is a parameter** (user), except the structure and the guards that reuse the product's own rules. Validation refuses a value that removes a guard or lets weaker evidence conclude than the documented rule.
- **Six settings are fixed rules** (user), an exception to the line above: name statistics as u, the several-dates factor, a near name's distance, the far name taking the near name's term, the restatement families, and MEDIUM support blocking a NO_MATCH. A parameter file that names one is refused.

## Legal persons

- **An equal registration number concludes MATCH** (user): it is issued to one legal person. Names that differ are said in a note and block nothing. These limits keep a pair at PROBABLE_MATCH; reviews found a way to a wrong MATCH behind each:
  - the comparable keys are equal and valid for the jurisdiction by a per-country format table (Taiwan's 統一編號 check is the one profile);
  - neither side holds another number of the same registry (on the list Profile's side a ruling (user): a parent and a subsidiary can stand on one Profile);
  - the record is an organisation's and the subject reads affirmatively as a legal person, so a proprietor screened personally never matches a business record by its number;
  - a Taiwan number is labelled a uniform number on both sides (user): an 8-digit number passing the check may be a factory registration or a filing reference;
  - a country is read only where a bracketed code and the text after it name the same one;
  - no identifier of the other kind differs beside the equal one.
- **A different number stays REVIEW**, never NO_MATCH: a branch can hold its own number.
- **An equal IMO number of a vessel concludes MATCH** (user): it is issued to one ship for its life. It needs a valid number, no other IMO number on a side, no flag condition, and both sides the ship, since a shipping company's or an aircraft's record can carry a ship's number. The bank's customer export carries no kind for a ship, so none concludes.
- **A legal person's uniform number decides directly** (user) where its nationality names Taiwan or is not filled in. A nationality naming another real country keeps the tax number from comparing with a Taiwan record: every customer file labels the field 稅號/統一編號 whatever the country, so that nationality is the only sign of another registry. An identification's place of issue does not tell a legal person's nationality (user).
- **A firm's name alone concludes nothing** (user): a name-only agreement stays REVIEW until measured, a name difference never concludes NO_MATCH (a renamed or translated company), and beside an equal identifier the identifier decides. The list search finds firms by a stem of 4 characters or more; a shorter one is too often another firm's.
- **A company association supports at LOW strength** (user), the cautious reading of two source documents that disagree.
- **A natural person found through an entity identification is decided by the evidence against a Person record** (user), and always stays REVIEW against any other record: how a candidate was found is no evidence of who it is.

## Reading and wording the evidence

- **A value stated in a source is weaker than a Profile field.** It is the person's only by standing next to the name, so its agreement is at most MEDIUM and never a direct identifier, and its difference never takes a pair below REVIEW, save the two-year conflict.
- **Two age numbers joined only by link material are linked, and a linked age is never certain.** Exemptions are as narrow as they can be, and a sentence's numbers are classified once, in one place: every second reader of the same text and every wide exemption let a linked age through as certain somewhere. In doubt an age is uncertain and holds a MATCH back to REVIEW.
- **A value that cannot inform its field is the field not filled in** (user): an empty field, a placeholder, an ambiguous value and an unrecognised word are one case unless other fields supply the information. Ruled for every field; built for the nationality where it gives the tax field's jurisdiction.
- **The analysis date is the bank's local date**, Taipei (user; `Analysis:TimeZone`). For eight hours a day the UTC date is the day before, which reads an account opened that day as opened after the analysis.
- **Profiles of one person are not merged** (user): no decision read the groups; each Profile is decided on its own.
- **Points follow strength**, and strength follows the chance of an accidental agreement. The alert prerequisites (NAME, NATIONALITY, GENDER) score no points (the bank's rule).
- **PROBABLE_MATCH is a REVIEW** that ranks first. The pair and the Case result say REVIEW; an alert's `identityDecision` shows PROBABLE_MATCH.
- **A REVIEW may lean toward NO_MATCH; it is never a NO_MATCH with a note** (user). It leans where neither the rules nor the weight conclude and only adverse news or a search stands behind the candidate. A NO_MATCH nobody reads is a silent miss at an unmeasured rate; a leaning still helps the reviewer.
- **Strong evidence without a concluding rule is a REVIEW leaning toward MATCH** (user): nothing concludes without a rule. What counts as strong enough, and that it reaches every list type, is the project's reading.
- **Article 22 is a separate, advisory policy.** `DispositionPolicy` reads identity and conditions and never changes them, because the article's outcomes are policy presumptions and not identity facts:
  - ① a non-Taiwanese customer hitting a foreign PEP is presumed on list, only for REVIEW and PROBABLE_MATCH (user): a MATCH rests on direct evidence and needs no presumption;
  - ② adverse news unrelated to money laundering, terrorist or proliferation financing is set aside per condition: only the `ADVERSE_MEDIA` condition, not the whole alert as in the legacy system;
  - ③ a Case not resolved after all channels gets no recommendation; the explanation lists the pending verifications.
- **Not adopted from the bank's legacy rules** (`Rule.md`, where an LLM judged each Case): match and no-match probabilities, the 65 % threshold, a Case probability not lower than any alert's, an LLM judging relevance, the four-sheet Excel report, PDF page images, repair loops, the 100-point rubric. Its rule that photo appearance is never evidence is kept.

## Candidates and validation

- **The system finds a Case's candidates in the list database** (user), not only in the bank's table: `searchList` adds the Profiles holding the subject's identification key or matching a name exactly or by whole-name reading, pinned with the Case's input. The fused BM25 and n-gram results are left out: they find few wrongly written names and add pairs no rule can decide. The user may widen it.
- **Pending Golden Cases do not block development.** The automatic decisions of a pending case stay disabled or restricted until it is validated or the user releases it. Pending cases block claims of validated automation in their area, not the design. Only GC-11 and GC-12 are real; GC-01 to GC-03 are synthetic stand-ins ([Golden Cases](../development/golden-cases.md)).
- **Precision on labelled pairs is a release measure** beside the decided rate it guards: an automatic MATCH is only as safe as the rule that concludes it.
- A changed weight is a new parameter-set or scoring-policy version recorded in the lineage.
- Thresholds and the entity rules other than the equal identifiers are placeholders until calibrated or approved.
