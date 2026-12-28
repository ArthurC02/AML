---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L473-488"
    excerpt_sha256: "sha256:d22c8f2e2ee8125d04e6220a732bd47d49ff3b45d7a53d0b0ae540ca03f8a180"
  - resource: "docs/domain/identity-rules.md#L499-502"
    excerpt_sha256: "sha256:eb9bb18bbf744c48905a8260fb827758f48768bb46ce13693fdfde55226d1bf8"
---
A non-person subject against an organisation record is MATCH, before the hard conflict gate, when a registration number of the same type and a known, equal jurisdiction is exactly equal on both sides, valid in its jurisdiction's format, the only number of that registry on each side, the subject is affirmatively a legal person, and a Taiwan number is labelled the uniform number on both sides. The subject's tax field has the jurisdiction Taiwan when the subject names Taiwan among its nationalities or names no real country (the field empty, or holding only values not read as a country); a subject naming a real country other than Taiwan has that country when it is named alone and no jurisdiction otherwise, so its tax number never compares with a Taiwan record. An identification's place of issue does not tell a legal person's nationality, and no address condition applies. An equal pair that fails any condition is PROBABLE_MATCH. Names that differ block nothing. An equal valid identifier beside comparable numbers of the other kind that differ on the two sides stays PROBABLE_MATCH. On an organisation record, both kinds equal and valid conclude on the registration number. A different number under the same comparable key is a conflict, REVIEW, never NO_MATCH (the current rule, not ruled on by the user).

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
