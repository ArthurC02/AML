---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L373-374"
    excerpt_sha256: "sha256:b8a24dac2054f6d1674473bd328b2a5fbe8c3a32eb53c57de4777e9296ee2a06"
  - resource: "docs/domain/identity-rules.md#L440-441"
    excerpt_sha256: "sha256:61703f6174b668e77a42d3977237efd08b5cc1cecd603c4c78f7e09af640e901"
---
When no hard conflict fires, a suspect date of death or a death date contradicted by the deceased flag holds a person pair at REVIEW before any direct match is tried, even with an agreeing identification or a date within tolerance; so does contradictory national-ID data while the identification does not already conflict. With contradictory national-ID data and an identification already in conflict, the conflict itself prevents a direct MATCH, stage 3 row 1 gives REVIEW, and the suspect national IDs exclude a decision by the weight. So with any of these three concerns no pair reaches MATCH, by a direct rule or by the weight. A date after the analysis date alone downgrades nothing.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
