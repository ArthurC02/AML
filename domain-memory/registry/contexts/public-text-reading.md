---
type: Bounded Context
title: Public text reading
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L19-19"
    excerpt_sha256: "sha256:de462a5e67aadae5af1c931422313c55976a80e868065064b484ea2c9e0d4317"
  - resource: "src/Aml.Core/PublicText/NewsDigest.cs#L66-70"
    excerpt_sha256: "sha256:aa3199ebf5934339e735dec14a5ded3a0a561f3c427ae19917238cf2ea6914fa"
---
Read public text into the persons it names, their legal stage, the events and the values stated next to a name, and judge a page's finance-related negative content; it decides nothing.

# Implementation paths
- src/Aml.Core/PublicText
