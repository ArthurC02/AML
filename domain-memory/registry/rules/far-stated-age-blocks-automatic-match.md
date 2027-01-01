---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/stated-values.md#L25-26"
    excerpt_sha256: "sha256:1f635e6633fce31f4fd68a77959afc96b3f361bcc1a88a9a262cbfdb5536465f"
---
One far age read for the Profile person in a source, certain or uncertain, blocks every automatic MATCH. The stated-value conflict needs at least one certain far age read next to a full name form and no compatible age anywhere, so an uncertain far age alone, or a far age beside a compatible one, ends at REVIEW (PROBABLE_MATCH beside an agreeing identification), never MATCH and never NO_MATCH.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)

# Examples
- A source gives an approximate age far from the customer's beside the Profile name, with an agreeing unique document: PROBABLE_MATCH, not MATCH.
- A certain far age and a compatible age in the same source: REVIEW, not NO_MATCH.
