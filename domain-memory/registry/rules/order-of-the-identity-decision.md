---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L495-502"
    excerpt_sha256: "sha256:bea296b95c92f93983e2c3d3451da77c825136bde704cc436e0ff398c8352451"
---
The identity decision runs in a fixed order: for a record that is not a Person record, the entity decision, before the gate; the hard conflict gate (NO_MATCH when a validated rule fires without a downgrade, otherwise REVIEW; where no rule fires, the three record concerns hold the pair at REVIEW here); the direct document match (MATCH); the direct name and birth match (MATCH); the direct document and birth match (MATCH); the stage 3 table (PROBABLE_MATCH or REVIEW by its rows); at stage 3, for a person against a Person record, the match weight past a threshold under its guards (MATCH or NO_MATCH); otherwise REVIEW.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
