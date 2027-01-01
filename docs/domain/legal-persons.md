# Legal persons, organisations and ships

Decided here: how a pair is decided when the Profile is not a Person record, and when an equal registration or IMO number concludes.
The code starts at `src/Aml.Core/IdentityAdjudication/LegalPersons/EntityDecision.cs`.
Which party type makes a subject a legal person or a ship: [the screened subject](identity-rules.md#the-screened-subject); when a number is real: [identifications](comparison-rules.md#identifications).

## Entity decision

A record that is not a Person record is decided before the hard conflict gate, by the identifiers; the first that holds wins:

1. A natural-person subject: REVIEW.
2. The [direct entity identifier match](#direct-entity-identifier-match): MATCH.
3. Any other equal number: PROBABLE_MATCH.
4. A different number under the same comparable key: a conflict, REVIEW, never NO_MATCH, since a branch can hold its own number (not ruled on by the user).
5. No comparable identifier: REVIEW, its reason a [senior manager](#senior-managers) of the same name, else an [organisation name](#organisation-names) agreement, else that the subject is not a person.

- No MATCH, PROBABLE_MATCH or NO_MATCH rests on a name, and no match weight is computed.
- Nothing else blocks an entity MATCH: the person rules' source-quality checks do not apply to an entity record.

## Direct entity identifier match

A legal person's equal registration number concludes MATCH, and so does a vessel's equal IMO number (user rulings), when all the conditions of its kind hold. An equal pair that fails any of them is PROBABLE_MATCH.

### Registration number

- **Comparable**: the same type, a known and equal jurisdiction, and a comparable number on both sides.
- **Exactly equal**: the comparable keys are equal (full-width digits and separators inside one number folded, letters upper-cased, leading zeros kept); nothing fuzzy. A placeholder, a mask, a run of one digit, one ascending or descending run, or a value without any digit has no key and never agrees.
- **Valid in its jurisdiction**: the number passes its country's format (for Taiwan, the uniform number's eight digits and check). A jurisdiction without a format does not conclude, so an equal Hong Kong number stays PROBABLE_MATCH.
- **One number of the registry on each side** (user ruling for the list Profile): neither side holds another comparable number of the same type and country. A number of another registry does not count; the same number in another writing is not another number.
- **An organisation record**: a vessel, aircraft or other non-person record stays PROBABLE_MATCH.
- **An affirmative legal person**: a party type neither vocabulary reads stays PROBABLE_MATCH, so a proprietor screened personally never matches a business record by its number.
- **Labelled a uniform number**: a Taiwan number concludes only when both sides label it Taiwan's uniform number (the customer's tax field, or an identification typed as the uniform number). A generic registration label compares but stays PROBABLE_MATCH, and so does a number without a label.
- **No name condition and no address condition** (user ruling): names that differ are noted beside the MATCH and block nothing; the nationality counts only through the jurisdiction.

### The tax field's jurisdiction

| The subject's nationality field | Jurisdiction of its tax number |
|---|---|
| names Taiwan, alone or among others | Taiwan |
| names no real country: empty, or only values not read as a country (placeholder text, an ambiguous value, an unrecognised word) | Taiwan: such values are [the field not filled in](comparison-rules.md#missing-ambiguous-and-real-values), and a legal person's uniform number decides directly (user ruling) |
| names one country other than Taiwan, and nothing else | that country (not ruled on by the user) |
| names several countries without Taiwan, or a country beside a value not read as one, in another cell or the same one (`HK / Atlantis`), whether or not the reader noted it | none: it compares with no record (not ruled on by the user) |

- So the tax number of a subject naming a real country other than Taiwan never compares with a Taiwan record. The customer files write the tax field under one label (稅號/統一編號) whatever the company's country, so the stated foreign nationality is the only sign that the number is another registry's. The user's ruling covers a field not filled in, not one that names another country.
- The addresses play no part, and an identification's place of issue does not tell a legal person's nationality (user ruling).

### IMO number

- **Comparable and equal**: an IMO number on both sides, compared whatever the flag; it has no jurisdiction.
- **Valid**: seven digits passing the IMO check digit; an equal number failing it, or of another length, stays PROBABLE_MATCH.
- **One IMO number on each side**: another on either side keeps the pair PROBABLE_MATCH.
- **A ship on both sides**: a vessel record and a subject whose party type says it is a ship. A company, aircraft or other record, or a legal person, holding the equal number stays PROBABLE_MATCH.

### Both kinds on one pair

- An equal valid identifier of one kind beside comparable numbers of the other kind that differ on the two sides contradicts itself and stays PROBABLE_MATCH; a number of the other kind on one side only does not block.
- Only one kind can decide a pair: on an organisation record, both kinds equal and valid conclude on the registration number; on a vessel record, between two ships, on the IMO number, also beside an equal registration number that is not valid.

## Organisation names

How a stem and a legal form are read: [organisation name comparison](../feature/identity-adjudication/pair-evidence.md#organisation-name-comparison).

- A legal person's names are compared with an organisation record's (a list vendor's, or a firm named on a received page) by the organisation name comparison. A vessel, aircraft or other record, a Person record and every pair with a natural-person subject keep the person-name comparison.
- The full names agree when they are the same as written; the stems agree when equal after dropping the legal form and a branch part; a stem of two or three characters is a short stem.
- A side without a name that can be compared is missing, never an agreement; names in no shared script are not compared, neither an agreement nor a difference.
- The names never change what the identifiers decide. Only where no identifier is comparable, and no senior manager of the same name agrees, does the name give the REVIEW its reason: a name agreement is REVIEW, for a list record and a page firm alike (user ruling, until measured). A short stem is reviewed at the lowest priority.
- Names that differ never conclude NO_MATCH: a company may be renamed or translated.
- The name is an alert prerequisite of the pair, as a person's name is.

## Senior managers

- The people a legal person names are its senior managers; against an organisation record they are compared with the people that record names, by EXACT name only, whatever the post.
- A manager both sides name is support that never outweighs the identifier: with a comparable identifier the identifier decides, without one the pair is REVIEW at NORMAL priority. It is never PROBABLE_MATCH, since a name alone can be a coincidence.

## A firm named on a received page

- A legal-person subject against a firm a received page's assessment names is decided like any organisation record. The page gives no identifier, so the pair is always REVIEW.
- Nothing about a person is read from the page: no stated age, birth date, gender, identifier or dated event beside the firm's name.
- A natural-person subject is never compared with a page firm.
