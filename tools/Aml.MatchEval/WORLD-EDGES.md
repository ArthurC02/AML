# Edge scenarios

These cases have explicit construction truth. A genuine identity can have inconsistent records. Conversely, matching fields can describe two actual people. A composite row that never identifies a single person has undecidable truth. Only REVIEW is correct for such a row.

The default world assigns 500 of its 10,000 Cases to the 39 equally weighted kinds below. The largest-remainder allocation assigns 13 Cases to the first 32 kinds in ordinal key order and 12 to the remaining seven. Each kind therefore accounts for 0.12% or 0.13% of all Cases. Each Case uses the selected list type. A two-profile Case contributes two truth pairs.

Name, date and gender anomalies omit document details from the list record so that the affected fields can influence the comparison. Document collisions, reassignments, independently generated people and competing or duplicated profiles carry the document evidence described below.

| Kind | Truth by profile | How the records arise |
|---|---|---|
| twins-near-name | different | Twins share their birthday, gender, citizenship and address. Their given names differ by one similar-sounding character. |
| namesakes-same-birthday | different | Unrelated people share a full name, full birth date, gender and citizenship. Their other records originate independently. |
| duplicate-national-id | different | Two people with separate biographies were historically issued the same checksum-valid Taiwan identifier. |
| two-valid-ids | same | After reassignment, the person's two records carry distinct checksum-valid Taiwan identifiers. |
| duplicate-list-conflict | same, same | Two profiles describe the account holder. The older copy has a conflicting birth year and lacks the document number. |
| merged-profile | undecidable | A vendor joins one person's name to a second person's identity details and retains both names. The profile has no unique referent. |
| born-after-death | same | A transcribed date of death precedes the listed birth date by a day. |
| future-birth | same | A mistyped year places the account holder's listed birth in the future. |
| centenarian | same | A person born in early 1906 opens an account in 2026, with matching dates on both records. |
| gender-amended | same | The current legal gender differs from an older listing that lacks a document number. |
| court-birth-correction | same | A court-amended birth record is one year away from the stale vendor record. |
| reported-dead | same | Both records retain the erroneous death notice. The bank records an account opening after that date. |
| person-company-name | different | A naturally occurring personal name is also a registered company name. The customer is the person. |
| company-person-name | different | A corporate applicant uses a person's name, and the list record describes the human namesake. |
| single-character | same | Both records contain a single-character legal name. |
| fifteen-characters | same | A long transcribed legal name occupies fifteen Han characters. |
| supplementary-character | same | The official spelling includes a supplementary-plane Han character that requires a UTF-16 surrogate pair. |
| unknown-word | same | A person's name coincides with an English placeholder word. |
| mask-like-name | same | The actual name ends in a character commonly used in anonymised notices. |
| name-digit | same | The legal name embeds a digit in a Latin name element. |
| name-middle-dot | same | One record drops the middle dot between two name elements. |
| fullwidth-latin | same | A legacy input method transmitted full-width Latin letters and an ideographic space. |
| cyrillic-lookalike | same | The first Latin letter was transcribed as a visually similar Cyrillic letter. |
| greek-lookalike | same | A Greek omicron was entered for a Latin initial. |
| right-to-left | same | A right-to-left name on the list has a Latin alias used by the bank. |
| mojibake | same | A name with diacritics was encoded as UTF-8 and decoded as Latin-1. |
| id-in-name | same | Export column displacement put the person's document number in the list name and emptied the number field. |
| name-in-address | same | The correct name landed in the address field, leaving a dash in the name column. |
| swapped-name-columns | same | A two-field import reconstructed a Latin name in surname-first order. |
| two-people-name | undecidable | A sparse source puts two names in one unallocated person field. It supplies no evidence selecting either referent. |
| sentinel-1900 | same | A missing birth date was filled with the first day of 1900. |
| sentinel-9999 | same | A maximum-date sentinel replaced a missing birth date. |
| invalid-leap-date | same | The source holds 29 February in a non-leap year. |
| lunar-birth | same | The person's birth date was exported as a labelled Chinese lunisolar date, including the leap month when applicable. |
| age-as-date | same | The person's age at the reference date occupies a field intended for a date of birth. |
| byte-truncated | same | A UTF-8 name was truncated after ten bytes, leaving part of a character at the field boundary. |
| unrelated-aliases | same | A list record has three earlier aliases with no lexical link to the current legal name. |
| deliberate-evader | same | The applicant presents a fresh Canadian passport. The list retains the Taiwan passport, a name one letter away and a birth date one day away. |
| competing-profiles | same, different | One list row carries the applicant's document under a former alias, while a separate namesake carries the same full name and birth date. |
