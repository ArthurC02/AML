---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L107-109"
    excerpt_sha256: "sha256:2741eae35a8d3c50f11b0b88ced67f1d959a07e0f33b39ef32dc070a689eab10"
---
When no hard conflict fires, a suspect date of death or a death date contradicted by the deceased flag holds a person pair at REVIEW before any direct match is tried, even with an agreeing identification or a date within tolerance; so does contradictory national-ID data while the identification does not already conflict. With contradictory national-ID data and an identification already in conflict, the conflict itself prevents a direct MATCH, stage 3 row 1 gives REVIEW, and the suspect national IDs exclude a decision by the weight. So with any of these three concerns no pair reaches MATCH, by a direct rule or by the weight. A date after the analysis date alone downgrades nothing.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
