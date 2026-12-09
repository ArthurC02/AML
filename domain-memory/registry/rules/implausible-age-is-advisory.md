---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L375-375"
    excerpt_sha256: "sha256:210ae093330af6c6bc6ae8e6d0eb80db3ecc8526c2d4138817a6e061698999a9"
  - resource: "docs/domain/identity-rules.md#L379-390"
    excerpt_sha256: "sha256:4c8dcd5ff1e6629bedee1f1a3858cb8741f07e07d3f13a8d68e6e891e402d4d6"
---
A customer under 14, or not yet born, at a dated fact of a Profile person without a date of birth of its own gives an advisory conflict that never concludes NO_MATCH and blocks every automatic MATCH: REVIEW on stage 3 row 1, or row 2 with the hint alongside when a document agrees; a pair a hard conflict decides carries no hint. The dated fact is the header date, to the day, of an attached item that names the person as the accused or a company officer, or the earliest event the Profile's own English notes date for the person; the customer's birth date must be known to the day; the item must name the person in that role at a whole full-name mention, must not be silent for the contexts the rule lists, and must not state an age compatible with the customer's at that date nor the customer's birth date. Company officers take the same age of 14. One qualifying item is enough. It becomes a concluding rule only on an error rate measured on real labelled Cases.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
