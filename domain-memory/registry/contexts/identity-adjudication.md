---
type: Bounded Context
title: Identity adjudication
status: draft
subdomain: core
sources:
  - resource: "docs/domain/contexts-and-boundaries.md#L21-21"
    excerpt_sha256: "sha256:00853a28b090b7714fa134f1fa74a2ecddbf1b7d96167b30fd8d13eb40aa4d51"
  - resource: "src/Aml.Core/Identity/IdentityResult.cs#L6-6"
    excerpt_sha256: "sha256:fad692d0e8dc37d8e6cbb2703cacd4ca1c612b1b430456640b5aa07400e9fd39"
---
Decide whether a screened subject and a candidate Profile are the same person: NO_MATCH, REVIEW, PROBABLE_MATCH or MATCH, each on its evidence.

# Implementation paths
- src/Aml.Core/Identity
