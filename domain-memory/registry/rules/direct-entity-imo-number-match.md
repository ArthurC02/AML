---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L463-463"
    excerpt_sha256: "sha256:70400bd9f8e236af1d0622400020f0c9c617c881e3a7464041c0dc07be5c3aa2"
  - resource: "docs/domain/identity-rules.md#L479-482"
    excerpt_sha256: "sha256:700e12565ba8fea885bd283f24d0059cf07641f28a96e2b0cd0caf339166ff23"
  - resource: "docs/domain/identity-rules.md#L486-487"
    excerpt_sha256: "sha256:27daf787b1b6c3459c33c9dea59131a41514184b074d3c5cebb991ae358e4f34"
---
A ship subject against a vessel record is MATCH, before the hard conflict gate, when an IMO number is equal on both sides whatever the flag, is seven digits passing the IMO check digit, and is the only IMO number on each side. An equal number that fails any condition, or is held by a company, aircraft, other record or a legal person, is PROBABLE_MATCH. An equal valid identifier beside comparable numbers of the other kind that differ on the two sides stays PROBABLE_MATCH; a number of the other kind on one side only does not block. On a vessel record, between two ships, the pair concludes on the IMO number, also beside an equal registration number that is not valid.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
