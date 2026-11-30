# 015 Use one validation result for JSON Case uploads

## Goal

Remove duplicate reference and file-presence checks in `CasesEndpoints.ReadJsonAsync` by sharing the existing item validation result used for batch items.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`4b461c1bd8353549d19a0876f4c899e61332a193`; staged harness: 2,415 passed, 0 failed, 16 skipped of 2,431,
up one for the added missing-files case). Independent review reported no findings.

## Scope

May change: `src/Aml.Api/Endpoints/CasesEndpoints.cs`, `src/Aml.Api/Endpoints/Uploads.cs`, `tests/Aml.Tests/E2E/CasesApiTests.cs`, and this handoff.

May not change: product behavior or JSON/problem response contracts, batch behavior, screening logic, or dependencies.

## Rules

- Evaluate required reference fields and file presence once for the JSON request.
- Preserve error classification: absent/malformed references or absent files → `INVALID_REQUEST`; unreadable files with valid references and files present → `UNSUPPORTED_FILE`.
- Preserve the existing ordered error list, including any file errors accompanying invalid references.
- Keep `Uploads.ItemErrors` behavior unchanged for the batch endpoint.

## Tests

| Case | Expected |
|---|---|
| JSON request without required references | `INVALID_REQUEST` with reference errors |
| JSON request with valid references but no files | `INVALID_REQUEST` with the files error |
| JSON request with valid references and an unreadable file | `UNSUPPORTED_FILE` |
| JSON request with invalid references and an unreadable file | `INVALID_REQUEST` with both validation errors, in the existing order |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the API tests pass. The total is 2,431, one higher than
`b056a41` for the added missing-files case.

## Questions

None.
