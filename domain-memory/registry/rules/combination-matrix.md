---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L268-278"
    excerpt_sha256: "sha256:34b0755cefd17f715dfefd7cb175373161aab3cf25fd8312b51166b44eb74f8d"
  - resource: "src/Aml.Core/Assessment/Assessment.cs#L38-52"
    excerpt_sha256: "sha256:8f936dc24bae8d825f93d30b39b039eb8cf417437019c20e4e3f21b0db10d77b"
---
A pair's result is decided from the source condition and the identity decision alone, the same for every list type: a condition that is not hit gives NOT_APPLICABLE; a hit condition with identity MATCH gives HIT; otherwise identity NO_MATCH gives NO_HIT and any other identity decision gives REVIEW.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Sanction condition HIT with identity NO_MATCH gives NO_HIT, not a review.
- Condition UNKNOWN with identity MATCH gives REVIEW.
