---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L343-343"
    excerpt_sha256: "sha256:35a9115dcf24a6dafb9b329c6e231904bbf7a65d64bed2335cf12752fe275a58"
  - resource: "docs/domain/identity-rules.md#L350-351"
    excerpt_sha256: "sha256:686124ce39d9392a9c64cba719f11aaa692affb61b8ad027d56afc459fe1e7da"
  - resource: "docs/domain/identity-rules.md#L362-374"
    excerpt_sha256: "sha256:55526586ff3212c5667eec55cab1e72a8dfc68b875c3be8bfdb848288d5f8e0a"
---
The Profile's latest possible death day more than two calendar years before the customer's earliest possible birth day, both sides a person, is a validated hard conflict, NO_MATCH. Exactly two years does not suffice, and two year-only values need a gap of at least three years. It never applies to an entity on either side. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
