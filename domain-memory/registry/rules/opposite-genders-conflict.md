---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L343-343"
    excerpt_sha256: "sha256:32fe33b3e8a443b90708ea9ba0dc9ecedebbfb266053bd039df3796df4fbdf6e"
  - resource: "docs/domain/identity-rules.md#L381-385"
    excerpt_sha256: "sha256:863d793eebcf87741c270b72c8d1eca151f3b46cf2cb4a567c6126bb179aefcd"
  - resource: "docs/domain/identity-rules.md#L365-377"
    excerpt_sha256: "sha256:55526586ff3212c5667eec55cab1e72a8dfc68b875c3be8bfdb848288d5f8e0a"
---
The customer's gender and the Profile's own gender field both present and different, on a Person record, is a validated hard conflict, NO_MATCH. A gender missing on either side is no conflict. HIGH or UNIQUE support for the same pair (an agreeing identification, an agreeing full date of birth), or an unparseable Profile value, holds it at REVIEW, and stage 3 is not reached. Only the Profile's own field concludes; a gender a text states never concludes. A record that is not a Person never reaches the rule. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
