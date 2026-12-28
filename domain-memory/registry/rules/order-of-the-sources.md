---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/screening-and-sources.md#L7-23"
    excerpt_sha256: "sha256:da5e32ee3af36ebdc4aab70acbd8b802a73f21ba1e5695a73240835a4c70fb03"
---
The sources of a Case are asked in one order: official information (the list Profile against the customer's data), adverse news, court judgments, then external data (Grounding Search); once an earlier source has decided every pair, a later one need not be read. The bank host walks the order by itself: the step follows from the Case's latest revision alone. A pair at REVIEW leads to the next source the host has, and to the reviewer when none is left; a candidate that could not be evaluated is never a decided one. The news of a list Profile that the hard conflict gate excludes on the Profile's own fields is not fetched; a NO_MATCH by the match weight still has its news read. A Case always ends: a source that cannot be asked is waited for up to a bound, then the revision says it was not checked and why, and the Case goes on; a step whose work fails for another reason ends the Case at that step with the reason. What was not checked is never said as nothing found.

# Relations
- Contexts: [case](/contexts/case)
