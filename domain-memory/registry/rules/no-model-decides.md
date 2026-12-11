---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/case-and-explanation.md#L166-166"
    excerpt_sha256: "sha256:e428a5974da66369f9e8a67073acb8ec8ef46bf7335c1d9b2a8f33e70ac0a36d"
  - resource: "docs/domain/identity-rules.md#L29-29"
    excerpt_sha256: "sha256:646fa9600ab4ca5db5e7457f3e0f94b5f719faaa7b894c4d585433f5e3333443"
  - resource: "docs/domain/screening-and-sources.md#L206-206"
    excerpt_sha256: "sha256:0ebda212f100ed9a3346af59d742cef269da600c335b50eac369d05aedadb170"
---
No model output is a decision, a score or one of its items, and there is no match probability; a model may only read fields and facts from text, and what it reads enters a rule as an input whose worth the rule fixes.

# Relations
- Contexts: [case](/contexts/case)
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
