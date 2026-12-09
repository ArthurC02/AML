---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L23-23"
    excerpt_sha256: "sha256:3b4dc525cac39265af4cc4761ec9d2113200e8a73f8a568bb8d3e58899b1c9ca"
  - resource: "docs/domain/identity-rules.md#L319-319"
    excerpt_sha256: "sha256:421c0e95e25524898ea102417da629f71ebc833edc360b181bc284ff4f4fa383"
---
NO_MATCH is concluded only by a validated rule of the hard conflict gate that no downgrade holds, or by the match weight at stage 3 under its guards; before stage 3 the gate is the one list of rules that may close a pair as different persons.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
