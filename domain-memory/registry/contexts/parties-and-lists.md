---
type: Bounded Context
title: Parties and lists
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L18-18"
    excerpt_sha256: "sha256:40f691e2528f71506faf109dcf932e68f13241d0584013037a5404002bf4017d"
  - resource: "src/Aml.Core/PartiesAndLists/Retrieval/ProfileIndex.cs#L8-8"
    excerpt_sha256: "sha256:ead709bad8b5c741cdae5f7854a20ec649564421fc26bb152bc66a3286089d25"
---
Hold the screened subject and the list Profiles as read, with their identifications' comparable keys; find a subject's candidate Profiles in the list; merge Profiles that describe the same person when the list is built; hold each country's published name statistics and the estimate of how many people bear a name.

# Implementation paths
- src/Aml.Core/PartiesAndLists
