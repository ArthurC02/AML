---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L325-326"
    excerpt_sha256: "sha256:bf3eed35a8ed359c18ef15699471d41b813ec321a337eb86f72fae7f92dd30f6"
  - resource: "docs/domain/identity-rules.md#L351-363"
    excerpt_sha256: "sha256:b2b0af9f081191f555aa7ccb590a6e17a3a7af91cde496dd6ff22b6d04f2195c"
---
Every Profile date of birth more than two years from the customer's is a validated hard conflict, NO_MATCH: with full dates on both sides when none fits the calendar pattern, and the same at year or month precision. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
