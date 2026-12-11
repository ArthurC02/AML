---
type: Bounded Context
title: Search
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L19-19"
    excerpt_sha256: "sha256:cb37e62fd25fbd2dccd3bd155e7d35e5470e3d06237d1920a5a220cbc35fae31"
---
Hold the grounding search's rules: the queries built from the screened subject's names, the filtering of results by the allowlist, and whether a found page may enter the Case.

# Implementation paths
- src/Aml.Core/Search
