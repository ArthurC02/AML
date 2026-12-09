---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L331-331"
    excerpt_sha256: "sha256:35a9115dcf24a6dafb9b329c6e231904bbf7a65d64bed2335cf12752fe275a58"
  - resource: "docs/domain/identity-rules.md#L338-339"
    excerpt_sha256: "sha256:686124ce39d9392a9c64cba719f11aaa692affb61b8ad027d56afc459fe1e7da"
  - resource: "docs/domain/identity-rules.md#L351-363"
    excerpt_sha256: "sha256:b2b0af9f081191f555aa7ccb590a6e17a3a7af91cde496dd6ff22b6d04f2195c"
---
The Profile's latest possible death day more than two calendar years before the customer's earliest possible birth day, both sides a person, is a validated hard conflict, NO_MATCH. Exactly two years does not suffice, and two year-only values need a gap of at least three years. It never applies to an entity on either side. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
