---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L23-23"
    excerpt_sha256: "sha256:bba66b4e004ae22cb1bd65ec7c9fcda64df50a7c393c4025712a00124c6ff434"
  - resource: "docs/domain/identity-rules.md#L68-68"
    excerpt_sha256: "sha256:0324d13125bda15c1b0f7284216869254e34b6e56289e0559e7b4827ba092170"
---
NO_MATCH is concluded only by a validated rule of the hard conflict gate that no downgrade holds, or by the match weight at stage 3 under its guards; before stage 3 the gate is the one list of rules that may close a pair as different persons.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
