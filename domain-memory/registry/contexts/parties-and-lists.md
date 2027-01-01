---
type: Bounded Context
title: Parties and lists
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L17-17"
    excerpt_sha256: "sha256:ceb42243135b56a215c9d262549f58b69cdd1280f29d13d35aa5f3430b550cac"
  - resource: "src/Aml.Core/PartiesAndLists/Retrieval/ProfileIndex.cs#L8-8"
    excerpt_sha256: "sha256:ead709bad8b5c741cdae5f7854a20ec649564421fc26bb152bc66a3286089d25"
---
Hold the screened subject and the list Profiles as read, with their identifications' comparable keys; find a subject's candidate Profiles in the list; hold each country's published name statistics and the estimate of how many people bear a name.

# Implementation paths
- src/Aml.Core/PartiesAndLists
