---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L590-615"
    excerpt_sha256: "sha256:02e0adc6021eb6612f6ab75ca3d2fb285770bbedc604d53d59fcc8c719f44410"
---
A person against a Person record is NO_MATCH by the weight, at stage 3 only, when all hold: a NO_MATCH threshold is set and the weight is at or below it; at least the set's minimum number of facts, never fewer than two, weigh informatively against the pair (the name alone never concludes); no evidence group is support at the blocking strength, which is never above HIGH; no source-quality concern and no suspect national IDs; the Profile's date of birth is not uncertain; and the informative facts against the pair beside the name do not all rest on one document. Where the one-document guard closes the NO_MATCH, the stage 3 row decides.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
