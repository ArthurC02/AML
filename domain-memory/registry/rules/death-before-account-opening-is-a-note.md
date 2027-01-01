---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L119-119"
    excerpt_sha256: "sha256:bb983316c918144df76b6067a536d8ff54756d4442687b469664f192c3d2d0dc"
  - resource: "docs/domain/identity-rules.md#L123-125"
    excerpt_sha256: "sha256:81ea048f63fcaea26d5e0cbb9732a576527e96cdde9908b2a62832e1b9ac1431"
---
A Profile date of death before the customer's account opening is a note, not a hard conflict: it never gives NO_MATCH and it blocks an automatic MATCH. It is recorded only when the screened subject is the customer with an account-opening date, the record is a person, every day the date of death can stand for precedes every day the opening date can stand for, no HIGH or UNIQUE support agrees, and no rule of the gate fires; beside an agreeing identification, and where the direct name and birth match applies to the pair, it is read whatever the support and is among the pair's reason codes. A deceased flag without a date of death gives nothing. It rules out stage 3 rows 3 and 4.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
