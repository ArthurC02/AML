# Platform and licence decisions

Why the application, its storage and its deployment have their shape, what a domain document is, and which libraries, models and texts may be used. The mechanisms are in [persistence](../feature/cases/persistence.md), [jobs](../feature/cases/jobs.md) and [the platform on GCP](../feature/platform/on-gcp.md); the dependency rules in [AGENTS.md](../../AGENTS.md#projects-and-dependency-rules).
"(user)" marks a ruling only the user may change; an unmarked decision is the project's own and stands until the user rules otherwise. The application structure and stack are subject to the bank's technology governance.

## Structure and deployment

- **One application on the bank's side.** The Contexts are folders and namespaces, deployed together: volume is modest and distributed services would add network, deployment and consistency cost before a measured need.
- **Two systems after the PoC, separated by personal data** (user). Runtime Query runs inside the bank; Data Processing for the public sources runs on a platform in GCP Taiwan, reached through one service API.
  - The bank side only compares, decides and produces the result. Analysing text and extracting fields is the platform's work, attached news with the list Profile's names included, so no model runs inside the bank in the target (user).
  - The platform only answers queries. A query key is never sensitive data; the two exits that carry the customer's name stay, because neither can be made without it (user); everything else is asked by a document key.
- **Each Case is judged as a new Case, independent of the subject's earlier Cases** (user). The bank raises Cases on events and, for a customer judged MATCH, periodically, so the same customer recurs by design. A change of customer data, of a list Profile or of a policy version starts nothing by itself.
- **Once `CaseIntake` has created a Case, `CaseService` is the only writer of its state**, through `ICaseStore`. Review keeps it so; the compiler does not.
- **API only**, documented with OpenAPI: a UI would test neither adjudication nor traceability.
- **Stack**: C# on a bank-approved .NET LTS, ASP.NET Core, a relational database, Linux containers.
- **Dependencies between projects run one way**, so decision logic cannot depend on infrastructure at compile time.
- **External technologies are met through ports and adapters** (user), held by the build (`AML0022`). An adapter keeps its vendor in its name (`GeminiWebSearch`, `XlsxReportSink`), the one place the name belongs. Adapters are separated by folder and build check, not by a project each, which would add build cost for nothing the check does not give.
- **Identity and authorization come from the bank's Entra ID** (user). The integration is built when the user says. Until then the bank host authenticates no caller and no person; the platform knows its callers by service account and what each may do. So both hosts run only on a closed network. What is open: [architecture](../open/architecture.md#identity-and-authorization).

## Persistence and jobs

- **SQLite for the PoC, designed for SQL Server or Oracle.** Dapper for data access, DbUp for schema scripts, no EF Core. Switching means a dialect class, a catalog and DDL scripts; Oracle's pitfalls (`''` as NULL, `:` parameters, identifier limits) surface only on Oracle.
- **All DML and the connection settings are in one XML catalog per database**, validated at startup against `Sql.xsd`: bank reviewers prefer SQL they can read.
- **Work runs from a database job table and a hosted `BackgroundService` with optimistic claiming**; the claim SQL is the same on every provider. A scheduler answers *when*, not per-item business state, so one, if ever needed, only enqueues into the same table. Ceiling: many concurrent workers waste claim attempts; move to `UPDLOCK, READPAST` or `FOR UPDATE SKIP LOCKED` when that is measured.
- **Only the write that ends a job is durable among a job's writes**; every API write is durable. The log sync dominates throughput, and a replayable write (`WriteDurability.Replayable()`) may roll back after a power loss: the job runs again after its lease with the same inputs and result. The ending write must be durable because [the change feed](../feature/cases/bank-api.md) may give no number twice; it also makes the job's earlier writes durable.

## Domain documents

- **The documents under `docs/domain/` are the authority for the domain's facts, and the work around them does not change them** (user). They change only when new domain knowledge appears, and how far is assessed then. A fact that moves whenever a requirement, a plan or an implementation is edited is no authority.
- **Everything else may be consulted and is never the domain document** (user): hosts, adapters, deployment definitions, plans and code record a state of the work and may be rewritten whole.
- A fact in the Registry rests on a passage of a domain document. A citation of code, a test or a contract snapshot beside it shows that the fact is implemented, and decides nothing when it disagrees ([Registry](../development/registry.md)).

## Licences

In a bank each commercial dependency needs procurement and legal review.

- **Libraries.** No commercially licensed package. MediatR, AutoMapper and FluentAssertions are commercial: plain handler classes, hand-written mapping and xUnit `Assert` stand in their place. Built-in .NET capabilities come before a new package, and any package goes through the implementation baseline ([build checks](../development/build-checks.md)).
- **Models.** Code and weights are permissive (Apache-2.0, MIT), and no training corpus is known to forbid commercial use.
  - A corpus that is not published does not rule a model out; a corpus known to be licensed for non-commercial use does.
  - CKIP models are not used: GPL-3.0, trained on corpora licensed for non-commercial research (Academia Sinica Balanced Corpus 4.0, OntoNotes 5.0, Chinese Gigaword).
  - The base model is `bert-base-chinese` (Apache-2.0).
- **Training text.** Court judgments and government press releases (outside copyright under 著作權法第 9 條) and news the bank has licensed for training. The bank makes the labels. Ordinary press articles are not used for training until the bank's licence allows it.
- **Training outside, running in .NET.** Training and ONNX export run in Python outside the solution; the system runs the exported models with ONNX Runtime (MIT). Model files and gathered text stay outside the repository.
- **The language model that reads news is Gemini 3.5 Flash-Lite, through the Gemini API** (user). No GPU is rented. It is a setting (`StageModels:LlmModel`, `llm_model` in `deploy/cloud`), so another model needs no change of code; the reader runs only where `StageModels:LlmUrl` is set. On public articles its legal stage missed the bar of 0.80 set for the lower end of the interval.
- **The embedding model of the second look is EmbeddingGemma** (user): `google/embeddinggemma-300m`, under the Gemma Terms of Use and not Apache-2.0. The terms allow commercial use and carry use restrictions; the user accepted them for this model. It is read from an ONNX export published for transformers.js, whose source and file hashes are recorded in `THIRD-PARTY-NOTICES.md` before it is deployed. Without `StageModels:EmbeddingDirectory` the second look is off.
- **Public texts of the Judicial Yuan, the Taipei District Prosecutors Office and the Criminal Investigation Bureau may be fetched for measurement only** (user), with attribution and never for training. Any other source is the user's decision.
- **Statementdog's text may be fetched** (user), and that one site only. 財報狗 (`statementdog.com`) is fetched directly for text that names financial products, to measure how a product is read from a text. Its terms forbid automated access and reuse without written consent; the user ruled with that known. The other commercial finance sites (Yahoo, MoneyDJ, Anue, WantGoo, the newspapers) are not fetched. The text stays outside the repository, and training on it needs the user's word.
