# Glossary

The words of the domain whose meaning here is narrower than, or different from, the everyday one. The values of a state or code are not listed here: `Core/Cases/Codes/CodeCatalog.cs` joins every Context's code table, served by `GET /api/v1/codes`, and is the reference for them.
How a term relates to BIAN and FIBO: [standards](standards.md).

## Terms

- **Screened subject**: the customer or related party actually compared with a Profile; comparisons use only that person's data. Other people in the Case (such as the account holder when the alert is on a related party) are case context only.
- **Related party (關聯方)**: a person screened together with the customer in a Case. Not the list type RCA, which is a PEP's relative or close associate.
- **Alert (警示)**: one distinct Profile matched by the customer or a related party; aliases and repeated rows do not add alerts. An alert is a possible match, a word of the Wolfsberg sanctions screening guidance (2019): its result confirms it (HIT), discounts it (NO_HIT, NOT_APPLICABLE) or leaves it to a person (REVIEW). Not a monitoring alert of the operations.
- **Alert prerequisite**: NAME, NATIONALITY, GENDER; compared and shown, never counted as support ([alert prerequisites](comparison-rules.md#alert-prerequisites-and-direct-identifiers)).
- **EvidenceGroup**: correlated evidence for one identity dimension.
- **Party identification**: what identifies a party or a listed Profile by a number: an identity document (national ID, passport), a registration number or an IMO number, with its type and issuing country; compared as IDENTITY_DOCUMENT or ENTITY_IDENTIFIER evidence.
- **Direct identifier**: full DOB or comparable identification key, usable only when present on both sides; birth year or age alone does not count ([direct identifiers](comparison-rules.md#alert-prerequisites-and-direct-identifiers)).
- **HardConflict**: approved, source-supported conflict that can exclude a pair ([hard conflict gate](identity-rules.md#hard-conflict-gate)).
- **PROBABLE_MATCH**: an internal classification of a REVIEW with high priority; never an external result.
- **Leaning**: what a REVIEW pair's evidence points to; concludes nothing ([pair result](pair-result.md#leaning-of-a-review)).
- **NOT_EVALUATED**: as a Case result, marks an incomplete analysis ([revisions](case-and-explanation.md#revisions)). Queued, running and failed work is the job's status, not the Case's.
- **Missing, unparseable**: an absent value is a missing field; an unreadable value is an `UNPARSEABLE` finding. Neither is an empty string.
- **Imported decision**: a decision imported from a legacy or external process. **System decision**: an automated result of the system's rules.
- **DispositionRecommendation**: Article 22 recommendation, ON_LIST (符合名單) or NOT_ON_LIST (非名單), separate from identity.
- **Verification (查核)**: a check (employment, region, identity, judgment party, other) of what the evidence leaves open, performed and recorded outside the system with its result; the system only lists those a pair raises as pending.
- **Lineage**: what an analysis revision was computed from ([lineage](case-and-explanation.md#lineage)).
- **SIE**: state-owned or state-invested enterprise, a list type. **SIP**: Dow Jones Special Interest Person; mapped by subcategory, not SIE.
- **Predicate offence**: a crime producing proceeds that can be laundered; counts as AML-related.
- **Delivered judgment (已宣判)**: any instance has ruled, final or not; indictment, procedural rulings and investigation do not count.
- **Case report (案件報告)**: one analysis revision of a Case restated for a person to read as the answers of the bank's KYC PoC workbook; it adds nothing, decides nothing and knows no file format. A **report sink** writes it in one format.
- **Document**: one public text stored and read by its id: a web page received or found by its URL, or a court judgment. "Page" names only the web page itself, its URL and its assessment, and a page of a paged answer.
- **Allowed**, **held** and **kept**: a search result is allowed when its host is on the allowlist; a document only a search submitted is held for a bounded time; a document received by its URL is kept.
- **Query**, **court judgment**, **lookup** and **judgment coverage**: [contexts and boundaries: terms](contexts-and-boundaries.md#terms).
