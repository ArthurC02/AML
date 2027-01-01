---
type: Term
title: Code catalog
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/glossary.md#L3-3"
    excerpt_sha256: "sha256:75c821f72cdf5d5ac8ba1bb05d4be50994cd8166d968da95de89070a16b0c35f"
  - resource: "docs/domain/case-and-explanation.md#L121-121"
    excerpt_sha256: "sha256:296f44f1c973b99dd4b9d111161cc9f20aec8c77c7a9fd8deaa96778c7701679"
---
The meaning of every state and code the system emits: it joins the code table of each Context that emits codes, is served by GET /api/v1/codes, and is the reference for them, ahead of any list in the documents.

# Relations
- Contexts: [case](/contexts/case)
