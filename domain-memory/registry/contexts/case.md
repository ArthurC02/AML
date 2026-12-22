---
type: Bounded Context
title: Case
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L22-22"
    excerpt_sha256: "sha256:55cfd73972869db4b99ffd50277a9f1ca2e3267fbe7314c1f7a38470fae15255"
  - resource: "src/Aml.Core/Cases/Assessment/Assessment.cs#L28-33"
    excerpt_sha256: "sha256:4ce1f12af11dd1e0a839787d56d0ca4b071890d33635e654b0d7dc2d94001594"
---
Analyse one Case: the Case's own received URLs, a page person or firm taken as a candidate, each candidate's source condition, its combination with identity, the advisory disposition recommendation, the score's account of the evidence, the explanation, the code catalog, and the Case's append-only revisions.

# Implementation paths
- src/Aml.Core/Cases
