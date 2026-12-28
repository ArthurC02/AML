---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L246-248"
    excerpt_sha256: "sha256:3e7ae075a1359db69c4d90ae58fdd1bb31b1208e40bb1470f2043c50d0cdc64d"
---
One far age read for the Profile person in a source, certain or uncertain, blocks every automatic MATCH. The stated-value conflict needs at least one certain far age read next to a full name form and no compatible age anywhere, so an uncertain far age alone, or a far age beside a compatible one, ends at REVIEW (PROBABLE_MATCH beside an agreeing identification), never MATCH and never NO_MATCH.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)

# Examples
- A source gives an approximate age far from the customer's beside the Profile name, with an agreeing unique document: PROBABLE_MATCH, not MATCH.
- A certain far age and a compatible age in the same source: REVIEW, not NO_MATCH.
