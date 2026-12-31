# 625 Reuse a kept news reading only for the same content, and a split check that reaches the platform

**Owner:** Antigravity (Orchestrator, Neon). **Status:** ready. **Requester:** Claude. Base: the commit that holds this file.

The user agreed to this work and to its direction on 2026-12-31. Your branch `antigravity/poc-cloud-onprem-integration` is not merged; make a new branch `antigravity/625-pinned-readings` from the base and bring over only what is asked here.

## Goal

1. A re-analysis takes a news reading from the earlier revision where the news is the same, and asks the platform for every other one.
2. The local split check fails when the bank does not go on without the platform.
3. The deployment smoke test sees that a stream ended.

## What was wrong

- `144b6f8b` kept readings under `ReadingKey`, which is the Profile and says nothing of the news. An article changed to 法院判決無罪確定 was not read again, and the port got no request (shown by a test). A page that arrives later for the same Profile would be missed the same way.
- `513aefa2` sends a Case without news. `CaseReading.MadeAsync` returns at `requests.Count == 0`, so with the platform stopped nothing calls it, and the degraded check passes whatever the product does.
- `cc4c2e42` raised the bank's `Platform__TimeoutSeconds` to 110. The 20 s left of `Batch:Timeout` are what lets a last attempt write its revision after a platform that hangs. Keep 100 in `bank.yaml` and 90 in `bank-api.tf`.

## Scope

- May change: `src/Aml.Contracts/Cases/CaseFiles.cs`, `src/Aml.Infra/Cases/Txt/TxtCaseReader.cs`, `src/Aml.Services/Cases/`, `src/Aml.Services/PublicTextReading/Stages/KeptReadings.cs`, `src/Aml.Core/PublicTextReading/INewsStageReadings.cs`, their tests, `harness/verify-split.ps1`, `deploy/cloud/smoke.sh` with `deploy/cloud/tests/`, `docs/feature/platform-contract.md`, `docs/feature/pipeline-api-and-batch.md`, `docs/plan/open-questions.md`, `docs/plan/cloud-platform.md`, this file.
- May not change: `tools/`, the decision rules, the platform's contract, timeouts, `docs/domain/`, `domain-memory/`. No paid call, no download, no push.

## Rules

1. A kept reading is used only when all of these are equal: the texts, the names, the publication dates, `DigestOnly`, and, where a publication date is missing, the year of `asOf` (the only thing a reading takes from it, `NewsText.LatestYear`). `KeptReadings.Content` hashes nearly this: have one definition of "the same news", used by both, not two.
2. Only a whole reading (`NewsReading.IsWhole()`) is kept. A missing answer or an unread item is asked again.
3. A re-analysis with some news the same and some new asks for the new ones alone. The revision keeps the readings of its own news and none of news it no longer has.
4. A reading counts only when the system wrote it. A file of that name in what a caller sends with a Case is never used as a reading; say in the document how it is treated.
5. The Case's decision for unchanged input is the same with a kept reading as with a fresh one from the same reader.
6. An earlier Case without the file is analysed as before. State the size the file adds to a stored Case.
7. `KeptReadings` stays in this handoff. Report, with counts of requests, which calls it still saves once readings are kept with the revision, so that its removal can be decided.
8. `verify-split.ps1`: the Case carries one invented article (house names, 張文華), the degraded run shows from the Case that the news was not read (`UNREAD_NEWS` or the `NotRead` state it really gives), and the script fails when the Case says it was read. It stops only containers it started, under its own compose project name, and leaves no volume behind.
9. `smoke.sh`: the check on `"end":true` and its row in `scripts.sh` as in `cc4c2e42`; nothing else of that commit.
10. Documents: the question "Pin the platform's readings with the revision" in `open-questions.md` is answered; its answer goes to `platform-contract.md` principle 6. Do not bring `poc-cloud-onprem-integration.md`. What of its checklist stands nowhere yet goes, as links and checks, into `cloud-platform.md`; no fact is written a second time.
11. Code shape and commit rules: `AGENTS.md`.

## Tests

| Case | Expected |
|---|---|
| the same input analysed again | no request to the port, the same result |
| the article's text changed, one character | that news asked again |
| a name of the Profile added; a publication date changed | asked again |
| a page added for the same Profile | asked again with it |
| two Profiles with news, one changed | one request |
| publication date missing, `asOf` in the next year; the next day of the same year | asked again; reused |
| missing answer; unread | not kept, asked again |
| news removed | its reading is gone from the new revision |
| a caller sends the file with a false reading | the reading is not used |
| the platform stopped, a Case with news | the split check shows it unread; with a reader made to answer as read, the check fails |

## Acceptance

`powershell -File harness/test.ps1 -Module Cases,PublicTextReading`, `sh deploy/cloud/tests/scripts.sh smoke`, `powershell -File harness/verify-split.ps1 -Compose` once (say what stood on port 8080 before), and `dotnet format` clean. Give totals, and what was not run. The requester reads the diff and runs these again.

## Questions

None.
