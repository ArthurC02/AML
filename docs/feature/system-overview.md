# System overview

What the system is for, what is deliberately not built, what a real Case looks like, and which half runs where. The hosts start at `src/Aml.Api/Program.cs` and `src/Aml.Platform/Program.cs`.
What a customer's data may do is in [contexts and boundaries](../domain/contexts-and-boundaries.md); where a task's code starts is in the [code map](../code-map.md).

## Scope

It screens a customer or related party against Sanction, PEP/RCA, official-list and adverse-information Profiles, decides identity and source condition by explicit rules, and explains each decision. A wrong automatic NO_MATCH on a sanctioned person is the most expensive error it can make.

Not built on purpose; do not add without the user:

- unrestricted web search: only the [grounding search](search/grounding-search.md) with its allowlist;
- OCR where structured HTML is available;
- universal news event extraction;
- automatic identity decisions for organizations, vessels and other non-person Profiles beyond an equal valid registration number of an organisation record or an equal valid IMO number between a ship and a vessel record ([legal persons](../domain/legal-persons.md)): every other entity pair stays REVIEW, never NO_MATCH, until the entity rules are validated with an entity Golden Case;
- any model's verdict as the identity decision or the score, and AI-assigned match probabilities;
- photo or face comparison;
- the evidence score deciding a result: ruled out, not deferred (user ruling). The [match weight's](identity-adjudication/match-weight.md) parameter set is the one set the user ruled may decide, under its guards;
- any UI;
- the human workflow ([identification, not disposition](../domain/case-and-explanation.md#identification-not-disposition)).

## What evidence is worth reading

1. **Public documents serve the match.** A fact is worth extracting only if it can support MATCH or NO_MATCH and has a counterpart on the customer record; anything else is not built, tuned or measured.
2. **What changes a Case**: HIT needs an automatic MATCH on a HIT condition; a NO_MATCH is NO_HIT; a NOT_HIT condition is NOT_APPLICABLE; the rest is REVIEW ([pair result](../domain/pair-result.md#combination-matrix), `AssessmentPolicy.Combine`). Support short of MATCH changes only review priority and the explanation. The legal stage changes the explanation and, for a page person, a condition's HIT or UNKNOWN, which combine alike unless the identity is MATCH.
3. **A wrong MATCH or NO_MATCH costs far more than a REVIEW.** A rule concludes only where the evidence is direct or its error risk is measured; the decided rate, the primary measure, is judged after that, never in its place.
4. **Synthetic sets check logic.** Decided rates on them show that the rules do what the documents say; they are not performance figures.
5. **The real Case shape** (fields, no data):
   - The customer side has a full birth date, gender, identification number with its type and issuing country, nationalities, a coded occupation, alias, title, birth place and addresses; no employer name and no relatives.
   - The vendor Profile is in English, often without a birth date, with names, gender, country rows, a relatives table, a category and free-text notes. Attached news has a dated header.
   - The case file carries the bank's recorded decision and reason per candidate row, read as an imported decision and never used as evidence.
6. **What real documents allow.** On agency releases and judgments names are mostly masked, and an age or birth date beside a full name is essentially absent, so the [stated-value rules](../domain/stated-values.md) rarely fire there. Readings too rare on real material, or without a counterpart on the customer record (company and position), are not built.

## Two halves

- **The bank host** (`Aml.Api`) alone holds Cases, customer data, the list index, every comparison, decision and report. By default it also reads news, fetches pages and asks the search provider itself, as one application.
- **The public-data platform** (`Aml.Platform`) fetches, reads and stores public text when `Platform:Url` is set on the bank host ([platform settings](platform/operations.md#platform-settings)). It never holds a customer record, a Case id, a match result or a report.
- The target (user ruling) is the bank host on-premises and the platform on [GCP in Taiwan](platform/on-gcp.md). None of `deploy/` has run against a real environment.
- The list index is on-premises because the list arrives with the Case.
- Every reviewer-facing text and the report are in Traditional Chinese, for the bank's officers in Taiwan.

## Three data flows

The bank asks for news first, then judgments, then a search, and stops once every pair is decided ([source admission](../domain/source-admission.md#order-of-the-sources)).

- **A, court judgments**: collected on a schedule, knowing no customer, and looked up by the bank by name ([court judgments](public-text-reading/court-judgments.md), [person lookup](platform/person-lookup.md)). It is the only exit where more than the name leaves.
- **B, news by URL**: the bank sends URLs, the platform fetches, reads and keeps the pages ([received URL](public-text-reading/received-url.md)). The answer is sent after the store succeeded, so the bank never holds a reading the platform cannot show again.
- **C, the grounding search**: one query at a time, holding the customer's name ([grounding search](search/grounding-search.md)). The platform keeps nothing of the query; the snapshot a Case uses and the record of the search stay with the Case. Only the pages it finds are used, never a generated answer. The provider is a third party outside the region.

Invariants:

- Customer data leaves the bank only as the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) lists.
- Every fact the platform returns carries its source and the original text it rests on. One that cannot be tied to the text is marked, not dropped silently and not repaired.
- A missing reading stays missing from the platform to the report: no default value stands in for it.

## Stored personal data

- The input files of every revision (`case_input`) are stored unmasked, so that a later re-analysis can run on them, and so is an `ANALYZE_CASE` job's payload until the job succeeds.
- `subjectRef`, the caller's opaque reference for the screened subject, appears in summaries, so it must not be a customer, account or identification number.
- The full views and the [Case report](cases/case-report.md) hold identifying data; `view=summary` holds only names. The schemas mark personal data with `x-sensitivity` ([published schemas](cases/bank-api.md#published-schemas)).
- No full identification number, address, phone, email, birth date or raw Profile notes in general application logs.
- A URL the system fetches is untrusted input and must never reach the bank's own network (`UrlGuard`, [page reading](public-text-reading/page-reading.md#url-guard)).
- Not built: authentication and authorization (the bank's Entra ID) and tamper-evident audit events.
