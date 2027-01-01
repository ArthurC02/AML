# Golden Cases

Which Cases fix the system's behaviour, which are still missing and what each missing one blocks, and what the generated sets can show. Data: `samples/golden`, one folder a Case with its inputs and `expected.yaml`.
The tests are in `tests/Aml.Tests/Integration/Cases`; the rules the Cases exercise are in [identity rules](../domain/identity-rules.md) and [list conditions](../domain/list-conditions.md).

- **A validated Golden Case is authoritative.** When a rule disagrees with one, the rule is changed, never the expectation. An expected result changes only through a new version of the Case that the business approved.
- A Golden Case failure blocks the release.
- Only GC-11 and GC-12 are real Cases, anonymized. GC-01 to GC-03 are synthetic stand-ins; when the real Case is supplied it replaces them, and its expected results must then still hold.
- `samples/` is read-only. The expected processing and the assertions of each Case are in its `expected.yaml`.

## Summary

| ID | Scenario | Expected system result | Human outcome (a label) |
|---|---|---|---|
| GC-01 | same name, impossible age at a role | NO_MATCH | not matched |
| GC-02 | fraud HIT, identity insufficient | REVIEW | NO_MATCH |
| GC-03 | multilingual partial match, active wanted list | PROBABLE_MATCH, shown as REVIEW | MATCH |
| GC-11 | Taiwanese customer on adverse media, year-only birth date | PROBABLE_MATCH, shown as REVIEW | MATCH |
| GC-12 | related party with a common name, no comparable identifier | REVIEW | UNRESOLVED; senior approver NOT_ON_LIST |

The human outcome is a label for measurement: the system's result stays REVIEW where the human decided. What holds the four undecided Cases is missing data on the Profile, not a rule.

## Rules every Case holds

- A retrieval score is never an identity probability.
- Several rows or aliases of one Profile are one alert and do not multiply risk.
- The source's HIT and the identity decision stay separate: a HIT never forces a MATCH.
- Several weak agreements never offset a hard conflict.
- A legacy decision is imported as such and is never evidence, the system's decision or the human decision.
- Every decision names its evidence and its lineage.
- Incomplete data stays visible.

## Validation backlog

These wait for a real Case. They do not block development; each blocks a claim of a validated automatic decision in its area.

| ID | Scenario | Blocks |
|---|---|---|
| GC-04 | PEP or RCA | acceptance of PEP and RCA |
| GC-05 | Sanction | acceptance of Sanction |
| GC-06 | full birth date conflict | the calibration of the birth date conflict. The rule already concludes NO_MATCH more than two years apart; a different person born within two years would show its cost |
| GC-07 | very similar, final NO_MATCH | the calibration of PROBABLE_MATCH |
| GC-09 | Article 22 ①: foreign PEP, non-Taiwanese customer, too little data | the Article 22 recommendation (expected: REVIEW, recommendation ON_LIST) |
| GC-10 | Article 22 ②: the same person, adverse news unrelated to ML/TF/PF | the Article 22 recommendation (expected: NOT_ON_LIST for that condition) |

- **The hard conflicts and their downgrades are not checked on a real Sanction or PEP Case**, where a wrong NO_MATCH costs most, nor against a list's 1 January birth dates, which may be placeholders.
- `IMPOSSIBLE_ROLE_AT_REPORTED_EVENT` and `DOCUMENT_IDENTITY_CONFLICT` have no Golden Case and do not conclude.
- Integrated acceptance also needs the HTML conversion checked against supplied real pages.
- Before production there must also be: a representative labelled set, separate validation of automatic MATCH and of automatic NO_MATCH, the target database passing the repository contract tests, and the bank's approvals (security, privacy, AML, legal, model risk).

## Augmented cases

A rule without a Golden Case is exercised by an augmented case: one controlled change to a copy of a Golden Case folder, run through the reader and the analyzer (`AugmentedCaseTests`, `AugmentedConditionTests`). The test's name holds the case's id (`AUG_<base case>_<number>`) and its result.

- The base folder is copied, never modified.
- Its expected values follow the current rules and change with them. It is not authoritative.
- It carries no human label and enters no measured rate.
- **It cannot validate a hard conflict**: a conflict becomes an automatic NO_MATCH only on a validated real Case or by the user's decision.
- A real Case for the same rule replaces it.
- It uses the samples' dummy values (`A123456789`; `A223456788`, which fails the checksum on purpose), never a real identifier.
- Employment and relatives are not in the bank's export, so such a case adds them to the subject after reading.

## Generated sets

`tests/Aml.Tests/Synthetic` generates Cases from fixed seeds at test time; nothing is committed. Every count is pinned by the set's test, so the numbers are read there.

| Set | Test | What it is for |
|---|---|---|
| end-to-end | `SyntheticSetTests`; `SyntheticDocumentTests` and `SyntheticDocumentCaseTests` for pages received by URL | invented customers, Profiles and texts in the export's layout, each candidate with its truth |
| adversarial | `AdversarialSetTests` | one customer and one Sanction Profile a Case, in the kinds that could make an automatic MATCH wrong |
| real shape | `RealShapeSetTests` | the layout of a real export, and one advisory signal a Case |
| native-script names | `NativeNameSetTests` | name pairs whose romanised forms agree |

- **They find holes in logic and reading, and compare rules under stated assumptions** (`SyntheticAssumptions`). They give no rate and no precision a bank would see: the strangers' chance agreements and the completeness of records are assumed, and the texts are templates.
- **The unit of truth is the cell of the [combination matrix](../domain/pair-result.md)**: a candidate's identity together with its source condition. An automatic result is right when it equals that cell.
- A signal that separates every pair here does so by construction. That releases no signal as a concluding rule.
- The adversarial set keeps realistic kinds apart from theoretical limits, which no rule over these fields can see. A theoretical kind never enters a wrong-MATCH rate.
- Known wrong reading: a customer named as a witness keeps the indictment of the witness's own sentence, so the pair stays REVIEW.
- Judgments with a masked defendant and search results are generated but not run.

`tools/Aml.MatchEval` ([README](../../tools/Aml.MatchEval/README.md)) reproduces the decisions (`decide set=all`) and generates larger worlds (`case-load source=world`). What was concluded from them is in [measurements](measurements.md).
