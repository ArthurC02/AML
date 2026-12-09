---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L437-444"
    excerpt_sha256: "sha256:30cb991dea0213df0810210975d5d4b2562bb1fe9b73ccac6d5a73aa0dd8e61f"
---
A natural-person subject against a Person record is MATCH when one valid document of the same number, type and issuing country, of a type issued to one natural person, is on both sides; the dates of birth as supplied are one full date on both sides, equal, with no birth-date finding on either side (a second Profile date, a partial date, two dates within tolerance, a date fitting the calendar pattern and a full date on 1 January all decline); the names are EXACT or PARTIAL in a shared script; nothing that blocks the direct document match stands against the pair and the record is not suspect at all; and the direct document match did not conclude.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
