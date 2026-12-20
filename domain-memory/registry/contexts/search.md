---
type: Bounded Context
title: Search
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L20-20"
    excerpt_sha256: "sha256:298dfbc2cabd265c05700ab1494f6b29614d0a4289f0995abb3227c743d1d0cc"
---
Hold the grounding search's rules: the queries built from the screened subject's names, the filtering of results by the allowlist, and whether a found page may enter the Case.

# Implementation paths
- src/Aml.Core/Search
