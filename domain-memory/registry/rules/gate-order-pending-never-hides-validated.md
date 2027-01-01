---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L68-78"
    excerpt_sha256: "sha256:47c85ad3936f60fcbb0148e9f6034d88f6968a40c7a355535c09d40d4a86c88f"
---
The gate checks in a fixed order, the first rule that fires winning: death before birth, impossible age, the date-of-birth conflict, the stated-value conflict, opposite genders, the national-ID conflict, and last the pending impossible role, so a pending rule never hides a validated one.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
