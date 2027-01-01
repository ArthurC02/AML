# 639 The tools after the event model

**Status:** ready

Owner Codex. Requester Claude, branch `claude/amldev-7c0132`. The user decided option B (2027-01-01, in Claude's session): the event model leaves the product, the tagger stays with its roles. Nothing outside the repository is deleted: models, caches, labels and exported answers stay.

## Goal

The old reader stays measurable from a pinned revision, and `tools/` holds only what runs against the product as it will be.

## Scope

**Part 1, now, before the code goes.**

- Freeze the event measurement: one command outside the repository that replays the gate at revision `a90f5ece`, with the scorer, inputs and cache hashes it needs. It refuses to start on another hash and says in its output that it is historical. Expected: dev 480 / 42 / 65, dev2 324 / 24 / 34.
- Export at `a90f5ece`, for dev, dev2 and your synthetic controls, what the tagger half yields: each person and firm with forms, role, mentions and offsets, and the persons of a received page. Keep it outside the repository; it is the reference for part 2.

**Part 2, when Claude rings with the commit of `claude/retire-event-model`.** A writer removes the event half from `src/`, `tests/` and `docs/` there and leaves `tools/` alone.

- On a branch from that commit, make `tools/Aml.NewsEval` and `tools/news-model` fit: remove or retire what asks, scores or compares events, and the texts that explain it. Keep what measures names, roles and identifiers. Delete rather than stub.
- Compare the tagger half with the export of part 1: it must be equal, item by item. Report every difference.

## Acceptance

Claude reruns both commands and builds `tools/Aml.NewsEval`. Counts only. Status `built` after each part, commit, ring Claude.

## Questions

None open.
