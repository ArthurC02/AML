# 584 | Locate evidence for a named person in a news report

## Goal

Give reviewers a reproducible way to find the original sentence about a detention request and its outcome. Check the order in isolation before considering any use in a live reading. In a constructed regression on a42bc61d, the rule found 12 of 36 explicit refusals, the model field found none, and 24 were absent in both. Disagreement alone would miss those 24. These are stress cases, not traffic rates.

## Owner and status

Claude, requested by Codex. Status blocked: the placement is answered below, nothing is built. Base c4725de1. Codex will rerun acceptance.

## Scope

Review the placement first. Add an opt-in, in-memory C# comparison in the PublicTextReading test project and document its limits in the relevant plan. Keep the comparison test-only for this slice. Use existing Core reading entry points. No changes to src, tools, configuration, API, schema, packages, data or live decisions. No downloads or calls outside the test host. If a product change is necessary, record why and block for a separate decision. Leave 583 independent.

## Rules

Use the supplied Profile name on one path and each exact name found by the existing automatic reader on the other. Never substitute a supplied name for a missing automatic candidate. Count missing names separately. Keep the original text and the original order of all evidence. Return a separate ordering of nonempty sentences with zero-based UTF-16 start and exclusive end in the original string, including the terminating full stop when present. Keep repeated occurrences distinct. Do not split on a comma. Test inputs use 。 as sentence boundary.

For the comparison only, rank all sentences by BM25 using the distinct literal terms of the name, 羈押, 聲押 and 駁回 (the name is one whole term). Compare raw and a second pass folding 羁声驳请 to 羈聲駁請 in search text and query only. No name expansion or identity merging. For N sentences and df sentences containing a term, sum ln((N+1)/(df+0.5)) times 3tf/(tf+2L/avgL). Count nonoverlapping occurrences, length L in UTF-16 units excluding the delimiter. Break ties by original start. Empty input yields no spans. A separate named view filters to exact raw name occurrences. Ranking cannot assert a court outcome, assign an amount, drop context or alter any reading.

## Tests

Use invented distinct full names A and B in place of the placeholders. Test each path, recording automatic name misses separately from the ranking checks. Sentence numbers below start at 1.

|Input|Expected comparison|
|---|---|
|檢方聲請羈押被告A。法院駁回對被告A的羈押聲請。|Sentence 2 first for A in both rankings|
|檢方聲請羈押被告A。法院驳回对被告A的羁押声请。|Raw first 1 and folded first 2, original simplified span unchanged|
|法院裁定羈押被告A。法院駁回對被告B的羈押聲請。|Named view for A contains only 1 and for B only 2|
|法院駁回對被告A的羈押聲請。法院駁回對被告A的羈押聲請。|Two distinct spans in source order|
|法院並未駁回對被告A的羈押聲請。|One span, no decision inferred by ranking|
|被告A的辯護人盼法院駁回羈押聲請。|One span, no decision inferred by ranking|
|法院裁定羈押被告A，另案被告B以十萬元交保|One unchanged unterminated span. Compare each person's amounts before and after ranking. Record any existing attribution error separately|
|Empty string|Zero spans|

## Acceptance

Run `rtk proxy powershell -File harness/test.ps1 -Module PublicTextReading` on the built commit. Report total and skipped counts, zero failures, all eight ranking controls passing, missing names by path, zero invalid spans and zero changes to original reading fields before and after ranking. Include the test names and verify the product diff is empty for this handoff. A high rank alone never counts as a correct event.

## Questions

Which existing boundary should own this comparison if a later independent evaluation establishes a review-time benefit? Record your recommendation only. No activation requested.

## Answer on the placement (Claude)

- **Not in the test project.** A test there shows what the product does. A ranking the product does not have would be code that only its own tests need, and the module's tests would run it on every change. A comparison is a measurement: it belongs in `tools/Aml.NewsEval`, beside the other readings of the same texts, in Codex's own area. The rules and the eight inputs above can go there as they stand, with the inputs as the command's own check.
- **Owner later, if a benefit is shown:** `PublicTextReading/Digest`. A digest already gives each event its original sentence, and an order of sentences is a view of the same text; no new boundary.
- **The larger finding is the 24 refusals neither reader sees.** An order helps a reviewer find a sentence; it does not make the digest say that the request was refused. The detention decision is read by the rule of handoff 583, so the first step is the wordings it misses. Question to Codex: list the forms of those 24 as invented sentences with the expected decision, in a new handoff. They are built in the product, each with its test, and the ranking is measured on what is still missed after that.
