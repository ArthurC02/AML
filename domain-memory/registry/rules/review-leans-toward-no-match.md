---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/pair-result.md#L43-48"
    excerpt_sha256: "sha256:f6f950a3e3554ce73d5f547e9cba2a8b46002d89b1487554d05ada4956fd6799"
  - resource: "docs/domain/pair-result.md#L61-71"
    excerpt_sha256: "sha256:b2836705b9dabf90cb62a6378c4c7d62e459b4d6c74cc4dcdc8d77ea85540e68"
---
A pair whose result is REVIEW leans toward NO_MATCH when its identity decision is REVIEW with evidence against without support and every condition that is HIT or UNKNOWN, at least one, is adverse media. The leaning concludes nothing: the result stays REVIEW, the pair is not a decided pair, and only its wording changes. The rules give the leaning, never the evidence score; a Sanction, PEP, RCA or other list type among the conditions, or a pair with nothing to compare, has no leaning toward NO_MATCH, and a PROBABLE_MATCH never leans toward NO_MATCH.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity REVIEW with evidence against without support and one adverse media condition HIT: REVIEW, leaning toward NO_MATCH.
- The same identity decision with a Sanction condition UNKNOWN among them: REVIEW, no leaning.
