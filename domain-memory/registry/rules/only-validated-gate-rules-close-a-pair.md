---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L333-335"
    excerpt_sha256: "sha256:ede0c4737570a0d9908b5d9fc2a0455211d4ecb565800ead94376b73112ab89d"
---
Only validated rules of the hard conflict gate close a pair automatically; a pending rule still fires and records its reason but holds the pair at REVIEW. A rule is validated by a Golden Case or by the user's decision. A confirmed hard conflict is never offset by weak supporting attributes.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
