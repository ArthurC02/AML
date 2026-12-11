---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L268-278"
    excerpt_sha256: "sha256:9e6e2c27c322476a5138dd4703f1c451cec75157761b18c92658b916771b09ea"
  - resource: "src/Aml.Core/Cases/Assessment/Assessment.cs#L40-50"
    excerpt_sha256: "sha256:71d7759381a846d7295d0a25bd9c789cf589526a4d4b1beb9a30b86b6271fb28"
---
A pair's result is decided from the source condition and the identity decision alone, the same for every list type: a condition that is not hit gives NOT_APPLICABLE; a hit condition with identity MATCH gives HIT; otherwise identity NO_MATCH gives NO_HIT and any other identity decision gives REVIEW.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Sanction condition HIT with identity NO_MATCH gives NO_HIT, not a review.
- Condition UNKNOWN with identity MATCH gives REVIEW.
