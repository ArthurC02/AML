---
type: Bounded Context
title: Search
status: draft
subdomain: supporting
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L20-20"
    excerpt_sha256: "sha256:e9f76ebbd6e36815cce3d04e505815ab6411adfe0f67ce3e8ad4d4ac06b495d2"
---
Hold the grounding search's rules: the queries built from the screened subject's names, the filtering of results by the allowlist, and which found pages may enter the Case.

# Implementation paths
- src/Aml.Core/Pages
