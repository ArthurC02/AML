---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L72-72"
    excerpt_sha256: "sha256:e6460fb52c64765dce23e8b79a01a61e8fd66a4d30397006bd34a8fe8e35da15"
  - resource: "docs/domain/identity-rules.md#L84-85"
    excerpt_sha256: "sha256:eafa85fd687968d78639376517e3c2485568b84956e48dd9fc45ce7578a53542"
  - resource: "docs/domain/identity-rules.md#L94-109"
    excerpt_sha256: "sha256:9889a6a26aa8310fd2fa2c80ed1c91bf8cbd2cca85fc37514107897743c91181"
---
The Profile's latest possible death day more than two calendar years before the customer's earliest possible birth day, both sides a person, is a validated hard conflict, NO_MATCH. Exactly two years does not suffice, and two year-only values need a gap of at least three years. It never applies to an entity on either side. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
