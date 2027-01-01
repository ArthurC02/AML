---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/legal-persons.md#L22-22"
    excerpt_sha256: "sha256:3a16ba929e3140b6e3daa9a5940834137123dfad835c727b6bac6df00d374d3e"
  - resource: "docs/domain/legal-persons.md#L26-33"
    excerpt_sha256: "sha256:2ff2d311a91741e3e4bbeda378d8adb4c65c0669268e25bba14c6d85b50523df"
  - resource: "docs/domain/legal-persons.md#L37-45"
    excerpt_sha256: "sha256:e4378368246b7b0e08a6c295841398c7c7edf4227be7e9583ebddd53d1821e2e"
  - resource: "docs/domain/legal-persons.md#L56-57"
    excerpt_sha256: "sha256:27daf787b1b6c3459c33c9dea59131a41514184b074d3c5cebb991ae358e4f34"
  - resource: "docs/domain/legal-persons.md#L14-14"
    excerpt_sha256: "sha256:545270ec0bf06c8270477c2ddf755c238c7074d0c3cbcdf56582dc1d61e48286"
---
A non-person subject against an organisation record is MATCH, before the hard conflict gate, when a registration number of the same type and a known, equal jurisdiction is exactly equal on both sides, valid in its jurisdiction's format, the only number of that registry on each side, the subject is affirmatively a legal person, and a Taiwan number is labelled the uniform number on both sides. The subject's tax field has the jurisdiction Taiwan when the subject names Taiwan among its nationalities or names no real country (the field empty, or holding only values not read as a country); a subject naming a real country other than Taiwan has that country when it is named alone and no jurisdiction otherwise, so its tax number never compares with a Taiwan record. An identification's place of issue does not tell a legal person's nationality, and no address condition applies. An equal pair that fails any condition is PROBABLE_MATCH. Names that differ block nothing. An equal valid identifier beside comparable numbers of the other kind that differ on the two sides stays PROBABLE_MATCH. On an organisation record, both kinds equal and valid conclude on the registration number. A different number under the same comparable key is a conflict, REVIEW, never NO_MATCH (the current rule, not ruled on by the user).

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
