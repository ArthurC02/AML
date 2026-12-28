---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L365-377"
    excerpt_sha256: "sha256:55526586ff3212c5667eec55cab1e72a8dfc68b875c3be8bfdb848288d5f8e0a"
---
A validated rule of the hard conflict gate is held at REVIEW, with the source-quality downgrade, when: the Profile has data the reader could not parse (except a gender or identification number explicitly identified as a non-value); the same pair has HIGH or UNIQUE support (for a date-of-birth conflict: an agreeing identification); for impossible age, for the stated-value conflict and when no rule is named, the Profile has a dated role without its organisation, a role dated to the year only, or its own date of birth makes a role just as impossible; for a date-of-birth conflict or death before birth, the Profile's dates of birth are scattered (three or more, or a span of more than two birth years); for death before birth, the Profile is marked not deceased despite holding the death date; for the national-ID conflict, the Profile holds two distinct valid Taiwan national IDs or a valid number's gender digit contradicts its holder's stated gender on either side; for every rule, a Profile date is suspect (a date of death the Profile's own birth date makes impossible, or two or more real dates of death that differ). Role-date concerns and scattered birth dates do not downgrade the national-ID conflict or opposite genders; an agreeing full date of birth does. A date after the analysis date alone downgrades nothing; a second, differing date of death beside it does.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
