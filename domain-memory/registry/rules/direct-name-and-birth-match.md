---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L457-469"
    excerpt_sha256: "sha256:ddb50dfb77066666ee369ac8b8c10019a372879f34dbb9c797e4b28f271a65b5"
---
A natural-person subject against a Person record, without an agreeing identification, is MATCH by name and full birth date when all hold: the customer's one nationality selects a country whose name statistics exist and the Profile's citizenship includes that country; a name the statistics describe agrees as written; the customer's birth date is to the day and the Profile supplies exactly one distinct date, to the day, the same, with no birth-date finding on either side, and the date is no 1 January, which is most often the padded form of a year-only value; gender is present on both sides and the same; the name is not common (the estimated namesakes of the gender do not exceed the country's limit and the name is not among its published common full names, the most common of several agreeing names deciding; a name that cannot be estimated is common); and nothing that blocks the direct identification match, no identification conflict and no uncertain identification stands against it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
