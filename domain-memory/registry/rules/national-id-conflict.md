---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L329-329"
    excerpt_sha256: "sha256:f5fc09ede32e02e2865e21d72d54a41600c5e5dc28cc046b388d01e3f32969fe"
  - resource: "docs/domain/identity-rules.md#L338-338"
    excerpt_sha256: "sha256:6645c113ecb35e5216a1d8fb563f583c619f01a27f3d10e520f8d9d04639c8cf"
  - resource: "docs/domain/identity-rules.md#L341-345"
    excerpt_sha256: "sha256:589de45a7b996ea15e66fa9a57f8f03ab6434a562371a533a5e541d0426ee002"
  - resource: "docs/domain/identity-rules.md#L351-363"
    excerpt_sha256: "sha256:b2b0af9f081191f555aa7ccb590a6e17a3a7af91cde496dd6ff22b6d04f2195c"
---
Both sides a person with a Taiwan national ID, every number of that type valid, every Profile number differing from the customer's in at least three of the ten positions, and the customer's number absent from all the Profile's document numbers and other identifiers, is a validated hard conflict, NO_MATCH. A number is valid only with its format and check digit and no mask; a number that fails is missing. A valid different number only one or two positions away is a document conflict, REVIEW. A match on the customer's number anywhere on the Profile cancels the document conflict, without making another document type or identifier UNIQUE support. It never applies to an entity on either side, and a stated country other than Taiwan keeps the pair out. An agreeing full date of birth keeps the pair at REVIEW. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
