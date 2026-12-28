---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L340-346"
    excerpt_sha256: "sha256:88910b7d3752bb26345eaf321bad30b13fe415de2da3fed42783653831f23e75"
  - resource: "docs/domain/screening-and-sources.md#L348-348"
    excerpt_sha256: "sha256:c087a0556011ddbe59a2beaead8bc04a07023e6be496576d532d208b467ef896"
  - resource: "docs/domain/screening-and-sources.md#L365-365"
    excerpt_sha256: "sha256:9bac6d0130dba756f249b8d565480688429eeadfbc88c1d9bb0d103e52318c70"
---
A pair whose result is REVIEW leans toward MATCH, whatever the list type, when its identity decision is PROBABLE_MATCH resting on a unique identifier or strong support (stage 3 row 2 or 3, an equal registration or IMO number that does not conclude included) and nothing that refuses a MATCH stands beside it: against a person record no strong counter-evidence and a settled identification evidence; against an organisation or ship record no differing identifier of another kind and no second number of the same registry. The leaning concludes nothing: the result stays REVIEW and the pair is not a decided pair. The two leanings never meet on one pair. A MATCH whose condition is UNKNOWN is REVIEW without a leaning.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity PROBABLE_MATCH on an agreeing unique identifier with a Sanction condition HIT and no strong counter-evidence: REVIEW, leaning toward MATCH.
- Identity PROBABLE_MATCH on stage 3 row 4, or beside strong counter-evidence: REVIEW, no leaning.
