---
type: Bounded Context
title: Identity adjudication
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L20-20"
    excerpt_sha256: "sha256:298dfbc2cabd265c05700ab1494f6b29614d0a4289f0995abb3227c743d1d0cc"
  - resource: "src/Aml.Core/IdentityAdjudication/IdentityResult.cs#L6-6"
    excerpt_sha256: "sha256:50fc4862b638838093551c008ad188873a51da64440b0d38cdf7cbba7e10ee34"
---
Decide whether a screened subject and a candidate Profile are the same person: NO_MATCH, REVIEW, PROBABLE_MATCH or MATCH, each on its evidence; read a Profile's notes for the birth dates and events the identity rules weigh; hold the judgement numbers applied to a name's estimate (dependence factor, namesake limit).

# Implementation paths
- src/Aml.Core/IdentityAdjudication
