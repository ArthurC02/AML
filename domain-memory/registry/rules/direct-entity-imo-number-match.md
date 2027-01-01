---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/legal-persons.md#L22-22"
    excerpt_sha256: "sha256:3a16ba929e3140b6e3daa9a5940834137123dfad835c727b6bac6df00d374d3e"
  - resource: "docs/domain/legal-persons.md#L49-52"
    excerpt_sha256: "sha256:e9e64573245cb109240a6f540615ead113f0ef777d63fae0bf8328bb74406cbc"
  - resource: "docs/domain/legal-persons.md#L56-57"
    excerpt_sha256: "sha256:27daf787b1b6c3459c33c9dea59131a41514184b074d3c5cebb991ae358e4f34"
---
A ship subject against a vessel record is MATCH, before the hard conflict gate, when an IMO number is equal on both sides whatever the flag, is seven digits passing the IMO check digit, and is the only IMO number on each side. An equal number that fails any condition, or is held by a company, aircraft, other record or a legal person, is PROBABLE_MATCH. An equal valid identifier beside comparable numbers of the other kind that differ on the two sides stays PROBABLE_MATCH; a number of the other kind on one side only does not block. On a vessel record, between two ships, the pair concludes on the IMO number, also beside an equal registration number that is not valid.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
