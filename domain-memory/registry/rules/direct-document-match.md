---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/direct-matches.md#L26-30"
    excerpt_sha256: "sha256:16ce496471134955725ada7cdb93e5b86889f4a8eed1aa1f87035f1c22534dc1"
  - resource: "docs/domain/direct-matches.md#L6-6"
    excerpt_sha256: "sha256:6090a4c8c23efb9c52f0d360bee6398592b17dd5f18ded0e414a9d316f178c26"
  - resource: "docs/domain/direct-matches.md#L22-22"
    excerpt_sha256: "sha256:f0c7076819798629767cc9a8bd9ad0b2c5d173f30d539c508899472861215bb4"
---
A natural-person subject and a Person record are MATCH when a list identification agrees with the customer's in number, type and issuing country, the type is one issued to one natural person, both identifications are valid, the names are EXACT or the same reading across romanizations, and no strong counter-evidence stands against it. Type and country must be stated on both sides; a missing issuing country is never agreement. A masked, mistyped, placeholder or otherwise invalid number gives neither support nor a conflict. Date of birth, gender and nationality may be missing. An entity subject is not eligible. An unparseable Profile field does not block the rule.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
