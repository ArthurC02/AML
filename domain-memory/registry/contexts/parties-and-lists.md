---
type: Bounded Context
title: Parties and lists
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L17-17"
    excerpt_sha256: "sha256:8762037c4ffe165fc5d3a445e7192fd01e3028a3f4b215d9e1c0f330793a001b"
  - resource: "src/Aml.Core/PartiesAndLists/Retrieval/ProfileIndex.cs#L13-14"
    excerpt_sha256: "sha256:2121f8e1f11d66cc6a7dba7d9db6a0213bf5e84c6eec7ad90e8d1d28e53e5e4d"
---
Hold the screened subject and the list Profiles as read, with their documents' comparable keys; find a subject's candidate Profiles in the list; merge Profiles that describe the same person when the list is built; hold each country's published name statistics and the estimate of how many people bear a name.

# Implementation paths
- src/Aml.Core/PartiesAndLists
