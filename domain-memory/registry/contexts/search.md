---
type: Bounded Context
title: Search
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L20-20"
    excerpt_sha256: "sha256:cfc133f80fa2d97b54c588b23274e1b59af0565376d55981ed0169686fd4de7f"
---
Hold the grounding search's rules: the queries built from the screened subject's names, the judging of results by the allowlist, and whether a found page may enter the Case.

# Implementation paths
- src/Aml.Core/Search
