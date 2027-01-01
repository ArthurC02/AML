---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L77-77"
    excerpt_sha256: "sha256:9524454c7fdbfacbf08aa93b6591cb0c9d6fe4701098b3fbe7dec3fe0b62cb92"
  - resource: "docs/domain/identity-rules.md#L84-84"
    excerpt_sha256: "sha256:6645c113ecb35e5216a1d8fb563f583c619f01a27f3d10e520f8d9d04639c8cf"
  - resource: "docs/domain/identity-rules.md#L87-90"
    excerpt_sha256: "sha256:818e5c6590ad69ab280324c7a0d287c055e0fc8c1ff3c84f31bb3e93c4aaf0db"
  - resource: "docs/domain/identity-rules.md#L94-109"
    excerpt_sha256: "sha256:9889a6a26aa8310fd2fa2c80ed1c91bf8cbd2cca85fc37514107897743c91181"
---
Both sides a person with a Taiwan national ID, every number of that type valid, every Profile number differing from the customer's in at least three of the ten positions, and the customer's number written in none of the Profile's identification numbers and other identifiers, is a validated hard conflict, NO_MATCH. A number is valid only with its format and check digit and no mask; a number that fails is missing. A valid different number only one or two positions away is an identification conflict, REVIEW. The customer's number written inside any of the Profile's identification numbers or other identifiers, whatever stands beside it but with no mask marker among its ten characters, cancels the identification conflict and does nothing else: it is never identification support nor a direct match by itself; the Profile's notes and names are not read for it. It never applies to an entity on either side, and a stated country other than Taiwan keeps the pair out. An agreeing full date of birth keeps the pair at REVIEW. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
