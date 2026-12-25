---
type: Bounded Context
title: Public text reading
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L19-19"
    excerpt_sha256: "sha256:096b05f532914e0ea58a36940429a332a61da9c9eaeef41914d5ab1eeb3b5bdb"
  - resource: "src/Aml.Core/PublicTextReading/Digest/NewsDigest.cs#L60-60"
    excerpt_sha256: "sha256:b335894f77118a6bca43283c8e7fc0bb324994b3563ab1e835babe4f3e1ceac2"
---
Collect court judgments and read public text (attached news, received pages, court judgments; not a Profile's notes) into the persons it names, their legal stage, the events and the values stated next to a name, and judge a page's finance-related negative content; it decides nothing.

# Implementation paths
- src/Aml.Core/PublicTextReading
