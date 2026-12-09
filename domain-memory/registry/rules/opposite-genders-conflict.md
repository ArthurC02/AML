---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L328-328"
    excerpt_sha256: "sha256:32fe33b3e8a443b90708ea9ba0dc9ecedebbfb266053bd039df3796df4fbdf6e"
  - resource: "docs/domain/identity-rules.md#L367-371"
    excerpt_sha256: "sha256:622873fb761edc8da091f24305bcd2d87b5445e7566f4bc6a0be7b3a90f0ff42"
  - resource: "docs/domain/identity-rules.md#L351-363"
    excerpt_sha256: "sha256:b2b0af9f081191f555aa7ccb590a6e17a3a7af91cde496dd6ff22b6d04f2195c"
---
The customer's gender and the Profile's own gender field both present and different, on a Person record, is a validated hard conflict, NO_MATCH. A gender missing on either side is no conflict. HIGH or UNIQUE support for the same pair (an agreeing document, an agreeing full date of birth), or an unparseable Profile value, holds it at REVIEW, and stage 3 is not reached. Only the Profile's own field concludes; a gender a text states never concludes. A record that is not a Person never reaches the rule. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
