---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/direct-matches.md#L36-41"
    excerpt_sha256: "sha256:af9d945c4a5cc9a5af66f10b5d95b0636e1a87810f42b8bf2014895f67c6c1c1"
---
A natural-person subject against a Person record is MATCH when one valid identification of the same number, type and issuing country, of a type issued to one natural person, is on both sides; the dates of birth as supplied are one full date on both sides, equal, with no birth-date finding on either side (a second Profile date, a partial date, two dates within tolerance, a date fitting the calendar pattern and a full date on 1 January all decline); the names are EXACT or PARTIAL in a shared script; nothing that blocks the direct identification match stands against the pair and the record is not suspect at all; and the direct identification match did not conclude.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
