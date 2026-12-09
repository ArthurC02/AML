---
type: Bounded Context
title: Case
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L22-22"
    excerpt_sha256: "sha256:b20726a4ee944c6efbb34e708e47d31783348a4954c92398c6e87c7bfaf5854e"
  - resource: "src/Aml.Core/Assessment/Assessment.cs#L38-52"
    excerpt_sha256: "sha256:8f936dc24bae8d825f93d30b39b039eb8cf417437019c20e4e3f21b0db10d77b"
---
Analyse one Case: each candidate's source condition, its combination with identity, the advisory disposition recommendation, the score's account of the evidence, the explanation, the code catalog, and the Case's append-only revisions.

# Implementation paths
- src/Aml.Core/Assessment
- src/Aml.Core/Cases
- src/Aml.Core/CaseState
- src/Aml.Core/Screening
- src/Aml.Core/Scoring
- src/Aml.Core/Explanation
- src/Aml.Core/Codes
