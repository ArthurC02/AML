# Identity decision

Decided here: how the compared evidence of a pair becomes MATCH, PROBABLE_MATCH, REVIEW or NO_MATCH, and which reason codes say so.
Code: `IdentityDecisionPolicy.Decide` in `src/Aml.Core/IdentityAdjudication/DecisionOrder/`; `PersonRecordDecision` holds one line a step, `EntityDecision` decides every record that is not a person.
Rules: [identity rules](../../domain/identity-rules.md#order-of-the-decision) and [legal persons](../../domain/legal-persons.md); the reasons: [decisions](../../decisions/identity.md). The last step of a person pair is the [match weight](match-weight.md).

## Decision codes

- The first reason code is the deciding one. `IdentityBases` in `IdentityBasis.cs` ties each code to the outcome it can give, and `IdentityResult` refuses to be built with a combination no rule concludes: a new deciding rule needs a new `IdentityBasis`.
- A direct match and a gate rule have no stage 3 row. Notes are appended with `IdentityResult.Noting`, which refuses a deciding code.
- The [evidence score](scoring-rule.md) is computed beside the decision and never read by it.

## Hard conflict gate

The rules, their validation and the downgrade: [hard conflict gate](../../domain/identity-rules.md#hard-conflict-gate). `HardConflictGate.Check` returns the first rule that fires, in the rule's order, so a pending rule never hides a validated one. The validated codes are `IdentityBases.ValidatedGateRules`, the pending one `PendingGateRules`; moving a code between the two sets changes what concludes.

| Rule | Reason code |
|---|---|
| death before the customer's birth | `DEATH_BEFORE_CUSTOMER_BIRTH` |
| impossible age at an attributed event | `IMPOSSIBLE_AGE_AT_REPORTED_EVENT` |
| Profile birth dates more than two years off, full dates or coarser | `FULL_DOB_CONFLICT`, `DOB_CONFLICT` |
| stated values more than two years off | `STATED_DOB_CONFLICT` |
| opposite genders | `GENDER_CONFLICT` |
| two Taiwan national IDs | `NATIONAL_ID_CONFLICT` |
| impossible role (pending) | `IMPOSSIBLE_ROLE_AT_REPORTED_EVENT` |

- Another identification conflict is no gate code: `DOCUMENT_IDENTITY_CONFLICT` is stage 3 row 1. `NATIONAL_ID_CONFLICT` replaces it as the IDENTITY_DOCUMENT detail.
- The downgrade is `HardConflictGate.SourceQualityConcern`: the gate's code first, then `SOURCE_QUALITY_DOWNGRADE`. A suspect Profile date of death shows as `FIELD_CONFLICT:Date of Death` or `AMBIGUOUS:Date of Death`.
- The titles of the impossible role are `TaiwanIdentity.AdultOnlyTitles`, compared whole: "Director of Marketing" is no board director.
- Accepted risk of opposite genders: how often a list's gender field is wrong is not measured, and a wrong field beside only LOW or MEDIUM support closes the same person.

## Direct identification match

The rule: [direct identification match](../../domain/direct-matches.md#direct-identification-match). `DirectDocumentMatch` gives `DIRECT_DOCUMENT_MATCH`, then `UNIQUE_IDENTIFIER_AGREEMENT`.

- `PersonRecordDecision.HeldForSuspectRecord` runs before every direct match: a suspect date of death, a death flag against the date, or suspect national IDs while the IDENTITY_DOCUMENT evidence is no conflict hold the pair at REVIEW. The unparseable findings of `SourceProfile.IsSuspect` are not read there, and this match does not read them either.
- **Strong counter-evidence** is one question, `ComparedPair.BlocksMatch`, asked by every rule that gives a person MATCH; the rule is [strong counter-evidence](../../domain/direct-matches.md#strong-counter-evidence). A pair blocked here carries the finding among its reason codes. Add a new blocker there, never in one rule.
- Not counter-evidence, by code: `ROMANIZATION_VARIANT`, `PROFILE_MULTIPLE_DOB`, `DOB_AGREES_WITHIN_TOLERANCE`, `AGE_NOT_COMPARABLE`.
- A missing issuing country is no agreement: accepting it was measured worse, a MATCH on another holder of the same number.

## Direct identification and birth match

The rule: [direct identification and birth match](../../domain/direct-matches.md#direct-identification-and-birth-match). `DirectDocumentBirthMatch` gives `DIRECT_DOCUMENT_BIRTH_MATCH`, then `UNIQUE_IDENTIFIER_AGREEMENT`.

- The name need only relate: any PARTIAL but `NOT_COMPARABLE_CROSS_SCRIPT`. DISSIMILAR is accepted, since a one-character slip in a three-character Han name already scores as that.
- The birth date is tested as supplied by `DirectNameBirthMatch.BirthAgrees`, before unreal or future dates are dropped; it declines a 1 January.
- Unlike the direct identification match it declines on any `SourceProfile.IsSuspect` finding.
- The IDENTITY_DOCUMENT note names type and issuing country, never the number.

What it cannot tell apart (known limits, in no generated set):

- **The number proves the identity document, not its holder.** A twin's or relative's record into which the customer's identification was copied, or a recycled number whose new holder shares the birth date, passes.
- **Several identifications of one type.** A Profile with one agreeing and other different numbers of the customer's type passes: renewals look the same.
- **An estimated birth date written as a full date.** Only 1 January is read as a placeholder; a vendor's default on another day is not recognisable.

## Direct name and birth match

The rule: [direct name and birth match](../../domain/direct-matches.md#direct-name-and-birth-match). `DirectNameBirthMatch` gives `DIRECT_NAME_BIRTH_MATCH`. A name that is common adds `COMMON_NAME_NO_DIRECT_MATCH` to what the other rules give.

- A country's statistics, which names qualify, when two agree and how a name splits are its profile (`NameFrequencyProfiles`); `NameFrequencyPolicy` is the registry. **Taiwan is the only country with a profile.** No other code names a country.
- For Taiwan a name qualifies when it is Han ideographs only (`TextCharacters.IsHanIdeograph`) and names somebody (not 王某某); any white space, mask, symbol or other script disqualifies it.
- These findings keep a pair out: any on a birth date of either side, and a country value that is ambiguous, unparseable or unmapped, even when the reader noted nothing (`TW / MarsRepublic`). A placeholder (`-`) is no value.
- An identification left uncertain also keeps it out: both sides hold comparable ones that differ, or the Profile shares the number elsewhere.
- A new country needs a profile, a data file (rows `kind TAB gender TAB name TAB holders`), its licence in `THIRD-PARTY-NOTICES.md`, and its two numbers.

### Common-name estimate

Estimate = DependenceFactor × S × g / Population, rounded to one decimal; S is the holders of the surname, g of the given name. A name is common when the estimate exceeds MaxNamesakes, or when the full name is in the country's table of common full names, whatever the estimate.

- Configuration: `NameFrequency:<CC>:DependenceFactor` (TW 5) and `NameFrequency:<CC>:MaxNamesakes` (TW 100). A value out of range, a country without a profile or an unknown key stops the start, so a mistyped key never leaves the default in force silently. The numbers in force are in the NAME note and the lineage.
- **The factor** covers that surname and given name are not independent; 5 is not approved by the user.
- **The limit**: among N people of one name about N/10,000 of such MATCHes name the wrong person, since a birth date is one of roughly 10,000 days. At 100 that is about 1 %.
- **The data** are the published top-100 tables of 內政部戶政司《全國姓名統計分析》 (`Data/tw-name-statistics.txt`). Keys are folded as names are, and rows that fold to one key add up (鍾 and 鐘). A surname or given name outside its table counts as that table's last row.
- **Every reading counts**: a surname of one or two characters starting at any position, the given name being all that follows. So 歐陽淑芬 and 阮陳淑芬 are also read at their own surname, and the largest estimate decides. Known cost: an uncommon name whose second-to-last character is a common surname is refused as common (阮林澄), because that is also how a woman born 林澄 who married a 阮 is written.
- **Who it reaches**: with a given name outside the tables, only people whose surname is outside about the top 41 (male) or top 54 (female).

Among several agreeing names the most common decides, a name in the full-name table first. The match weight chooses differently on purpose ([match weight](match-weight.md#u-from-the-pair)).

## Entity decision

The rules: [legal persons](../../domain/legal-persons.md). `EntityDecision.Decide` runs before the gate and reads none of the person rules' source-quality checks. `EntityIdentifiers` finds the equal and the differing numbers.

| Outcome | Codes |
|---|---|
| a registration or IMO number decides: MATCH | `DIRECT_ENTITY_IDENTIFIER_MATCH`, `ENTITY_IDENTIFIER_AGREEMENT` |
| any other equal number: PROBABLE_MATCH, row 2 | `ENTITY_IDENTIFIER_AGREEMENT` |
| a different number under the same key: REVIEW, row 1 | `ENTITY_IDENTIFIER_CONFLICT` |
| no comparable number, a manager of the same name: row 5 | `ENTITY_SENIOR_MANAGER_AGREEMENT` |
| no comparable number, the [organisation name](pair-evidence.md#organisation-name-comparison) agrees: row 5, or no row (LOW priority) for a short stem | `ENTITY_NAME_AGREEMENT` |
| otherwise, and always for a natural-person subject | `NON_PERSON_SUBJECT_REVIEW` |

### Direct entity identifier match

`EqualIdentifier.Decides` holds the conditions; `RegistrationNumbers` holds each country's number format, Taiwan being the only one.

- **統一編號 check**: 8 digits, each times its weight 1,2,1,2,1,2,4,1, the digits of each product summed. Valid when the total is divisible by 5; when the 7th digit is 7, also when total + 1 is.
- **IMO check**: 7 digits, the last being the last digit of d1×7 + d2×6 + d3×5 + d4×4 + d5×3 + d6×2. The key drops an `IMO` prefix and separators.
- **Key**: separators inside one number are dropped (`5391-7462`); a leading zero makes another number; two space-separated parts of four or more characters read as two numbers and give no key.
- **Label**: `IdentificationLabels.IsUniformNumber` decides what concludes. The generic labels (Registration Number, 公司登記 …) compare but stay PROBABLE_MATCH.
- **Tax field**: `ScreenedSubject.AllIdentifications` gives an entity's tax field as a `REGISTRATION_NUMBER` with the jurisdiction read from 國籍. The list search asks the same method, so the two never disagree.
- A related party whose type is neither person nor legal person has no registration number at all, so it is REVIEW, not PROBABLE_MATCH.
- The ENTITY_IDENTIFIER evidence carries a note for another number of the registry on one side, for differing numbers of the other kind, and beside a MATCH for names that differ (every name of each side). No such name note when a side is unnamed or the names share no script.
- **Known gap:** the bank's customer export writes 個人 or 法人 as 客戶類型 and has no kind for a ship, so no IMO number concludes until it does.

## Stage 3

The table: [stage 3 table](../../domain/identity-rules.md#stage-3-table), code `Stage3Table`; [support strength](../../domain/comparison-rules.md#support-strength) follows how rarely an agreement happens by accident and is not calibrated.

| Row | Reason code |
|---|---|
| 1 | the conflict's own code, `DOCUMENT_IDENTITY_CONFLICT` first, then the advisory age, the stated age, the stated birth date |
| 2 | `UNIQUE_IDENTIFIER_AGREEMENT` |
| 3 | `STRONG_SUPPORT_COMBINATION` |
| 4 | `CONSISTENT_AT_AVAILABLE_PRECISION` |
| 5 | `PARTIAL_SUPPORT_ONLY` |
| 6 | `NO_NON_PREREQUISITE_SUPPORT` |

- Beside the row's code stand what ruled out rows 3 and 4 (`NEWS_GENDER_DIFFERENCE`, `NATIVE_NAME_CONFLICT`, `DEATH_BEFORE_ACCOUNT_OPENING`), `NOTES_BIRTH_DATE_CONFLICT` on any row, and a stated conflict beside row 2.
- Then the [match weight](match-weight.md) may conclude. A pair left at REVIEW may carry `EVIDENCE_AGAINST_WITHOUT_SUPPORT`, never first.
- A PROBABLE_MATCH on row 2 or 3 with nothing that blocks a MATCH is `strongWithoutConcludingRule`; the [leaning of a REVIEW](../../domain/pair-result.md#leaning-of-a-review) reads it.
- Known cost of row 4: a common name with a shared birth year, or a birth date within two years, is PROBABLE_MATCH. That raises review priority only.

## What would change the decision

What the contrast (`wouldChangeIf`) says and when it is empty: [case and explanation](../../domain/case-and-explanation.md#what-would-change-the-decision). `DecisionContrast.Of` assumes agreement or conflict of an identification or a full birth date, and lists a changed birth outcome only when it differs from the present decision or row.

- **An agreeing birth date re-runs the whole decision** (`Decide`, under the numbers in force) on the pair as supplied. A customer's full date is given to the Profile, which then holds that date alone; else the customer gets the Profile's one full date; else both get the second day of the month one side gives, or any real date: never the first, since no birth match concludes on a 1 January.
- **An identification assumption** re-runs the direct identification matches, the stage 3 table and the weight with the other evidence fixed. An agreement that would make the national-ID data suspect gives REVIEW, and none is assumed for a customer whose own identification is of a type not issued to one person.
- **A conflicting identification** is listed as `NATIONAL_ID_CONFLICT` when the customer has a valid Taiwan national ID and the Profile none (REVIEW where the downgrade applies), otherwise by its stage 3 outcome; nothing is listed when the customer's number already stands elsewhere on the Profile.
- **A birth date more than two years off** is listed as `FULL_DOB_CONFLICT` without a re-run and without checking the downgrade.
- Scattered Profile birth dates give no contrast at all.
- The wording of the lines (`ContrastWords`) is not confirmed by the business; changing it touches text only.
