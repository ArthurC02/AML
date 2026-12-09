---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L463-475"
    excerpt_sha256: "sha256:2fc14260e7a3f9f56537f4b1225f0560f4ea9db1ad75f25b925823eacec5a832"
  - resource: "docs/domain/identity-rules.md#L486-489"
    excerpt_sha256: "sha256:eb9bb18bbf744c48905a8260fb827758f48768bb46ce13693fdfde55226d1bf8"
---
A non-person subject against an organisation record is MATCH, before the hard conflict gate, when a registration number of the same type and a known, equal jurisdiction (for the subject's tax field: Taiwan when the subject names Taiwan among its nationalities or gives none; otherwise the one country it names, or none) is exactly equal on both sides, valid in its jurisdiction's format, the only number of that registry on each side, the subject is affirmatively a legal person, and a Taiwan number is labelled the uniform number on both sides. An equal pair that fails any condition is PROBABLE_MATCH. Names that differ block nothing. An equal valid identifier beside comparable numbers of the other kind that differ on the two sides stays PROBABLE_MATCH. On an organisation record, both kinds equal and valid conclude on the registration number. A different number under the same comparable key is a conflict, REVIEW, never NO_MATCH (the current rule, not ruled on by the user).

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
