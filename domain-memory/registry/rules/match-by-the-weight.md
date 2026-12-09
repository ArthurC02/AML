---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L565-586"
    excerpt_sha256: "sha256:04c1cef49b61bc04f52458edd429e775edbd6b25a5c5a1492cc3b4bf16b806e6"
---
A person against a Person record is MATCH by the weight, at stage 3 only, when all hold: a MATCH threshold is set and the weight reaches it; a discriminating group agrees at HIGH or UNIQUE strength (name, gender, nationality and a value stated in a source never count); nothing stands against the pair (the strong counter-evidence, an unsettled document, any informative term against, a source-quality concern or suspect national IDs, an uncertain Profile date of birth); and the direct name and birth match did not apply to the pair or applied and gave MATCH. That match applies to a pair when the customer supplies a full birth date that is kept, the Profile supplies that date among its own, and a name agrees. The weight never concludes MATCH on a pair it applied to and refused, for any of its conditions; a pair it does not apply to may be concluded by the weight under its own guards. The NO_MATCH side is not affected by this refusal.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
