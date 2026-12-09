---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L336-336"
    excerpt_sha256: "sha256:773316f24710154085e0325908337fab6f13f5b75ffae5c29d8ead730e1c66be"
---
The gate checks in a fixed order, the first rule that fires winning: death before birth, impossible age, the date-of-birth conflict, the stated-value conflict, opposite genders, the national-ID conflict, and last the pending impossible role, so a pending rule never hides a validated one.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
