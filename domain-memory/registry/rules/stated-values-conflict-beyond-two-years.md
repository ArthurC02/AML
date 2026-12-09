---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L327-327"
    excerpt_sha256: "sha256:e330daed68c38980f715472648a8d742faf8449522762bc8a022da0c921ef46f"
  - resource: "docs/domain/identity-rules.md#L289-306"
    excerpt_sha256: "sha256:89d0a55d6b6c5e57dc1ffed860d3b2baa1cbb5e4432fce0b83da36f10d4131b6"
  - resource: "docs/domain/identity-rules.md#L351-363"
    excerpt_sha256: "sha256:b2b0af9f081191f555aa7ccb590a6e17a3a7af91cde496dd6ff22b6d04f2195c"
---
Every comparable value that attached news or a received page states next to the name (each stated birth date; the age at the report date) being more than two years from the customer's date of birth, on a Profile with no date of birth of its own and no HIGH or UNIQUE support, is a validated hard conflict, NO_MATCH. Every comparable value must be off; a value within two years, a compatible age or an equal birth date blocks the conflict; a value not compared does not block. Only a value read next to a full name form concludes; a value read through a two-character alias, an anonymised or masked form, or a Profile whose only form has two Chinese characters never concludes. With either date coarser than a day the age is not compared. A stated value concludes only from a complete read, and a stated age only when certain and with no compatible age anywhere. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
