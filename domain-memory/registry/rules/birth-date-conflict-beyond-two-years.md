---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L337-338"
    excerpt_sha256: "sha256:bf3eed35a8ed359c18ef15699471d41b813ec321a337eb86f72fae7f92dd30f6"
  - resource: "docs/domain/identity-rules.md#L362-374"
    excerpt_sha256: "sha256:55526586ff3212c5667eec55cab1e72a8dfc68b875c3be8bfdb848288d5f8e0a"
---
Every Profile date of birth more than two years from the customer's is a validated hard conflict, NO_MATCH: with full dates on both sides when none fits the calendar pattern, and the same at year or month precision. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
