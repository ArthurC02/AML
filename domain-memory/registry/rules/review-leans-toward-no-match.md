---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L295-298"
    excerpt_sha256: "sha256:97e9a8dc8fba42899b832c71061bc85e21b3f2214253984f9741415d6478e7a5"
  - resource: "docs/domain/screening-and-sources.md#L319-324"
    excerpt_sha256: "sha256:81d7d593fc7300c152cea49dcd722a813c0b90d0939f2887b17415d04ce8dd7b"
---
A pair whose result is REVIEW leans toward NO_MATCH when its identity decision is REVIEW with evidence against without support and every condition that is HIT or UNKNOWN, at least one, is adverse media. The leaning concludes nothing: the result stays REVIEW, the pair is not a decided pair, and only its wording changes. The rules give the leaning, never the evidence score; a Sanction, PEP, RCA or other list type among the conditions, or a pair with nothing to compare, has no leaning toward NO_MATCH, and a PROBABLE_MATCH never leans toward NO_MATCH.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity REVIEW with evidence against without support and one adverse media condition HIT: REVIEW, leaning toward NO_MATCH.
- The same identity decision with a Sanction condition UNKNOWN among them: REVIEW, no leaning.
