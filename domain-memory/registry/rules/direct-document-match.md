---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L433-442"
    excerpt_sha256: "sha256:eccc0bbfc27b8acc40dd0100a2b4ff2e6ceefc081e73e446bed38a8c1d0b6c64"
---
A natural-person subject and a Person record are MATCH when a list identification agrees with the customer's in number, type and issuing country, the type is one issued to one natural person, both identifications are valid, the names are EXACT or the same reading across romanizations, and no strong counter-evidence stands against it. Type and country must be stated on both sides; a missing issuing country is never agreement. A masked, mistyped, placeholder or otherwise invalid number gives neither support nor a conflict. Date of birth, gender and nationality may be missing. An entity subject is not eligible. An unparseable Profile field does not block the rule.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
