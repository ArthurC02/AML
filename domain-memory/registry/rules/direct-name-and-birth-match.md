---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L448-459"
    excerpt_sha256: "sha256:e49a442098bb8491892d62f7af198bd6393fdbb78008e5564ef040e7e7af7e3b"
---
A natural-person subject against a Person record, without an agreeing document, is MATCH by name and full birth date when all hold: the customer's one nationality selects a country whose name statistics exist and the Profile's citizenship includes that country; a name the statistics describe agrees as written; the customer's birth date is to the day and the Profile supplies exactly one distinct date, to the day, the same, with no birth-date finding on either side; gender is present on both sides and the same; the name is not common (the estimated namesakes of the gender do not exceed the country's limit and the name is not among its published common full names, the most common of several agreeing names deciding; a name that cannot be estimated is common); and nothing that blocks the direct document match, no document conflict and no uncertain document stands against it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
