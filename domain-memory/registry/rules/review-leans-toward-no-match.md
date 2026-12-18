---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L294-297"
    excerpt_sha256: "sha256:97e9a8dc8fba42899b832c71061bc85e21b3f2214253984f9741415d6478e7a5"
  - resource: "docs/domain/screening-and-sources.md#L306-310"
    excerpt_sha256: "sha256:5c9beab5d67698a9c114b6f14858ff677978bcb1b984ec97357241cea369ab57"
---
A pair whose result is REVIEW leans toward NO_MATCH when its identity decision is REVIEW with evidence against without support and every condition that is HIT or UNKNOWN, at least one, is adverse media. The leaning concludes nothing: the result stays REVIEW, the pair is not a decided pair, and only its wording changes. The rules give the leaning, never the evidence score; a Sanction, PEP, RCA or other list type among the conditions, a PROBABLE_MATCH, or a pair with nothing to compare has none.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity REVIEW with evidence against without support and one adverse media condition HIT: REVIEW, leaning toward NO_MATCH.
- The same identity decision with a Sanction condition UNKNOWN among them: REVIEW, no leaning.
