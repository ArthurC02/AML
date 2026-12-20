---
type: Bounded Context
title: Identity adjudication
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L21-21"
    excerpt_sha256: "sha256:01609a6d7dce17d7dc2d3fba3987a769238e651566d3d0c2f6438827ddbdfb87"
  - resource: "src/Aml.Core/IdentityAdjudication/IdentityResult.cs#L6-6"
    excerpt_sha256: "sha256:50fc4862b638838093551c008ad188873a51da64440b0d38cdf7cbba7e10ee34"
---
Decide whether a screened subject and a candidate Profile are the same person: NO_MATCH, REVIEW, PROBABLE_MATCH or MATCH, each on its evidence; read a Profile's notes for the birth dates and events the identity rules weigh; hold the judgement numbers applied to a name's estimate (dependence factor, namesake limit).

# Implementation paths
- src/Aml.Core/IdentityAdjudication
