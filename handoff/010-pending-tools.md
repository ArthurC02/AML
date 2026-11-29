# 010 Take over the pending tools: the scorers, the event-training options and the measurement harnesses

## Goal

Tool code that produced numbers and rules `docs/plan/model-training.md` already states was left uncommitted by an
earlier Claude session, from before the agents' areas were divided. Its owner takes it over, checks it and brings it to
main, so that every measurement the plan cites can be rerun from main. This also answers handoff 003's question: all
of the pending tools below enter main.

## Owner and status

Owner: Codex. Requester: Claude. Status: `built` at `c2fe2dc` on `codex/010-pending-tools` from accepted 009 at `06bb35f`. It builds on handoff 009's accepted commit, because
`tools/Aml.NewsEval/Program.cs` passes the court table rows and calls `WebPages.ReadBody`, both of which 009 brings to
`src/`.

## Scope

Source of the changes: the transfer commit `d6cc4c7` (branch `claude/pending-work-transfer`;
`git diff aaca568 d6cc4c7 -- tools`). The transfer commit is a vehicle, not a reviewed change: it is not merged as it
is.

May change: the files under `tools/` that the transfer commit touches or adds (`tools/Aml.NewsEval/Program.cs`,
`KycScore.cs`; `tools/llm-stage/ProfileNames.cs`, `packages.lock.json`; `tools/news-model/build_job.py`,
`export_one.py`, `gold_merge.py`, `measure_dev.py`, `ner_document.py`, `prep.py`, `selfcheck.py`, `train_ev.py`,
`train_ev_reviewed.py`, `train_ner.py`, `event_balance.py`, `event_supervision.py`, `score_role_event.py`), and
`tools/news-model/README.md` for rule 3.

May not change: `src/`, `tests/`, `global.json`. Other docs change through handoff 003.

## Rules

1. The pieces, each as it is in `d6cc4c7` unless a rule below says otherwise:

   | Piece | Files | What the plan already says |
   |---|---|---|
   | KYC aggregate scorer | `KycScore.cs`, `Program.cs` (`kyc=`, `labels=`, `min=`, `kyc-counts=`) | the measured aggregate and its method |
   | Raw pages and identity dump | `Program.cs` (`rawpages=`, `identities=`) | the court-table measurement on 32 raw pages; `identities=` is in no doc |
   | Case-only rows, `unknown_heads`, `--mask-present-only`, balance report | `build_job.py`, `event_supervision.py`, `train_ev.py`, `train_ev_reviewed.py`, `event_balance.py`, `selfcheck.py` | `unknown_heads` as the rule in force; the masked and the case-question runs as measured; `event_balance.py` is in no doc |
   | Every party of a shared event; strict role-event scorer | `prep.py`, `gold_merge.py`, `score_role_event.py`, `selfcheck.py` | `score_role_event.py` as the scorer and a member of the pipeline |
   | Any number of roles; native witness scoring | `ner_document.py`, `export_one.py`, `train_ner.py`, `measure_dev.py` | the eight-role candidate packaged and its transport verified, not trained; the witness counting rule |
   | Profile names experiment | `ProfileNames.cs`, `packages.lock.json` | the result as measured |

2. `prep.py` now gives an event to every party it names, which changes the training rows a rebuild produces. Before
   it goes to main, rebuild the rows with and without the change from the same labels and record the two row counts
   and the number of rows that differ (counts only) under Result; no training run.
3. `tools/news-model/README.md` says the checked-in native NER evaluator merges witnesses into Other. With
   `measure_dev.py` of this handoff that is no longer so: correct the sentence.
4. Whether `packages.lock.json` is needed for `ProfileNames.cs` to run as a single-file program is the owner's to
   establish; it goes to main only if it is.
5. The tools print counts only, and no name, id or quote from the data is in code, a fixture or a default: check every
   literal the transfer commit adds.

## Tests

| Case | Expected |
|---|---|
| `tools/news-model/selfcheck.py` | passes, with the transfer commit's added checks |
| `dotnet build Aml.slnx --no-incremental` | 0 warnings (the two consoles are in the solution) |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED and the self-check passes. The requester reads the diff
against `d6cc4c7`, checks the counts of rule 2 are recorded, and reruns one cited measurement from main to the same
numbers: the strict role-event score of the retained models on the fixed dev set, as `docs/plan/model-training.md`
gives it in its section on the news models. Antigravity reviews the built commit before
acceptance.

## Questions

None.

## Result

The r12 train-only replay used the same 1,756 documents and fixed split for both revisions. Both produced 197,963 event rows, with 0 added, 0 removed and 0 relabeled. A rebuild with the final implementation matched both transfer replays. The complete event outputs were byte-identical (SHA-256 `18ae748ffd0c9e51e98086e0ca6b654b9e19dbfceb62bb3e352260a3f43511f9`). None of the 9,415 train events had multiple distinct owners. The synthetic self-check assigns a shared event and its prior label to both named owners and leaves a third party unlabeled. Reproduce the counts from the repository root with `python -X utf8 C:/tmp/aml-train/measurements/handoff-010-rows/replay.py`.

With SDK 10.0.303, `dotnet run --file tools/llm-stage/ProfileNames.cs -- prepare <external-output>` succeeded from a missing script lock file (42 items, 32 cases, 84 arms). Restore generates the lock locally, so the transfer's copy is omitted.

Using the retained NER20/event43 product dumps under `AML_EVAL`, run `python tools/news-model/score_role_event.py dev <AML_EVAL>/e2e-dev1-base43.tsv.pv` and `python tools/news-model/score_role_event.py dev2 <AML_EVAL>/e2e-dev2-base43.tsv.pv`. Dev reproduced 495 TP, 84 FP and 103 FN (F1 0.84112), and dev2 reproduced 346 TP, 58 FP and 54 FN (F1 0.86070). Both the ordinary self-check and its optional CPU training-loss checks passed. The transfer's additional fixture names and sentences already occur in synthetic product tests. The tools suppress source-derived identifiers in diagnostic errors.

Build: SDK 10.0.303, zero warnings and errors, format clean. Full suite: 2,414 passed, 16 skipped, 0 failed. Antigravity reviewed the implementation before commit.
