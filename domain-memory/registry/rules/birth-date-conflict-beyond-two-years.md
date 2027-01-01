---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L74-74"
    excerpt_sha256: "sha256:db747c4246d6280866bbc8af057be206733931e969ddb78e762c06d823fadb74"
  - resource: "docs/domain/comparison-rules.md#L92-92"
    excerpt_sha256: "sha256:e4bf7fa0ad69a417899249f0f2e6e88256bacd0053b881f80439a502544b2a85"
  - resource: "docs/domain/comparison-rules.md#L95-95"
    excerpt_sha256: "sha256:f99f3234cc0f7b541c457913e3cad580d6ed7e66b166f7ee7a731c83024292ef"
  - resource: "docs/domain/identity-rules.md#L94-109"
    excerpt_sha256: "sha256:9889a6a26aa8310fd2fa2c80ed1c91bf8cbd2cca85fc37514107897743c91181"
---
Every Profile date of birth more than two years from the customer's is a validated hard conflict, NO_MATCH: with full dates on both sides when none fits the calendar pattern, and the same at year or month precision. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
