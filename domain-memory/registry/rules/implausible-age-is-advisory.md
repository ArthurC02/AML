---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L119-119"
    excerpt_sha256: "sha256:bb983316c918144df76b6067a536d8ff54756d4442687b469664f192c3d2d0dc"
  - resource: "docs/domain/stated-values.md#L96-103"
    excerpt_sha256: "sha256:3ebd6b013453f4e77f6e5298a27fe405ab7bc6fcc38769843e18160c4e690679"
  - resource: "docs/domain/stated-values.md#L67-67"
    excerpt_sha256: "sha256:a6c30588e9888a2f2767babcdacf74ea14bbb332c19c54437a51c375d8e0530e"
---
A customer under 14, or not yet born, at a dated fact of a Profile person without a date of birth of its own gives an advisory conflict that never concludes NO_MATCH and blocks every automatic MATCH: REVIEW on stage 3 row 1, or row 2 with the hint alongside when an identification agrees; a pair a hard conflict decides carries no hint. The dated fact is the header date, to the day, of an attached item that names the person as the accused or a company officer, or, only when no attached item grounds the hint, the earliest event the Profile's own English notes date for the person; the customer's birth date must be known to the day; the item must name the person in that role at a whole full-name mention, must not be silent for the contexts the rule lists, and must not state an age compatible with the customer's at that date nor the customer's birth date. Company officers take the same age of 14. One qualifying item is enough. It becomes a concluding rule only on an error rate measured on real labelled Cases.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
