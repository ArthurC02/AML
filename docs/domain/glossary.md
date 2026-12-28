# Glossary

The words of the domain and the values its states take, one statement a line or a table row. This is their home: the other documents link here instead of restating a term. How a rule that uses a term works is in the feature specification the term links to.

## Terms

- **Code catalog**: the meaning of every code the system emits (reason codes, evidence details, findings, problem types), served by `GET /api/v1/codes`; it is the reference for codes, ahead of any list in these documents.
- **Lineage**: what an analysis revision was computed from: input file hashes, Profile list versions and rule-set versions.
- **EvidenceGroup**: correlated evidence for one identity dimension.
- **HardConflict**: approved, source-supported conflict that can exclude a pair; the rules are listed in the [hard conflict gate](identity-rules.md#hard-conflict-gate).
- **PROBABLE_MATCH**: internal high-priority REVIEW classification.
- **Leaning**: what a REVIEW pair's evidence points to; concludes nothing ([leaning of a REVIEW](screening-and-sources.md#leaning-of-a-review)).
- **Imported decision**: a decision imported from a legacy or external process.
- **System decision**: an automated result of the system's rules, as opposed to an imported decision.
- **Screened subject**: the customer or related party actually compared with a Profile; comparisons use only that person's data. Other people in the Case (e.g. the account holder when the alert is on a related party) are case context only.
- **Related party (關聯方)**: a person screened together with the customer in a Case. Not the list type RCA.
- **Alert (警示)**: one distinct Profile matched by the customer or a related party; aliases and repeated rows do not add alerts. An alert is a possible match, a word of the Wolfsberg sanctions screening guidance (2019): its result confirms it (HIT), discounts it (NO_HIT, NOT_APPLICABLE) or leaves it to a person (REVIEW). Not a monitoring alert of the operations.
- **Alert prerequisite**: NAME, NATIONALITY, GENDER; compared and shown, never counted as support ([alert prerequisites](identity-rules.md#alert-prerequisites-and-direct-identifiers)).
- **Party identification**: what identifies a party or a listed Profile by a number: an identity document (national ID, passport), a registration number or an IMO number, with its type and issuing country; compared as DOCUMENT or ENTITY_IDENTIFIER evidence. BIAN and ISO 20022 call it PartyIdentification; FIBO splits it into identity document and registration identifier.
- **Direct identifier**: full DOB or comparable identification key, usable only when present on both sides; birth year or age alone does not count ([direct identifiers](identity-rules.md#alert-prerequisites-and-direct-identifiers)).
- **DispositionRecommendation**: Article 22 recommendation, ON_LIST (符合名單) or NOT_ON_LIST (非名單), separate from identity.
- **Verification (查核)**: a check (employment, region, identity, judgment party, other) of what the evidence leaves open, performed and recorded outside the system with its result; the system only lists those a pair raises as pending. The word is BIAN's: the outcome of a verification routine.
- **PEP**: politically exposed person.
- **RCA**: a PEP's relative or close associate.
- **SIE**: state-owned or state-invested enterprise.
- **SIP**: Dow Jones Special Interest Person; mapped by subcategory, not SIE.
- **Predicate offence**: a crime producing proceeds that can be laundered; counts as AML-related.
- **Delivered judgment (已宣判)**: any instance has ruled, final or not; indictment, procedural rulings and investigation do not count.
- **Case report (案件報告)**: one analysis revision of a Case restated for a person to read as the answers of the bank's KYC PoC workbook, a page for each alert and one for the whole Case; it adds nothing and decides nothing. It holds identifying data and knows no file format.
- **Report sink**: what writes a Case report in one format (xlsx today). The report is built once; each sink writes it its own way, and a new format is one more sink.
- **Document**: one public text stored and read by its id: a web page received or found by its URL, or a court judgment. "Page" names only the web page itself, its URL and what was judged of it, and a page of a paged answer.
- **Allowed**, **held** and **kept**: a search result is allowed when its host is on the allowlist; a document only a search submitted is held for a bounded time; a document received by its URL is kept.
- **Query**, **court judgment**, **lookup** and **judgment coverage**: [contexts and boundaries: terms](contexts-and-boundaries.md#terms).

## States

| Kind | Values |
|---|---|
| Identity | `NO_MATCH \| REVIEW \| PROBABLE_MATCH \| MATCH`; MATCH on direct identification evidence, an uncommon name with its full birth date, the same identification and full birth date, a legal person's equal registration or IMO number, or the guarded match weight at its parameter set's thresholds ([identity rules: outcomes](identity-rules.md#outcomes)) |
| Source condition | `HIT \| NOT_HIT \| UNKNOWN` |
| List type | `SANCTION \| PEP \| RCA \| SIE \| OFFICIAL_WANTED_LIST \| OTHER_OFFICIAL_LIST \| ADVERSE_MEDIA \| UNKNOWN` |
| Comparison | `EXACT \| PARTIAL \| CONFLICT \| UNCERTAIN \| SUBJECT_MISSING \| PROFILE_MISSING` |
| Source flag | `YES \| NO \| MISSING \| UNPARSEABLE` |
| AML relevance | `UNRELATED \| UNCERTAIN` |
| Disposition recommendation | `ON_LIST \| NOT_ON_LIST` |
| Pair screening | `HIT \| NO_HIT \| REVIEW \| NOT_APPLICABLE \| NOT_EVALUATED`; a Case result `NOT_EVALUATED` marks an incomplete analysis ([revisions](case-and-explanation.md#revisions)); queued, running and failed work is the job's status ([job statuses](../feature/pipeline-api-and-batch.md#durable-batch-execution)) |
| Value state | `PRESENT \| AMBIGUOUS`; an absent value is a missing field, an unreadable value is an `UNPARSEABLE` finding |
| Case | `OPEN \| IN_REVIEW \| CLOSED` |
