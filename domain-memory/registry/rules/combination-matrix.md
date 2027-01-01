---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/pair-result.md#L9-22"
    excerpt_sha256: "sha256:65542a020f1670a689ff5e10654a068a0d5ae0cab45ba967d6e28287fd5d4255"
  - resource: "src/Aml.Core/Cases/Assessment/Assessment.cs#L22-27"
    excerpt_sha256: "sha256:4ce1f12af11dd1e0a839787d56d0ca4b071890d33635e654b0d7dc2d94001594"
---
A pair's result is decided from the source condition and the identity decision alone, the same for every list type: a condition that is not hit gives NOT_APPLICABLE; a hit condition with identity MATCH gives HIT; otherwise identity NO_MATCH gives NO_HIT and any other identity decision gives REVIEW.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Sanction condition HIT with identity NO_MATCH gives NO_HIT, not a review.
- Condition UNKNOWN with identity MATCH gives REVIEW.
