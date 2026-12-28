---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L7-22"
    excerpt_sha256: "sha256:9d4b9170d74cd988637a483634cde810b4c77da464a0dbb78019dde682c3968d"
---
The sources of a Case are asked in one order: official information (the list Profile against the customer's data), adverse news, court judgments, then external data (Grounding Search); once an earlier source has decided every pair, a later one need not be read. The bank host walks the order by itself: the step follows from the Case's latest revision alone. A pair at REVIEW leads to the next source the host has, and to the reviewer when none is left; a candidate that could not be evaluated is never a decided one. The news of a list Profile that the hard conflict gate excludes on the Profile's own fields is not fetched; a NO_MATCH by the match weight still has its news read.

# Relations
- Contexts: [case](/contexts/case)
