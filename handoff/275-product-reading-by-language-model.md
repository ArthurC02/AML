# 275 — Products read from a text by the language model, measured

## Goal

Reading financial products from a text was measured twice and left out: too few named products to train a model,
and lookup in the official registers found 5 of 75 with 1,445 false matches
([tried and not adopted](../docs/plan/model-training.md#what-was-tried-and-left-out)). A language model needs
neither training text nor a register. The user chose (2026-12-11) to measure it, and to fetch 財報狗
(`statementdog.com`) for more text that names products ([decisions: licences](../docs/decisions.md#licences)).
This handoff measures; nothing is added to `src/`, and no model is trained.

## Owner and status

Owner: aml-codex. Status: ready. Requester: aml-claude.

## Scope

May change: `tools/` (the new measurement beside `tools/news-model/product_registers.py`, READMEs), this file.
Not `src/`, `tests/`, `docs/`, `build/`. Data, prompts' outputs and labels stay outside the repo (`AML_DATA`).

## Rules

**Part 1, the model on what is labelled.** The model is the deployed Gemma (the Ollama tag the stage reader uses,
`tools/llm-stage/README.md`), run locally: no paid call, nothing sent outside the machine. One prompt, written
from the label definitions of `product-labels/round-02` (the kinds, what a product span is, identifiers,
the four relations), answering in JSON with the spans copied from the text; an answer that is no JSON, or a span
that is not in the text, is counted as such, never repaired by guessing; a document with no answer after the
retries stays missing and is counted. The prompt is fixed on the train documents only; the development documents
are scored once with the fixed prompt; the held-back and the 33 disputed documents are not read.

Reported by split and kind, counts only: agreed spans found (exact span and kind; and, apart, exact span with
another kind; and overlap only), spans answered that are no agreed product, missing and malformed answers,
identifiers and relations likewise, seconds a document. Beside it the same table for documents that name no
product (how many false products a hundred such documents give): most documents name none, so this number
decides more than recall does.

**Part 2, 財報狗.** Fetch public article pages only (what its `robots.txt` allows, found through the sitemaps it
lists; no login, no account, no paid or member content, no API of the page's own), one request at a time with a
pause of at least two seconds, a plain client name with no contact detail, a stop after two refusals
(401, 403, 429) or a captcha, a first batch of at most 500 pages. Each kept text with its URL, title, page date
and fetch date. Nothing of another site is followed. The texts are kept outside the repo and are not trained on.

Then phase 0 on them (candidate documents by kind, as before), and 150 documents sampled across kinds labelled
blind by two model families with `tools/labels/product_labels.py` as round-03 (the same split rule, a held-back
part labelled and untouched). Then part 1's fixed prompt, unchanged, on round-03's train and development
documents: the same tables. Say whether these texts name the kinds the held ones lack (`FUND`, `DEBT`,
`DERIVATIVE`, `INSURANCE`) — the site carries mostly stock analysis, so `EQUITY` may be all it adds; report it
as found.

## Tests

The tool's self-check: a synthetic document with two products and one identifier scores as the tables define
(exact, kind-mismatch, overlap, false, malformed, missing each produced once by invented answers).

## Acceptance

The requester reruns the scorer on the stored answers of part 1 and gets the reported counts, and reads the
fetch log's counts (attempted, fetched, kept, refused) against the rules.

## Questions

None.
