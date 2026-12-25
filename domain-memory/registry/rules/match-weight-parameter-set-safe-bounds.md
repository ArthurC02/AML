---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L660-674"
    excerpt_sha256: "sha256:a9da1902cd9d9daa1b1194a4bd1fe65349bfbfc51e09109d73fc44a2770e7990"
---
A match-weight parameter set may move a judgment within safe bounds only; a set is refused when it has a NO_MATCH threshold at zero or above or a MATCH threshold at zero or below, a threshold with no weighted level, a level whose agreement weighs against a match or whose difference weighs toward one, a far name weighing more toward a match than a near name, fewer than two informative facts against for a NO_MATCH, UNIQUE support not blocking a NO_MATCH, a MATCH on support weaker than HIGH, the name, gender, nationality or a stated value as a discriminating group, a near-name distance beyond two, restatement families other than exactly gender and birth, or the version name of the default set or an earlier default. The structure and the guards that reuse the other identity rules are not parameters.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
