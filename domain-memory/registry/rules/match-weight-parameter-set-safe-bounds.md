---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L619-631"
    excerpt_sha256: "sha256:3f1af99fbe70a2e0f15668cae82454e0bec9a3756aa5664beddbf7bd62634269"
---
A match-weight parameter set may move a judgment within safe bounds only; a set is refused when it has a NO_MATCH threshold at zero or above or a MATCH threshold at zero or below, a threshold with no weighted level, fewer than two informative facts against for a NO_MATCH, UNIQUE support not blocking a NO_MATCH, a MATCH on support weaker than HIGH, the name, gender, nationality or a stated value as a discriminating group, a near-name distance beyond two, restatement families other than exactly gender and birth, or the version name of the default set or an earlier default. The structure and the guards that reuse the other identity rules are not parameters.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
