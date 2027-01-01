---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/match-weight-rules.md#L9-11"
    excerpt_sha256: "sha256:7d703a736866d9ea11ed988c2ae26839c6b78b79d4448a8d626a559785d5f15d"
  - resource: "docs/domain/match-weight-rules.md#L18-18"
    excerpt_sha256: "sha256:f91dc2e852fdfb0cb2775e3e35cd2f135a04ecfb8519550328a18d4eec1e4479"
---
The match weight is never a probability and is never shown or described as one. It concludes only at stage 3, after the gate and the direct matches, which it never overrides; a side concludes only where its threshold is set.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
