---
type: Bounded Context
title: Public text reading
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L18-18"
    excerpt_sha256: "sha256:714ab4fda51f8447f963b6b141b0dbe4acd7d6d238053e69027322edbfc80087"
  - resource: "src/Aml.Core/PublicTextReading/Digest/NewsDigest.cs#L145-145"
    excerpt_sha256: "sha256:a5f8862a942a304f38d08c89b0d6ed17c9af8d8061a5387431979c80a7f04fde"
---
Collect court judgments and read public text (attached news, received pages, court judgments; not a Profile's notes) into the persons it names, their legal stage, the events and the values stated next to a name, and assess a page's finance-related negative content; it decides nothing.

# Implementation paths
- src/Aml.Core/PublicTextReading
