---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/case-and-explanation.md#L166-166"
    excerpt_sha256: "sha256:fd1c84a7ac1cd3fbce850c14ce1906bbdf4cdf9a4dd07ca595cb11fb15f7265f"
  - resource: "docs/domain/identity-rules.md#L29-29"
    excerpt_sha256: "sha256:646fa9600ab4ca5db5e7457f3e0f94b5f719faaa7b894c4d585433f5e3333443"
  - resource: "docs/domain/screening-and-sources.md#L206-206"
    excerpt_sha256: "sha256:891ad75845420c541eeeb30199d97191c2ddaa41547f96cbcf6990ca477ec5fa"
---
No model output is a decision, a score or one of its items, and there is no match probability; a model may only read fields and facts from text, and what it reads enters a rule as an input whose worth the rule fixes.

# Relations
- Contexts: [case](/contexts/case)
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
