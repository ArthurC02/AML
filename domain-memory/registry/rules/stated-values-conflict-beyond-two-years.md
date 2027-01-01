---
type: Business Rule
status: draft
owner: ArthurC
sources:
  - resource: "docs/domain/identity-rules.md#L75-75"
    excerpt_sha256: "sha256:ebc80e882bec3727ffc77a89f19cad524b4e909a363730ada21bf3439b58c1c6"
  - resource: "docs/domain/stated-values.md#L14-14"
    excerpt_sha256: "sha256:6e931030f04644a0c70a20ed40e2b4d454daa7ee095fc97442048012e209a2a4"
  - resource: "docs/domain/stated-values.md#L26-27"
    excerpt_sha256: "sha256:003a6f3180895f2c22e045caee7e1b31771c201c9183b7cc1e31b114997d0cdd"
  - resource: "docs/domain/stated-values.md#L73-84"
    excerpt_sha256: "sha256:dd013ee5cdd1ef379f5497e24fc66871fdf46f7f2ad2579ba0d8fef314de7888"
  - resource: "docs/domain/identity-rules.md#L94-109"
    excerpt_sha256: "sha256:9889a6a26aa8310fd2fa2c80ed1c91bf8cbd2cca85fc37514107897743c91181"
---
Every comparable value that attached news, a received page or a court judgment states next to the name (each stated birth date; the age at the report date) being more than two years from the customer's date of birth, on a Profile with no date of birth of its own and no HIGH or UNIQUE support, is a validated hard conflict, NO_MATCH. Every comparable value must be off; a value within two years, a compatible age or an equal birth date blocks the conflict; a value not compared does not block. Only a value read next to a full name form concludes; a value read through a two-character alias, an anonymised or masked form, or a Profile whose only form has two Chinese characters never concludes. With either date coarser than a day the age is not compared. A stated value concludes only from a complete read, and a stated age only when certain and with no compatible age anywhere. It is held at REVIEW wherever the source-quality downgrade applies to it.

# Relations
- Contexts: [identity-adjudication](/contexts/identity-adjudication)
