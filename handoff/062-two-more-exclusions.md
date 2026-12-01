# 062 Two more exclusions conclude NO_MATCH

## Goal

Five hard-conflict rules conclude NO_MATCH today; three are recorded and leave the pair to a reviewer. The user
ruled on 2026-12-01 that two of the three now conclude
([decisions: identity and identification](../docs/decisions.md#identity-and-identification)): a list person who died
before the customer was born, and a national identity number that differs. The third (a role the person cannot have
held at the reported time) stays pending.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `ready`. Build after handoff 060's return, on top of it: both
touch the gate and the document comparison, and rule 2 below uses 060's rule for what counts as a document number.

## Scope

- May change: `src/Aml.Core/Identity/` (`HardConflictGate.cs`, `EvidenceBuilder.cs`, `IdentityDecisionPolicy.cs`),
  `src/Aml.Core/Codes/CodeCatalog.cs` (descriptions), `src/Aml.Core/Explanation/` where a text says the rule is
  pending, tests, contract snapshots if a description is served, `docs/feature/identity-adjudication.md`
  (the gate's table), `docs/feature/scoring-rule.md` (the item that "needs before release"), this file.
- May not change: the five validated rules, the direct match of handoff 060, any weight, `tools/`.

## Rules

1. `DEATH_BEFORE_CUSTOMER_BIRTH` joins `HardConflictGate.ValidatedReasonCodes`: the Profile's date of death is
   before the customer's date of birth, as the gate computes it today (`HardConflictGate.cs`, the line returning
   that code). Whatever today makes a validated date conflict yield to REVIEW (scattered Profile values, an
   unparseable value, the source-quality downgrade) applies to it in the same way; if the existing downgrade does
   not cover a date of death, say so under Questions and build the rule without one.
2. A new validated code `NATIONAL_ID_CONFLICT`: both sides hold a document of type `TW_NATIONAL_ID` with issuing
   country TW, both numbers are document numbers by handoff 060's rule (no unknown-character mark, not a
   placeholder, not short, not one repeated character), the numbers differ after `DocumentNumbers.Key`, and **no**
   `TW_NATIONAL_ID` of the Profile agrees with the customer's. zh-TW name 身分證字號不符; description
   雙方皆有中華民國身分證字號且不相同；身分證一人一號、終身不變. Every other document conflict (a passport, any
   other type, another country, a type missing) stays `DOCUMENT_IDENTITY_CONFLICT`, pending, as today.
3. Order inside the gate: as the existing rules are ordered; a pair meeting two validated rules reports the first
   the gate reaches today and the others among its reason codes, as it does now.
4. Entities: neither rule applies to an entity on either side.
5. `DOCUMENT_IDENTITY_CONFLICT` is not removed and keeps its stage 3 row; a pair with `NATIONAL_ID_CONFLICT` does
   not also report it.

## Tests

| Case | Expected |
|---|---|
| Death 1990, customer born 2000 | NO_MATCH, `DEATH_BEFORE_CUSTOMER_BIRTH`, pair NO_HIT |
| Death and birth in the same year, precision year only on either side | not concluded by this rule |
| Death before account opening but after birth | not this rule (as today) |
| Two different national identity numbers, type and country stated on both sides | NO_MATCH, `NATIONAL_ID_CONFLICT` |
| The Profile holds two national identity numbers, one equal to the customer's | no conflict |
| One number masked (`A123***89`), a placeholder, shorter than 4, or one repeated character | no conflict |
| Passport numbers differ | `DOCUMENT_IDENTITY_CONFLICT`, REVIEW, as today |
| National identity numbers differ and the country is missing on one side | `DOCUMENT_IDENTITY_CONFLICT`, REVIEW |
| The adversarial and end-to-end synthetic sets | no customer concluded NO_MATCH (the sets' existing guard); report how many more pairs are decided and that each is another person |
| Golden Cases | unchanged, or named with the new result |

## Acceptance

`harness/verify.ps1 -Head` is `VERIFIED`; the result states the synthetic sets' decided counts before and after and
that no same-person pair is NO_MATCH. An independent review follows before the merge.

## Questions

None.
