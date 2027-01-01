# Legal stage

Decided here: what the legal stages mean, and which stage a condition shows when readers disagree, an answer is missing, the news is unread or there are several items.
Code: `Core/PublicTextReading/Stages/Vote/StageVote` for one text, `Core/PublicTextReading/NewsStages` for several, `Stages/SecondLooks` for the second look.
Beside it: how the rules read a text is [legal stage reading](../feature/public-text-reading/legal-stage-reading.md), how the models are asked is [stage readers](../feature/public-text-reading/stage-readers.md).

## What a stage says

- The stage is one of ALLEGED, WANTED, INDICTED, CONVICTED, ACQUITTED, DISMISSED, UNKNOWN.
- The source wording is kept. INDICTED is not rewritten as convicted, and WANTED is not a court judgment.
- A sentencing request is not a sentence; an indictment is not a conviction; a co-defendant's conviction is not the subject's.
- A judgment counts as [delivered](glossary.md#terms) once any instance has ruled; it need not be final. Finality is recorded only when the source states it, otherwise it is "not stated".
- A stage describes the source as of its date. "No later indictment or judgment recorded" is never rewritten as "not indicted"; an old or undated item does not describe the status on the review date.
- An explicit denial in the source is kept with quotation, time point, person and scope.
- A Profile's adverse-media condition is HIT whatever its stage: the stage changes neither the condition's status, nor the pair's result, nor its review priority, only the stage shown. The one exception is a [received page's person](list-conditions.md#a-received-pages-person), whose condition its stage helps decide.

## The vote of three readers

- No model makes a decision. Models only read text, and the one reading that reaches a result, the legal stage, does so through this fixed vote.
- The stage of attached news, and of a web page's person, is read by the rules and every configured model: a person-stage classifier, a large language model, both or neither. A court judgment's person is read by the rules alone.
- A configured model's answer is a stage (UNKNOWN included: it read no stage) or missing.
- A model not configured is not a reader. Configuring only one is a choice: the rules then decide and the model's answer only records agreement or disagreement: it changes no stage and no review priority.

The first row that fits decides:

| Readers | Stage | Basis | Condition reason |
|---|---|---|---|
| a configured model's answer missing (one or both) | UNKNOWN | none | `STAGE_READER_NO_ANSWER`, plus `STAGE_READERS_DISAGREE` when the readers that answered differ |
| the rules alone | the rules' | the rules' | none |
| the rules and the only configured model, same stage | the rules' | the rules' | none |
| the rules and the only configured model, different stages | the rules' | the rules' | `STAGE_READERS_DISAGREE` |
| all three the same | that stage | `STAGE_VOTE_UNANIMOUS` | none |
| two of the three the same | UNKNOWN (two alike are not enough) | `STAGE_VOTE_MAJORITY` | `STAGE_READERS_DISAGREE` |
| all three different | UNKNOWN | `STAGE_VOTE_SPLIT` | `STAGE_READERS_DISAGREE` |

- `STAGE_READERS_DISAGREE` records the original disagreement; it changes neither the condition's status nor the pair's result. While the stage is UNKNOWN the reviewer reads it in the news.

## A missing answer

- A configured model that fails gives a missing answer. It is never imputed from the rules or the other model: an outage must not hand the stage back to the rules.
- UNKNOWN with `STAGE_READER_NO_ANSWER` means "an answer is missing"; without it, "the readers disagreed or read no stage". No stage is decided while the code is present.
- Only the stage changes; the condition's status, the matrix and identity are untouched, and a failure never blocks the analysis.
- An analysis is retried before writing when the condition is raised (HIT or UNKNOWN). A NOT_HIT condition keeps the code but is not retried: no reviewer acts on its stage.

## News not read yet

- The public-data platform being unavailable does not hold a Case (user ruling): it is analysed with the list data, the customer data and the texts the bank holds, and what was not obtained is read later into a newer revision.
- News the platform did not read is neither a missing answer nor news without an event: its stage is UNKNOWN with `STAGE_NEWS_NOT_READ`, its digest is marked not read and names no person and no event, and its relevance stays undecided.
- Only stage, relevance and digest are missing. The condition's status and the identity decision are what they are when the news is read, so an outage never makes a NOT_HIT or a NO_MATCH.
- A page the platform could not be asked for counts as still being read, as one it is fetching.
- The wait is bounded once for an analysis. When it ends the news is tried a last time; if the platform still does not answer, a last revision says that the wait is over, and nothing reads the news until the Case is analysed again.
- A re-analysis during an outage takes a page it names again, by id or by URL, from the Case's latest input when it was read before: it is evidence the bank holds. A page not named again stays out.
- The conclusion, the explanation and the report say whether the news is still to be read or was given up, never that nothing was found.

## The second look

- One two-against-one case may decide: both stage models answer the same WANTED, INDICTED, DISMISSED, CONVICTED or ACQUITTED, and the rules answer differently. Any other disagreement and a unanimous vote get no second look.
- It asks the language model factual questions, one per fact, on a passage of the text, and requires quotes for yes and no.
- The models' stage is proposed only if its fact is yes and the rules' fact is no, not stated or absent.
- The stage stands only if the final answer confirms the person and the event with a quote grounded in the text around it. This fixed rule decides, not the model's verdict.
- Only a confirmed second look gives a stage, with basis and reason `STAGE_SECOND_LOOK_CONFIRMED`; the initial disagreement stays recorded.
- Answered but unconfirmed, it leaves the vote in force and is shown as unconfirmed, not missing. One that fails to answer is [a missing answer](#a-missing-answer).
- For several attached items, no second look runs if any first vote reads a stage or has a missing answer; conflicting confirmations or any missing reply leave the combined stage UNKNOWN.

## Several news items

Each attached item is read as one text is read; then the items are set side by side. The first row that fits decides:

| Items | Stage | Basis | Condition reason |
|---|---|---|---|
| a configured model's answer missing in any item | UNKNOWN, whatever the other items read | none | `STAGE_READER_NO_ANSWER`, plus `STAGE_NEWS_ITEMS_DIFFER` when two items read different stages |
| two items read different stages | UNKNOWN | none | `STAGE_NEWS_ITEMS_DIFFER` |
| every item that reads a stage reads the same one (items reading none say nothing) | that stage | that of the last such item | none of its own |
| no item reads a stage | UNKNOWN | the last item's | none |

- No item is taken over another, not even the latest: an article of the indictment and a release of the judgment each describe their own date.
- `STAGE_READERS_DISAGREE` is carried when the readers of any item disagree, also beside a missing answer.
