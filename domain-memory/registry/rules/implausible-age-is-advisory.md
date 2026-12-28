---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L389-389"
    excerpt_sha256: "sha256:210ae093330af6c6bc6ae8e6d0eb80db3ecc8526c2d4138817a6e061698999a9"
  - resource: "docs/domain/identity-rules.md#L393-404"
    excerpt_sha256: "sha256:b65e63fc6f0232e0ebfbd1358150480859da27667c8eb1e2981f6207d2a18403"
---
A customer under 14, or not yet born, at a dated fact of a Profile person without a date of birth of its own gives an advisory conflict that never concludes NO_MATCH and blocks every automatic MATCH: REVIEW on stage 3 row 1, or row 2 with the hint alongside when an identification agrees; a pair a hard conflict decides carries no hint. The dated fact is the header date, to the day, of an attached item that names the person as the accused or a company officer, or the earliest event the Profile's own English notes date for the person; the customer's birth date must be known to the day; the item must name the person in that role at a whole full-name mention, must not be silent for the contexts the rule lists, and must not state an age compatible with the customer's at that date nor the customer's birth date. Company officers take the same age of 14. One qualifying item is enough. It becomes a concluding rule only on an error rate measured on real labelled Cases.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
