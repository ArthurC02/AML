---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L338-338"
    excerpt_sha256: "sha256:6fb5241d74ea1b3ae7239672803159a5752b66c6198db221eef9c1447ed604e7"
  - resource: "docs/domain/identity-rules.md#L347-347"
    excerpt_sha256: "sha256:6645c113ecb35e5216a1d8fb563f583c619f01a27f3d10e520f8d9d04639c8cf"
  - resource: "docs/domain/identity-rules.md#L350-354"
    excerpt_sha256: "sha256:b9524328c4722f77b5fa4095c15b5748f8e32348933d6df42b220334ecbacae5"
  - resource: "docs/domain/identity-rules.md#L359-371"
    excerpt_sha256: "sha256:55526586ff3212c5667eec55cab1e72a8dfc68b875c3be8bfdb848288d5f8e0a"
---
Both sides a person with a Taiwan national ID, every number of that type valid, every Profile number differing from the customer's in at least three of the ten positions, and the customer's number written in none of the Profile's identification numbers and other identifiers, is a validated hard conflict, NO_MATCH. A number is valid only with its format and check digit and no mask; a number that fails is missing. A valid different number only one or two positions away is an identification conflict, REVIEW. The customer's number written inside any of the Profile's identification numbers or other identifiers, whatever stands beside it but with no mask marker among its ten characters, cancels the identification conflict and does nothing else: it is never identification support nor a direct match by itself, and makes no other identification type or identifier UNIQUE support; the Profile's notes and names are not read for it. It never applies to an entity on either side, and a stated country other than Taiwan keeps the pair out. An agreeing full date of birth keeps the pair at REVIEW. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
