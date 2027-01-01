# Pair result

Decided here: the result, label, review priority and leaning of a customer-and-Profile pair, and the advisory Article 22 recommendation beside it.
Code: `Core/Cases/Assessment/Assessment.cs` (`AssessmentPolicy`) for the result, `Disposition.cs` (`DispositionPolicy.Recommend`) for Article 22.
It takes the identity decision of the [identity rules](identity-rules.md) and the conditions of [list conditions](list-conditions.md), and changes neither.

## Combination matrix

One matrix for every list type, Sanction, PEP and RCA included:

| Source condition | Identity | Pair result | Label |
|---|---|---|---|
| HIT | MATCH | HIT | 符合 |
| HIT or UNKNOWN | NO_MATCH | NO_HIT | 不符合 |
| UNKNOWN | MATCH | REVIEW | 待審核 |
| HIT or UNKNOWN | REVIEW | REVIEW | 待審核; 不符合（待審核） when it [leans](#leaning-of-a-review) |
| HIT or UNKNOWN | PROBABLE_MATCH | REVIEW | 待審核; 符合（待審核） when it [leans](#leaning-of-a-review) |
| NOT_HIT | any | NOT_APPLICABLE | 不符合 |

- Only identity MATCH plus source HIT gives HIT. MATCH settles identity, not the source condition: an UNKNOWN condition is still the reviewer's to settle.
- The identity is decided once for a pair and serves all its conditions, whatever their list types.
- A pair with several conditions takes the highest result (NOT_APPLICABLE < NO_HIT < REVIEW < HIT), so it is NOT_APPLICABLE only when every condition is NOT_HIT.
- A pair with an UNKNOWN condition carries `SOURCE_CONDITION_UNKNOWN`, whatever its result.
- No list type is held for human review: an identity NO_MATCH on a Sanction, PEP or RCA condition gives NO_HIT as on adverse media.
- PROBABLE_MATCH is never shown as a pair or Case result; only the identity decision holds it.
- A candidate without Profile data is listed as not evaluated, and the Case result is NOT_EVALUATED; so it is when a row of the candidate table could not be read ([revisions](case-and-explanation.md#revisions)).

## Review priority

Only a pair in REVIEW has a priority, the order of the review queue. It is worded 高 (HIGH), 一般 (NORMAL) and 低 (LOW) (not ruled on by the user), the code beside the word. The first row that fits:

| Pair in REVIEW | Priority |
|---|---|
| identity MATCH with an UNKNOWN condition | HIGH |
| a Sanction condition HIT or UNKNOWN (a NOT_HIT one does not raise it) | HIGH |
| PROBABLE_MATCH whose attached news disagrees with the Profile | NORMAL |
| any other PROBABLE_MATCH | HIGH |
| identity REVIEW on [stage 3](identity-rules.md#stage-3-table) row 5 | NORMAL |
| any other | LOW |

## Leaning of a REVIEW

A leaning says which way the evidence of a REVIEW points. It concludes nothing: the result, the priority and the Case result stay, a person still reviews the pair, and it never counts in the decided rate. Only the [label](#result-labels) changes.

Toward NO_MATCH, `REVIEW_LEANS_NO_MATCH`, when both hold (user ruling):

- the identity decision is REVIEW with [evidence against without support](match-weight-rules.md#evidence-against-without-support);
- at least one condition is HIT or UNKNOWN, and every such condition is adverse media.

Toward MATCH, `REVIEW_LEANS_MATCH`, when the information is high enough but no key determination concludes MATCH (user ruling). Not ruled on by the user: that it reaches every list type, its code and label, and what "high enough" is, namely all of:

- the identity decision is PROBABLE_MATCH on [stage 3](identity-rules.md#stage-3-table) row 2 (an agreeing unique identifier, the [equal registration or IMO number](legal-persons.md#direct-entity-identifier-match) that does not conclude included) or row 3 (a strong support combination). Row 4 is not enough: a common name and a birth year may be anyone's;
- against a person record, nothing of the [strong counter-evidence](direct-matches.md#strong-counter-evidence) stands beside it, whichever rule it would have blocked. This holds for a legal person or sole proprietor against a person record too, a death date the deceased flag contradicts included;
- against a person record, the identification evidence is settled: a Profile holding a different national ID, with the customer's number written only elsewhere on it (the cancelled conflict of the [hard conflict gate](identity-rules.md#hard-conflict-gate)), contradicts itself and does not lean;
- against an organisation or ship record, the pair does not contradict itself: no other identifier of another kind that differs (an equal IMO number beside differing registration numbers, or the reverse), and no second number of the same registry on either side, wherever on the subject it is written (identification or tax field). Differing names and a differing Profile country do not stop it.

What is not counter-evidence for a MATCH is none for the leaning either, though a rule that concludes MATCH may ask for more.

| Identity | Conditions HIT or UNKNOWN | Leaning |
|---|---|---|
| REVIEW, evidence against without support | adverse media only | toward NO_MATCH |
| REVIEW, evidence against without support | any other list type among them | none |
| REVIEW without that note | any | none |
| PROBABLE_MATCH meeting the list above | any | toward MATCH |
| any other PROBABLE_MATCH | any | none |
| MATCH (REVIEW only through an UNKNOWN condition) | any | none: the identity is concluded (not ruled on by the user) |

- The adverse-media limit exists because a missed listed person costs the most; a leaning toward MATCH hides no one. Another list type becomes NO_MATCH only by a concluding rule with a measured error rate.
- The rules give the leaning; the evidence score never does.
- A pair with nothing to compare never leans toward NO_MATCH: missing data is no evidence of a different person.
- The two leanings never meet on one pair, since one needs identity REVIEW and the other PROBABLE_MATCH.
- Among the reasons the codes read 傾向不符合（REVIEW_LEANS_NO_MATCH） and 傾向符合（REVIEW_LEANS_MATCH）.

## Insufficient data of a REVIEW

A pair whose result is REVIEW carries `SUBJECT_KEY_DATA_MISSING`, 資料不足, when all hold (user ruling):

- a natural person is compared with a Person record;
- the identity is not concluded (REVIEW or PROBABLE_MATCH);
- at least one key field (birth date, identity document, gender or nationality) has a comparable value on the record and no usable value on the screened subject.

What follows from it:

- It is neutral: it changes neither the result, the leaning nor the priority, never leads to a NO_MATCH, and stands beside a leaning where both hold (this last not ruled on by the user).
- The alert's summary names the missing fields, so the reviewer knows what to ask for.
- A field not filled in and a value that cannot be used (a placeholder, an unreadable date) [count alike](comparison-rules.md#missing-ambiguous-and-real-values).
- A field the record lacks too is not named and alone gives no label: supplying it would leave nothing to compare it with (user ruling). The comparison table still shows it.
- A legal person, a [party type not read as a person's](identity-rules.md#the-screened-subject) (a sole proprietor) and a record that is no person's carry none: the user ruled on natural persons only.
- A pair that gains or loses it between revisions shows a change of its reasons.

## Result labels

- A pair or Case result is worded for a person as exactly one of three labels, no fourth word: 符合 (the system concludes the same party, and the source condition holds), 不符合 (it concludes a different party, or a source condition that does not hold) and 待審核 (everything not concluded). The label of each cell is in the [matrix](#combination-matrix).
- A leaning REVIEW is worded 不符合（待審核）（REVIEW） (user ruling) or 符合（待審核）（REVIEW） (not ruled on by the user): still 待審核, the result REVIEW.
- A label is the system's result, not a disposition: a person confirms it.
- The machine values stay the result codes, and every wording keeps the code beside it. It tells apart the two results that share a label: 不符合（NO_HIT）, 不符合（NOT_APPLICABLE）.
- A Case result takes the label of the same result: HIT 符合, NO_HIT (a Case without candidates included) and NOT_APPLICABLE 不符合, REVIEW and NOT_EVALUATED (a partial analysis) 待審核.
- Counts are by label, each once, in the order 符合, 待審核, 不符合; a leaning REVIEW, either way, counts under 待審核.

## Disposition recommendation

- The identity decision answers "is this the same person?"; the recommendation answers "what does Article 22 recommend selecting?". Neither may be derived from the other: NOT_ON_LIST does not prove a different person, and an ON_LIST presumption does not prove the same one.
- It is made per pair, after the source conditions, from that pair's identity comparison and conditions, and never changes either.
- It is advisory and always marked so. Final disposition, reviewer actions and approvals happen outside the system and are not modelled.
- Article 22 covers message scanning (AML SWIFT/RTGS) and name screening of individuals, legal persons and groups. This system covers name screening only.

## Article 22 mapping

| Article 22 | System meaning |
|---|---|
| Individual initial check: name, nationality, DOB | the NAME, NATIONALITY and DATE_OF_BIRTH groups; all three always compared |
| Legal person / group initial check: name and responsible person's name | decided by the rules of [legal persons](legal-persons.md), never compared with a natural person's nationality and DOB |
| On list: every item the same | identity MATCH, then the MATCH rows of the [default](#default) |
| On list: non-Taiwanese subject hits a foreign PEP and data is insufficient | rule [①](#article-22-1-foreign-pep-presumption) |
| Not on list: every item different | identity NO_MATCH, otherwise REVIEW |
| Not on list: adverse news unrelated to ML/TF/PF | rule [②](#article-22-2-adverse-news-unrelated-to-mltfpf) |
| Cannot be determined | rule [③](#article-22-3-cannot-be-determined) |

- "Every item the same" and "every item different" keep their literal meaning: a missing value is neither, and one differing field is not "every item different".

### Default

"Remaining" conditions are those ② does not set aside; when it sets one aside, `ART22_ADVERSE_UNRELATED` comes first in the reason codes.

| Identity | Remaining conditions | Recommendation | Reason code |
|---|---|---|---|
| NO_MATCH | any | NOT_ON_LIST | `ART22_IDENTITY_NO_MATCH` |
| MATCH | at least one HIT | ON_LIST | `ART22_IDENTITY_MATCH` |
| MATCH | every one NOT_HIT, or none remains | NOT_ON_LIST | `ART22_NO_CONDITION_HIT` |
| MATCH | no HIT, at least one UNKNOWN | none | ③ |
| REVIEW or PROBABLE_MATCH | not resolved by ① and then ② | none | ③ |

- A MATCH never takes ① and never gets `CONFIRM_NATIONALITY` or `ART22_RULING_20261014_MAY_APPLY`; its other pending verifications are as for any pair.

### Article 22-1: foreign PEP presumption

All preconditions are required:

- Both the screened subject and the Profile are confirmed non-Taiwanese, by nationality-labelled fields only (nationality, citizenship); residence and allegation countries do not count.
- The Profile has a PEP condition that is HIT or UNKNOWN, or an UNKNOWN condition whose category could not be mapped or is absent (`UNMAPPED_CATEGORY`) and might be PEP. An unmapped category does not count when the PEP flag is NO, and an undecided 黑名單 type (`BLACKLIST_TYPE_UNDECIDED`) never counts.
- Identity is REVIEW or PROBABLE_MATCH: ① is a presumption for insufficient data.

| Subject \ Profile nationality | Taiwan | Non-Taiwan | Missing or ambiguous |
|---|---|---|---|
| Taiwan | not applicable | not applicable | not applicable |
| Non-Taiwan | not applicable | applicable | manual confirmation |
| Missing or ambiguous | not applicable | manual confirmation | manual confirmation |

- A side is non-Taiwanese only when every nationality-labelled value maps to a country code other than TW. A value that did not map to a country makes that side ambiguous, even next to a mapped value.
- Another party's nationality is never applied to the subject.
- Manual confirmation adds `CONFIRM_NATIONALITY` to the pending verifications.
- Effect: ON_LIST, reason code `ART22_FOREIGN_PEP_PRESUMPTION`; the identity decision is unchanged. Nationality stays an alert prerequisite: the presumption comes from the rule, not from nationality as evidence.
- Known limit: the procedure's exception, the same name with a clearly different background (e.g. a known migrant worker) returning to normal review, cannot be detected from source data.

### Article 22-2: adverse news unrelated to ML/TF/PF

- An ADVERSE_MEDIA condition whose [AML relevance](list-conditions.md#aml-relevance-of-adverse-news) is UNRELATED is set aside, that condition only and not the whole alert, reason code `ART22_ADVERSE_UNRELATED`.
- If every other condition is NOT_HIT, or none is left, the recommendation is NOT_ON_LIST; PEP, Sanction or other conditions on the same Profile still apply.
- The relevance says nothing about identity.

### Article 22-3: cannot be determined

- A REVIEW or PROBABLE_MATCH pair that no rule above resolves, or a MATCH pair with no HIT and an UNKNOWN condition, gets no recommendation, reason code `ART22_NOT_DETERMINED`.
- The explanation lists the [verifications](#verifications) still pending, plus `CONFIRM_NATIONALITY` from ①, and never reports a pending one as done.

### The 65 % likelihood ruling

- The bank ruled that, outside ①, an alert lacking a bilateral [direct identifier](glossary.md#terms) with a match likelihood below 65% is not on list. This system has no likelihood, so the ruling is flagged, not applied.
- A direct identifier counts only when the same identifier is present on both sides; a date of birth on one side and an identification on the other does not. The absence is recorded as `NO_BILATERAL_DIRECT_IDENTIFIER`.
- A pair in row 6 of the [stage 3 table](identity-rules.md#stage-3-table) with that code and no other recommendation records `ART22_RULING_20261014_MAY_APPLY` and keeps no recommendation.

## Verifications

Checks that confirm or weaken identity, and the former-PEP influence assessment, are performed outside the system. The explanation lists the triggered ones as pending and never invents a result; one not triggered is not listed.

| Type | Triggered when |
|---|---|
| `EMPLOYMENT_RELEVANCE` | PEP condition HIT or UNKNOWN |
| `FORMER_PEP_INFLUENCE` | PEP condition HIT or UNKNOWN on a [former PEP](list-conditions.md#former-pep), or RCA condition HIT or UNKNOWN whose subcategory marks the PEP as former |
| `REGION_RELEVANCE` | ADVERSE_MEDIA condition HIT or UNKNOWN |
| `IDENTITY_CHECK` | PEP condition HIT, no RCA condition, and the Profile has no date of birth (a check against a published birth year or age) |
| `JUDGMENT_PARTY_IDENTITY` | Person record with attached news, or with an ADVERSE_MEDIA condition HIT or UNKNOWN |

- An UNKNOWN condition of an unmapped or undecided list type triggers the employment, region and judgment-party checks too, also where the PEP flag is NO.

How a person concludes such a check (the system emits none of these words):

- It is recorded with method, date, source, findings, attribution, comparison and reasoning, and its conclusion is not rewritten to fit a recommendation.
- Not finding information is normal: UNCONFIRMED, never a different person. The same holds for a source that was unavailable or could not be parsed.
- Employment is compared for the same period; a past office against a current occupation with no same-period data is UNDETERMINED. Different employment or region is weak evidence and never alone a different person.
- An identity check looks up the Profile person only (name plus office), not spouse or relatives.
- The judgment-party check is skipped (NOT_MENTIONED) only when every article clearly mentions no [delivered judgment](glossary.md#terms), with a quoted sentence naming the person exactly as the Profile does; 「王姓男子」 does not qualify.
- Without the full judgment text the party's identity is neither ESTABLISHED nor NOT_ESTABLISHED. Masked public judgments with the same name are UNCONFIRMED; clearly contradictory party data can support a different person. Instance level and finality are recorded.
