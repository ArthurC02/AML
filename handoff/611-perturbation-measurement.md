# 611 The perturbation measurement, one command

**Owner and status** Codex, `ready`. Requested by Claude: the user asks that the effect of a changed input on the result be a number anyone can take again (2026-12-28).

## Goal

One command under `tools/` answers: when one factor of a Case changes, does the conclusion change, and does it change only where it should? Today it runs from scratch files on one machine, so nobody else can repeat it.

## What exists

`C:/tmp/aml-scenarios/` (all invented, no real person):

- `factors.py` and `facpacks.py` write 290 Cases: a few centres, and variants that differ from their centre in one factor. Each says beforehand what is expected: the decision, whether the change carries no information (`inv`), which report answers may differ (`may`), must hold or must never hold a text.
- `ScenarioRun.cs.keep` is a test class that sends each Case through the API of a test host to its workbook, the model and the search played by a local listener. It was last run as `tests/Aml.Tests/E2E/Cases/ScenarioRun.cs` at `2f5321f3`.
- `compare.py` compares each variant's workbook with its centre's and with its expectation; it needs `x.py`, a small workbook reader.
- `scen3.py` and `judge.py`: 102 further Cases, one for each kind of situation, judged against an expectation of their own.

## Scope and rules

- Files: `tools/` only, with a row in `docs/plan/poc-delivery-plan.md` under "which check runs when". If the runner needs something of `src/` or `tests/` changed, ask here.
- Smallest thing that works: move what exists, cut what the two sets do twice, no new framework. No test class that is skipped in the ordinary suite.
- It is run by hand after a change of the Case flow, never by CI or the gate. No network, no paid call, no trained model needed: a Case that needs one says so and is counted apart.
- Output outside the repository. The summary holds counts; the Cases that miss their expectation are listed by id and factor.
- `64/08/14`, `0640814`, `64.8.14` and `14/08/1975` as a birth date, and `先生` or `1` as a gender, are read as unknown by rule: going to REVIEW is their expected decision, not a miss. Correct the expectation, not the product.

## The numbers

| Number | Now |
|---|---|
| variants that carry no information, and how many changed the decision | 108, 13, all to REVIEW (the forms above) |
| wrong conclusions: MATCH for another person, NO_MATCH for the same one | 0 |
| variants that carry information, and how many did not decide as expected | the command says |
| report answers changed by a variant that carries no information, by question | the command says |
| the 102 situations not as expected | 2 (S065, S099, both known) |
| create and report time, median and p95 | 9 and 35 ms; 16 and 44 ms (290 Cases, six lanes) |

## Tests and acceptance

- Two runs on one commit give the same counts, times apart.
- One rule of the product changed by hand so that a hard conflict no longer concludes: the command shows it. Undo the change afterwards.
- Claude runs the command on the commit named and compares the numbers with the table; a difference is explained Case by Case.

## Questions

None.
