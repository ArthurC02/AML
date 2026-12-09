---
type: Bounded Context
title: Parties and lists
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L18-18"
    excerpt_sha256: "sha256:4fb1d123b5c8940c7f6190e57a2cbd73c9570ae10d659bf21c2e1355a97f070b"
  - resource: "src/Aml.Core/Retrieval/ProfileIndex.cs#L21-25"
    excerpt_sha256: "sha256:1beecfddeb72e38bc5c48c3afa7f253a26b6949b52cc4bc1e4717666381af873"
---
Hold the screened subject and the list Profiles as read, find a subject's candidate Profiles in the list, merge Profiles that describe the same person when the list is built, and hold each country's published name statistics.

# Implementation paths
- src/Aml.Core/Subjects
- src/Aml.Core/Retrieval
- src/Aml.Core/NameStatistics
