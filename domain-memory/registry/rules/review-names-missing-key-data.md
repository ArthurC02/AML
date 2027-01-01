---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/pair-result.md#L76-88"
    excerpt_sha256: "sha256:3e2569e09a396b83570e3b0415ce8ac62632b7162df97fa260d5fb43e3c2d8bb"
---
A pair whose result is REVIEW carries the neutral label of insufficient data when a natural person is compared with a Person record, the identity is not concluded, and at least one key field (birth date, identity document, gender or nationality) has a comparable value on the record and no usable value on the screened subject. A missing field says neither that the two are the same person nor that they are not: the result, the leaning and the review priority stay, and it never leads to a NO_MATCH. A field the record lacks too is not named and alone gives no label. A legal person, a party type not read as a person's and a record that is no person's carry none.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity REVIEW, the subject's gender not filled in and the record's stated: REVIEW with the label, naming the gender.
- Identity REVIEW, the birth date missing on both sides and nothing else missing: REVIEW without the label.
