---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/pair-result.md#L43-43"
    excerpt_sha256: "sha256:4c6c07d6648c7da9dfc60fcf0540caa9c1a23747cb571aed586e2def69b6e676"
  - resource: "docs/domain/pair-result.md#L50-57"
    excerpt_sha256: "sha256:96213a91d7c5e52512d48097bf9f8c592886385f36cdebb8129dbe94677f25a5"
  - resource: "docs/domain/pair-result.md#L64-71"
    excerpt_sha256: "sha256:a5b0ad70caae1c8e18a25bf9bce6b75463edf68a82428e4735af6669ac57ede5"
---
A pair whose result is REVIEW leans toward MATCH, whatever the list type, when its identity decision is PROBABLE_MATCH resting on a unique identifier or strong support (stage 3 row 2 or 3, an equal registration or IMO number that does not conclude included) and nothing that refuses a MATCH stands beside it: against a person record no strong counter-evidence and a settled identification evidence; against an organisation or ship record no differing identifier of another kind and no second number of the same registry. The leaning concludes nothing: the result stays REVIEW and the pair is not a decided pair. The two leanings never meet on one pair. A MATCH whose condition is UNKNOWN is REVIEW without a leaning.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity PROBABLE_MATCH on an agreeing unique identifier with a Sanction condition HIT and no strong counter-evidence: REVIEW, leaning toward MATCH.
- Identity PROBABLE_MATCH on stage 3 row 4, or beside strong counter-evidence: REVIEW, no leaning.
