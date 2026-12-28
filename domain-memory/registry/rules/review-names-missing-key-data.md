---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L370-370"
    excerpt_sha256: "sha256:ed6d93b435a49a67750923be365fea3b6c77bfe2b8623b9cbf6a7288ab8f21fd"
  - resource: "docs/domain/screening-and-sources.md#L372-372"
    excerpt_sha256: "sha256:f25f565af50da44413ded552401a972b89c5dc8c25edbcb4247f7fd8e6e11ac7"
  - resource: "docs/domain/screening-and-sources.md#L375-375"
    excerpt_sha256: "sha256:72b00dee95497176fb990f4aa507ca98bf9957bd93480d75109b10c670f2f3e4"
  - resource: "docs/domain/screening-and-sources.md#L377-377"
    excerpt_sha256: "sha256:91b03643f866072b6af55d26d3031ec5e6c1aa551b5eac02e69e8deb662be83c"
---
A pair whose result is REVIEW carries the neutral label of insufficient data when a natural person is compared with a Person record, the identity is not concluded, and at least one key field (birth date, identity document, gender or nationality) has a comparable value on the record and no usable value on the screened subject. A missing field says neither that the two are the same person nor that they are not: the result, the leaning and the review priority stay, and it never leads to a NO_MATCH. A field the record lacks too is not named and alone gives no label. A legal person, a party type not read as a person's and a record that is no person's carry none.

# Relations
- Contexts: [case](/contexts/case)

# Examples
- Identity REVIEW, the subject's gender not filled in and the record's stated: REVIEW with the label, naming the gender.
- Identity REVIEW, the birth date missing on both sides and nothing else missing: REVIEW without the label.
