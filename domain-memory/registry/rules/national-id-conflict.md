---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L329-329"
    excerpt_sha256: "sha256:a920ee1882452d68d20c366644268e81e8d683b03aa86dae821c2836e4b45b5c"
  - resource: "docs/domain/identity-rules.md#L338-338"
    excerpt_sha256: "sha256:6645c113ecb35e5216a1d8fb563f583c619f01a27f3d10e520f8d9d04639c8cf"
  - resource: "docs/domain/identity-rules.md#L341-345"
    excerpt_sha256: "sha256:81660d813fe4a840a0fa84ee29a894a1af0e3349c3f60f918a75c5714ae5f00d"
  - resource: "docs/domain/identity-rules.md#L351-363"
    excerpt_sha256: "sha256:b2b0af9f081191f555aa7ccb590a6e17a3a7af91cde496dd6ff22b6d04f2195c"
---
Both sides a person with a Taiwan national ID, every number of that type valid, every Profile number differing from the customer's in at least three of the ten positions, and the customer's number written in none of the Profile's document numbers and other identifiers, is a validated hard conflict, NO_MATCH. A number is valid only with its format and check digit and no mask; a number that fails is missing. A valid different number only one or two positions away is a document conflict, REVIEW. The customer's number written inside any of the Profile's document numbers or other identifiers, whatever stands beside it but with no mask marker among its ten characters, cancels the document conflict and does nothing else: it is never document support nor a direct match by itself, and makes no other document type or identifier UNIQUE support; the Profile's notes and names are not read for it. It never applies to an entity on either side, and a stated country other than Taiwan keeps the pair out. An agreeing full date of birth keeps the pair at REVIEW. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
