---
type: Bounded Context
title: Public text reading
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L19-19"
    excerpt_sha256: "sha256:cb37e62fd25fbd2dccd3bd155e7d35e5470e3d06237d1920a5a220cbc35fae31"
  - resource: "src/Aml.Core/PublicTextReading/Digest/NewsDigest.cs#L65-65"
    excerpt_sha256: "sha256:b335894f77118a6bca43283c8e7fc0bb324994b3563ab1e835babe4f3e1ceac2"
---
Read public text (attached news, received pages; not a Profile's notes) into the persons it names, their legal stage, the events and the values stated next to a name, and judge a page's finance-related negative content; it decides nothing.

# Implementation paths
- src/Aml.Core/PublicTextReading
