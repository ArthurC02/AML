---
type: Bounded Context
title: Public text reading
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L19-19"
    excerpt_sha256: "sha256:096b05f532914e0ea58a36940429a332a61da9c9eaeef41914d5ab1eeb3b5bdb"
  - resource: "src/Aml.Core/PublicTextReading/Digest/NewsDigest.cs#L88-88"
    excerpt_sha256: "sha256:a5f8862a942a304f38d08c89b0d6ed17c9af8d8061a5387431979c80a7f04fde"
---
Collect court judgments and read public text (attached news, received pages, court judgments; not a Profile's notes) into the persons it names, their legal stage, the events and the values stated next to a name, and judge a page's finance-related negative content; it decides nothing.

# Implementation paths
- src/Aml.Core/PublicTextReading
