# Documents

For a task, start at the [code map](code-map.md): its row names the code to open and the one or two documents to read. This page is for finding a document by subject and for writing one. Follow a link only when the sentence you change depends on it.

| Folder | Holds |
|---|---|
| `domain/` | The authority: what a term means and what a rule decides. Code follows it. Only a sentence marked "(user ruling)" was decided by the user; one marked "(not ruled on by the user)" is a session's choice in force |
| `feature/` | How a rule is built: traps, limits and invariants the code does not show at a glance; a folder a Context, as in `src/`, and `platform/` for the public-data host |
| `decisions/` | Why it is so, and what must not be done again |
| `development/` | Tests, build checks, Golden Cases, what was measured, operations, the Registry |
| `models/` | Training and judging the models |
| `open/` | What is not decided or not built. Nothing there is true of the product |

## By subject

| Subject | Rule | How it is built |
|---|---|---|
| Terms, Contexts, what may leave the bank | [glossary](domain/glossary.md), [contexts and boundaries](domain/contexts-and-boundaries.md), [BIAN and FIBO](domain/standards.md) | [system overview](feature/system-overview.md) |
| Is it the same person | [identity rules](domain/identity-rules.md) (outcomes, order, conflicts, stage 3), [direct matches](domain/direct-matches.md), [comparison of fields](domain/comparison-rules.md), [match weight](domain/match-weight-rules.md) | [pair evidence](feature/identity-adjudication/pair-evidence.md), [identity decision](feature/identity-adjudication/identity-decision.md), [match weight](feature/identity-adjudication/match-weight.md) |
| Is it the same firm or ship | [legal persons](domain/legal-persons.md) | [identity decision](feature/identity-adjudication/identity-decision.md#entity-decision), [names](feature/identity-adjudication/pair-evidence.md#organisation-name-comparison) |
| Age, birth date and gender a report states | [stated values](domain/stated-values.md) (what they conclude), [reading them](domain/reading-stated-values.md) (whose value it is) | [values stated in news](feature/identity-adjudication/values-stated-in-news.md) |
| Finding candidates in the list | | [candidate retrieval](feature/identity-adjudication/candidate-retrieval.md) |
| Does the list condition hold | [list conditions](domain/list-conditions.md) | |
| Legal stage of a news item | [legal stage](domain/legal-stage.md) | [the rules' reading](feature/public-text-reading/legal-stage-reading.md), [the three readers](feature/public-text-reading/stage-readers.md) |
| Result, leaning, priority, disposition of a pair | [pair result](domain/pair-result.md) | [scoring rule](feature/identity-adjudication/scoring-rule.md) (explains, decides nothing) |
| Which source may enter a Case, in which order | [source admission](domain/source-admission.md) | [received URL](feature/public-text-reading/received-url.md), [court judgments](feature/public-text-reading/court-judgments.md), [grounding search](feature/search/grounding-search.md) |
| Reading a page or a news item | [the news digest](domain/case-and-explanation.md#the-news-digest) | [page reading](feature/public-text-reading/page-reading.md), [digest](feature/public-text-reading/news-digest.md), [events and custody](feature/public-text-reading/news-events.md), [news models](feature/public-text-reading/news-model-reading.md) |
| The bank's files, cleaning, normal forms | | [input files](feature/parties-and-lists/input-files.md), [text cleaning](feature/parties-and-lists/text-cleaning.md), [normalization](feature/parties-and-lists/normalization.md) |
| A Case and its explanation | [case and explanation](domain/case-and-explanation.md) | [lifecycle](feature/cases/case-lifecycle.md), [bank API](feature/cases/bank-api.md), [report](feature/cases/case-report.md), [jobs](feature/cases/jobs.md), [persistence](feature/cases/persistence.md) |
| The public-data platform | [what may cross](domain/contexts-and-boundaries.md#personal-data-boundary) | [contract](feature/platform/contract.md), [page requests](feature/platform/page-requests.md), [person lookup](feature/platform/person-lookup.md), [operations](feature/platform/operations.md), [page store](feature/platform/page-store.md), [fact store](feature/platform/fact-store.md), [on GCP](feature/platform/on-gcp.md); applying it: [cloud](../deploy/README.md), [on premises](../deploy/onprem/README.md), [alerts](../deploy/observability/README.md) |
| Why | | [identity](decisions/identity.md), [sources and API](decisions/sources-and-api.md), [platform and licences](decisions/platform-and-licences.md) |
| Working on the code | | [testing](development/testing.md), [formal models](development/formal-models.md), [build checks](development/build-checks.md), [Golden Cases](development/golden-cases.md), [measurements](development/measurements.md), [operations](development/operations.md), [Registry](development/registry.md) |
| Models | | [training](models/training.md), [stage models](models/stage-models.md), [news models](models/news-models.md) |
| Open | | [questions](open/questions.md), [not built](open/not-built.md), [model work](open/model-work.md), [architecture](open/architecture.md) |

## Writing documents

- **What is so now.** No date, no history, no status of finished work, no measurement but the number a threshold in force rests on. Git holds the rest. Correct a sentence; never append to it.
- **Only what the code cannot tell quickly:** a rule and its boundary, a trap, a known limit, a reason, what was measured worse and must not be tried again. A list of fields, values, routes, constants or defaults is named by its type or by `openapi.json`, not copied.
- **One home for each fact**, chosen by the table of folders; everywhere else links to it. A domain rule is moved into `domain/`, never copied from it. A choice nobody ruled on is marked so.
- **One file, one task.** A title and at most three lines on what is decided here, where the code starts and what it depends on. A file that reaches 20 KB is first cut, then split by task and entered above and in the code map.
- **In the same change as the code.** The build refuses a file that is too long, a working date and a link without a target (`RepositoryFilesTests`).
