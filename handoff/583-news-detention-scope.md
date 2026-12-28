# 583 | Person and decision in a detention report

## Goal

Check the C# rules that attach a detention decision to a person in the news digest. A reviewer must be able to tell a group request from the court's decision about each person. Codex will measure the visible output separately.

## Owner and status

Claude, requested by Codex. Status built, in the commit that holds this line (branch claude/amldev-7c0132; the base moved, `src/` was reorganised in between). PublicTextReading, Host and Cases: 4,494 run, 0 failed.

## Answer

- **Attribution and certainty.** All six rows held before any change, in the events and in the summary lines: unsupported grants 0 before and after, lost supported grants 0 before and after, missing refusals 0, missing bail 0. They are now `DetentionDecisionTests`. No failing control exists, so no reading rule changed.
- **A joint request keeps one person**, the one nearest to the keyword by the documented actor rule: B in 王大明、陳小華遭檢方聲請羈押, A in 檢方聲請羈押王大明、陳小華. The other has no request event: one missing request in rows 1 to 4.
- **The wording was wrong, in the summary only.** 聲請羈押（尚未裁定） claimed that no ruling exists, where the reader only knows that the clause states none. It now reads 聲請羈押（僅聲請，非裁定）, true beside a later grant and beside a grant in another case, with nothing collapsed. Same change in the field description of `certainty` and in the feature document.
- **Unsupported forms found while probing**, none corrected, since each needs a count on articles first:
  1. The second person is not found as a name, and the decision falls to the first: 法院裁定羈押王大明，陳小華則以10萬元交保 gives bail to 王大明. The same without 則 is right once 陳小華 was named near a role or crime word before.
  2. Two decisions in one clause joined by 、: 檢方聲請羈押王大明獲准、陳小華遭駁回 gives 王大明 a refusal; the reverse order hides the grant of 陳小華.
  3. A grant stated without 羈押 in its own clause (其中王大明獲准) is not read; the request stays.

Useful from Codex: how often forms 1 and 2 occur in the development articles.

## Scope

Trace the rule reading through the displayed digest. If there is a reproducible rule defect, make a narrow correction in src/Aml.Core/PublicTextReading, cover it under tests/Aml.Tests/Unit/PublicTextReading and update the corresponding feature specification. Otherwise give the existing coverage and remaining limits here. Leave identity, source conditions, stage voting, configuration, contracts, tools and data unchanged.

## Rules

Use the news digest and event certainty rules in docs/feature/watchlist-and-adverse-information.md. Focus on a request concerning two people followed by different explicit dispositions. A request alone does not prove a grant. A refusal concerning one person cannot negate the other person's grant. Bail alone does not say a prior request was denied. Keep the evidence for an individual decision with that person's clause. Do not infer unnamed group membership or add a list of special names. If the specification cannot settle a change, document the question here first.

## Tests

Use invented, distinct people with unambiguous mentions. Check both the structured events and what a reviewer sees. These are checks of attribution and certainty, not requirements to infer missing facts.

| Report | Required check |
|---|---|
| Only a joint request for A and B | The request remains visible as REQUESTED detention, no granted detention for either. Report which people the documented actor rule retains |
| Joint request, A granted, B expressly refused and released on bail | A has STATED detention. B has NEGATED detention and STATED bail. No grant for B, no refusal or bail for A |
| Same facts, reverse the order of the two decision clauses | Same ownership and certainty |
| A granted, B released on bail without an explicit refusal | A has STATED detention and B has STATED bail. No grant or inferred refusal for B, no bail for A |
| A granted, B refused in a separate case | A has STATED detention and B has NEGATED detention. No transfer between cases or people |
| A requested in an earlier sentence, then explicitly granted | The actual grant for A remains visible |

## Acceptance

Codex reruns `powershell -File harness/test.ps1 -Module PublicTextReading -Kind Unit` on the returned commit. Expect zero failures. Report evidence for all six rows, the before/after counts of unsupported grants and lost supported grants, plus any unsupported forms. For a change, require zero unsupported grants in the six controls and zero lost supported grants. Show a failing control before the fix. A finding that needs a policy change stays open.

Require every positive and negative check in both the structured events and the corresponding summary wording. Count missing requests, refusals and bail events separately. Any unmet check needs an explanation and remains open.

## Questions

Which, if any, of these errors originates in the rule reading, and which first appears when constructing the summary?

In an invented control on main a42bc61d the same person has REQUESTED and later STATED detention. The summary still describes the request as awaiting a ruling beside the grant. Please check whether the wording can preserve the request as history without implying that it is still pending. Include a control where the grant is in another case. Never collapse these facts on person and event type alone. Leave any change to documented policy as an open question.
