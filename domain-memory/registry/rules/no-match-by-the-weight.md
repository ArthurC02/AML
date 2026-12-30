---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L599-624"
    excerpt_sha256: "sha256:20a3e0df05a32f6720b1c2238f110805a3bd535d03e5d0b0e7ff663fecf634a3"
---
A person against a Person record is NO_MATCH by the weight, at stage 3 only, when all hold: a NO_MATCH threshold is set and the weight is at or below it; at least the set's minimum number of facts, never fewer than two, weigh informatively against the pair (the name alone never concludes); no evidence group is support at MEDIUM or stronger; no source-quality concern and no suspect national IDs; the Profile's date of birth is not uncertain; and the informative facts against the pair beside the name do not all rest on one document. Where the one-document guard closes the NO_MATCH, the stage 3 row decides.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
