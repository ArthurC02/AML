---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L653-664"
    excerpt_sha256: "sha256:f3ea7bdbe783cb5e58261d7f46b18bd71dee185ca61fd2ad184af01a44367df7"
---
A match-weight parameter set may move a judgment within safe bounds only; a set is refused when it has a NO_MATCH threshold at zero or above or a MATCH threshold at zero or below, a threshold with no weighted level, a level whose agreement weighs against a match or whose difference weighs toward one, a far name weighing more toward a match than a near name, fewer than two informative facts against for a NO_MATCH, a MATCH on support weaker than HIGH, the name, gender, nationality or a stated value as a discriminating group, or the version name of the default set or an earlier default. The structure and the guards that reuse the other identity rules are not parameters.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
