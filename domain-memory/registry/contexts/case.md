---
type: Bounded Context
title: Case
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L21-21"
    excerpt_sha256: "sha256:01609a6d7dce17d7dc2d3fba3987a769238e651566d3d0c2f6438827ddbdfb87"
  - resource: "src/Aml.Core/Cases/Assessment/Assessment.cs#L47-58"
    excerpt_sha256: "sha256:0e163a6fcf94a1b0f7072c64596583cb42a222c3b5c1e24b5bac2b7b6e6a7e68"
---
Analyse one Case: the Case's own received URLs, a page person or firm taken as a candidate, each candidate's source condition, its combination with identity, the advisory disposition recommendation, the score's account of the evidence, the explanation, the code catalog, and the Case's append-only revisions.

# Implementation paths
- src/Aml.Core/Cases
