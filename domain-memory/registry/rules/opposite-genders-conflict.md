---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L76-76"
    excerpt_sha256: "sha256:f91ad8f6438e9c3dc5c1c5fd42c019752c7498f9af76cc60a684ad3541235edd"
  - resource: "docs/domain/identity-rules.md#L113-115"
    excerpt_sha256: "sha256:ca4e490bd6dfb021c66602a9352d3f260bcc6932f7abad60ee6414c52454febe"
  - resource: "docs/domain/identity-rules.md#L94-109"
    excerpt_sha256: "sha256:9889a6a26aa8310fd2fa2c80ed1c91bf8cbd2cca85fc37514107897743c91181"
---
The customer's gender and the Profile's own gender field both present and different, on a Person record, is a validated hard conflict, NO_MATCH. A gender missing on either side is no conflict. HIGH or UNIQUE support for the same pair (an agreeing identification, an agreeing full date of birth), or an unparseable Profile value, holds it at REVIEW, and stage 3 is not reached. Only the Profile's own field concludes; a gender a text states never concludes. A record that is not a Person never reaches the rule. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
