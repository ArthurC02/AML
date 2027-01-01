---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L80-81"
    excerpt_sha256: "sha256:df0f40046094da075b886461b6ac589f22dd59d38c20450bc7b8fb1fc29a3ce1"
---
Only validated rules of the hard conflict gate close a pair automatically; a pending rule still fires and records its reason but holds the pair at REVIEW. A rule is validated by a Golden Case or by the user's decision. A confirmed hard conflict is never offset by weak supporting attributes.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
