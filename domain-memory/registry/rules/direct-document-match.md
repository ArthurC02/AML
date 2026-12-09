---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L422-433"
    excerpt_sha256: "sha256:fc961bef5af891bd3800c02814ff3940b3a6d630b1f8daf36e0a4600d7f0a667"
---
A natural-person subject and a Person record are MATCH when a list document agrees with the customer's in number, type and issuing country, the type is one issued to one natural person, both documents are valid, the names are EXACT or the same reading across romanizations, and no strong counter-evidence stands against it. Type and country must be stated on both sides; a missing issuing country is never agreement. A masked, mistyped, placeholder or otherwise invalid number gives neither support nor a conflict. Date of birth, gender and nationality may be missing. An entity subject is not eligible. An unparseable Profile field does not block the rule.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
