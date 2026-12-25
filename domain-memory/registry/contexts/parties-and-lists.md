---
type: Bounded Context
title: Parties and lists
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L18-18"
    excerpt_sha256: "sha256:88178510d94a72b7b99f8354fc81df1e1bd76a39be6a04f754823315f1e35a73"
  - resource: "src/Aml.Core/PartiesAndLists/Retrieval/ProfileIndex.cs#L8-8"
    excerpt_sha256: "sha256:ead709bad8b5c741cdae5f7854a20ec649564421fc26bb152bc66a3286089d25"
---
Hold the screened subject and the list Profiles as read, with their documents' comparable keys; find a subject's candidate Profiles in the list; merge Profiles that describe the same person when the list is built; hold each country's published name statistics and the estimate of how many people bear a name.

# Implementation paths
- src/Aml.Core/PartiesAndLists
