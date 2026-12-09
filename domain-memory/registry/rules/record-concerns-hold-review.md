---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L362-363"
    excerpt_sha256: "sha256:d9f760885f2f66a56a836c699ba9112a514d85e74a553dc4fd131b5b05bdc1e4"
  - resource: "docs/domain/identity-rules.md#L430-432"
    excerpt_sha256: "sha256:2aa5ab04fe1c9e45e8b02dff350ee3f1c5936ac6c8eb34d4af2e2551d2368010"
---
When no hard conflict fires, a suspect date of death or a death date contradicted by the deceased flag holds a person pair at REVIEW before any direct match is tried, even with an agreeing document or a date within tolerance; so does contradictory national-ID data while the document does not already conflict. With contradictory national-ID data and a document already in conflict, the conflict itself prevents a direct MATCH, stage 3 row 1 gives REVIEW, and the suspect national IDs exclude a decision by the weight. So with any of these three concerns no pair reaches MATCH, by a direct rule or by the weight. A date after the analysis date alone downgrades nothing.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
