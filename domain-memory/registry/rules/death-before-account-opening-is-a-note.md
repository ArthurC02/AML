---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L386-386"
    excerpt_sha256: "sha256:210ae093330af6c6bc6ae8e6d0eb80db3ecc8526c2d4138817a6e061698999a9"
  - resource: "docs/domain/identity-rules.md#L405-409"
    excerpt_sha256: "sha256:435ffd302ae8900109c9b13d82e2f6a26e9d2e39d0d654c1d35dc68e6e4fe242"
---
A Profile date of death before the customer's account opening is a note, not a hard conflict: it never gives NO_MATCH and it blocks an automatic MATCH. It is recorded only when the screened subject is the customer with an account-opening date, the record is a person, every day the date of death can stand for precedes every day the opening date can stand for, no HIGH or UNIQUE support agrees, and no rule of the gate fires; beside an agreeing identification, and where the direct name and birth match applies to the pair, it is read whatever the support and is among the pair's reason codes. A deceased flag without a date of death gives nothing. It rules out stage 3 rows 3 and 4.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
