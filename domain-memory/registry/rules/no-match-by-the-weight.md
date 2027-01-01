---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/match-weight-rules.md#L44-64"
    excerpt_sha256: "sha256:a5ae8b9f26c6a2dc0f00872e22e9cc1ec84f15930e3d576b008472d20ef7d448"
---
A person against a Person record is NO_MATCH by the weight, at stage 3 only, when all hold: a NO_MATCH threshold is set and the weight is at or below it; at least the set's minimum number of facts, never fewer than two, weigh informatively against the pair (the name alone never concludes); no evidence group is support at MEDIUM or stronger; no source-quality concern and no suspect national IDs; the Profile's date of birth is not uncertain; and the informative facts against the pair beside the name do not all rest on one document. Where the one-document guard closes the NO_MATCH, the stage 3 row decides.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
