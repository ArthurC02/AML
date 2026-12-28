# Architecture review

A review of the system as built, against the frame the user set on 2026-12-09: a cloud-native base; C4 as the lens (context, container, component, code); modules cut by domain-driven design, with `Aml.Core` as plain as it can be; non-functional requirements deciding the architecture's shape; and, because an Agent will be a second caller, solid identity and authorization, observability, and records that cost can be allocated from.

Everything marked **Proposed** is Claude's proposal and is not built; none of it is a ruling. Decisions that are the user's are collected in [decisions asked for](#decisions-asked-for). The rules in force stay in the domain and feature documents and in [decisions](../decisions.md).

## Summary

| Lens | State | The gap that matters most |
|---|---|---|
| C4 1, context | sound | the Agent is a named actor with no identity |
| C4 2, containers | two deployables with one versioned contract, the platform also as [three services on GCP](cloud-platform.md#services) | nothing applied to a real project |
| C4 3, components | dependency rules enforced by the build | none open |
| C4 4, code | one owner per rule, tests by decision table | outcomes passed as exceptions between a job and its worker ([code](#c4-level-4-code)) |
| DDD | the namespace order is a usable context map | one `Aml.Core` assembly serves both deployables |
| Core as POCO | no package, no I/O, no clock, no JSON | the match weight's default set is a fallback where a caller gives none |
| Identity and authorization | the bank host proves itself to the platform ([identity of the caller](../feature/platform-contract.md#operating-it)) | no person and no Agent is known on either host; everything below depends on it |
| Observability | traces, metrics, logs exported; alert rules; a platform request joined to its bank call by the caller's request id | no actor, no audit trail |
| Cost allocation | nothing that can be reconciled | no usage record; the caller only on the request line |

## Requirements that shape the architecture

A requirement is listed here only if it forces a structural choice.

| Requirement | Source | What it forces | State |
|---|---|---|---|
| Customer data stays inside the bank; exactly two name-carrying exits | [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) | two deployables; the platform keyed by document, never by person; no trace context across the boundary | built, tested (`PersonalDataBoundaryTests`) |
| A wrong MATCH or NO_MATCH costs far more than REVIEW | [decisions](../decisions.md#identity-and-identification) | deterministic rules decide, a model only reads; every decision explained by codes; a second model family reviews a deciding rule | built |
| A decision can be shown again | [lineage](../domain/case-and-explanation.md#lineage) | append-only revisions, inputs pinned with the Case, versions in the lineage | built for inputs and pages; the platform's readings are not pinned ([open](open-questions.md#external-sources)) |
| A Case can carry news by the hundred | user, 2026-12-09 | many URLs a request, fetch jobs independent of the connection, a streamed answer, a Case analysed at once and again when its pages settle | built |
| A site is asked one request at a time, at its own delay | [fetching](../feature/external-sources.md#fetching) | a floor on first-read latency (URLs on one site × delay); the reason reuse by URL matters | built |
| What was read of a news URL is kept; what a search found is not | user, 2026-12-09 | two retention classes in one page store (`transient`) | built |
| A second caller, an Agent, whose volume the bank does not control | user, 2026-12-09 | caller identity, authorization by operation and by resource, a quota and a usage record per caller | **not built** |
| One caller's burst must not starve another's work | follows from the row above | the fetch queue shared fairly between callers; interactive work ahead of bulk | **not built**: one queue, first come first served |
| Who did what can be shown and not denied | the bank's audit needs | an audit record apart from telemetry, written with the act | **not built** |
| The platform fetches what callers name, and holds a provider's key | [URL guard](../feature/system-overview.md#external-lookups) | every fetch through the address guard; egress limited by the network; keys in a secret store | guard built and tested; the rest [defined](cloud-platform.md#packages-of-work), never applied |
| The platform scales out | cloud-native base | a stateless platform host: state in managed stores, work in a queue any instance can take | built as the [cloud roles](cloud-platform.md#state), not run in a real project |
| Latency of an analysis | [service](poc-delivery-plan.md#service) | — | open; measured: about 0.6 ms CPU a Case without models, 0.3 to 8 s with the ONNX models by news length |
| Availability, recovery point and time | [operations](poc-delivery-plan.md#service) | replication and backup of both stores | open |
| Retention of revisions, pages, search runs, audit and usage records | [open questions](open-questions.md#external-sources) | storage lifecycle rules, deletion paths | open, except the [transient bound](../feature/platform-contract.md#transient-bound) of a search's pages |
| Clean licences only | [decisions](../decisions.md#licences) | no commercial package or model anywhere in either image | built |
| Other countries later | user, 2026-12-01 | country rules and thresholds as parameters, Taiwan one profile | partly: name statistics and identity numbers are profiles; text rules are Taiwan's |

**The open rows are architecture, not tuning.** Without a latency target the choice between an in-process worker and a managed queue cannot be argued; without recovery objectives the stores cannot be chosen between single-region and multi-region; without retention the usage and audit records have no lifecycle.

## C4 level 1: context

```mermaid
flowchart LR
  officer[Case officer] -->|reads the Case report, disposes| kyc
  aml[Bank AML system] -->|Cases: customer + candidate list records| kyc[KYC Screener]
  agent[Agent, later] -->|queries, URLs| kyc
  kyc -->|one query string| search[Search provider: Gemini with Google Search]
  kyc -->|fetch, obeying robots| web[Public web: news, rulings, pages]
  vendor[List vendor] -->|list Profiles| aml
```

**Gap.** The Agent appears in the user's plan and in no part of the system: there is no notion of who is calling, in code, in a stored row or in telemetry.

## C4 level 2: containers

What runs where: [deployment](../feature/system-overview.md#deployment) and [the platform on GCP](cloud-platform.md).

**Cloud-native properties.** Held: configuration from the environment, containers that run unprivileged on a read-only file system, health checks, a drain on shutdown, idempotent work with leases or generations, timeouts and failure classes on every outbound call, telemetry over OTLP, infrastructure as code checked in CI; and, on the cloud roles, no state in the instance, an identity between the services and secrets in a secret store. Not held: an image built and deployed by a pipeline, and anything proven on a real deployment, the streamed answer through a load balancer included.

## C4 level 3: components

### Bank host

```mermaid
flowchart TB
  subgraph Api[Aml.Api: endpoints, composition root]
    ep[Cases, Lists, Profiles, Batches, NewsDocuments, Searches, Codes endpoints]
  end
  subgraph Host[Aml.Hosting: what both hosts compose alike]
    hs[models, search provider, page reading, job worker, problem answers, telemetry]
  end
  subgraph Svc[Aml.Services: application services]
    cg[CaseInputGathering] --- ci[CaseIntake] --- cs[CaseService] --- bs[BatchService] --- jd[JobDispatcher] --- ls[ListService] --- ss[SearchService] --- pr[DocumentReceiver] --- pf[PageFetcher]
  end
  subgraph Core[Aml.Core: domain]
    an[CaseAnalyzer] --> id[IdentityAdjudication] & sc[Cases.Conditions] & asm[Cases.Assessment]
    ex[Cases.Explanation] --> an
  end
  subgraph Infra[Aml.Infra: adapters]
    st[Persistence] --- rd[Txt / Html readers, xlsx report sink] --- pc[Platform clients] --- md[Ollama, ONNX models] --- sr[Search provider]
  end
  ep --> Host --> Svc --> Core
  Host --> Infra --> Core
  ep --> Svc
  ep --> Infra
```

`Aml.Platform` sits where `Aml.Api` does, over the same `Aml.Hosting`. The [dependency rules](../../AGENTS.md#projects-and-dependency-rules) and what the deciding code may read are held by the [build checks](poc-delivery-plan.md#build-checks).

### Platform host

What each role holds is in [services](cloud-platform.md#services). One component of the target picture is rules and no component: the evidence quality check, whether a quote matches its source. The second look keeps only a quote found in the text, and the bank's client refuses a reading whose quote is not in the text it sent (`QuoteGrounding.Grounded`, `StageFaithfulness`). No separate step checks a digest's events or marks omissions.

**The page store's port needs no transaction**, since BigQuery has no cheap one and a managed queue shares none with the data: each operation writes in an order whose every prefix is harmless ([the page store's writes](../feature/pipeline-api-and-batch.md#the-page-stores-writes)). **Gap:** on SQLite the job store's dead letter still fails a dead fetch job's page in its own transaction (`Document.FailDeadLettered`).

## Domain-driven design: the context map

The Contexts, their sides and relations have their home in [contexts and boundaries](../domain/contexts-and-boundaries.md); how the namespaces follow them, in [namespace order](poc-delivery-plan.md#namespace-order).

**Between the deployables.** On the bank side the checks of every answer (`PlatformAnswer`'s strict reading, `ReadingFaithfulness`'s against the text sent) are the anti-corruption layer towards the platform's public data; `Infra/Search/Gemini/` is the one towards the search provider. The Agent will be a second customer of the same published language, the [platform contract](../feature/platform-contract.md).

Findings:

1. **One assembly serves both deployables.** The platform's image contains the identity and Case code it must never run; only the build's checks keep the platform from calling it (`AML0008`).
2. **`Cases` holds formats beside the analysis**: the page snapshots' file names (`DocumentCandidates`). The other Case input files are in `Contracts/Cases/CaseFiles.cs`.
3. **Domain types are also the API's types.** `Description` attributes and `Sensitivity` marks on Core records are read by the bank host to build its schemas. The contract cannot move without moving the domain; a deliberate shortcut while the contract may still change.

## How plain is Core

`Aml.Core` has no package and no framework reference, no logger, no HTTP, no file access, no clock, no random source, no generated identifier, no JSON and no storage port (`AML0004`, `AML0005`, `AML0009`). What is not plain domain code, and why it stays:

| Kind | Verdict (Claude's, not ruled) |
|---|---|
| Source ports with `Task` signatures (page judge, web search, received pages, stage readings) and the synchronous model ports | keep: they are the domain's questions to the outside |
| Exceptions about transport (`Platform…Exception`, `WebSearch…Exception`) | keep with their ports, named for what the port could not do, not for HTTP statuses |
| Embedded reference tables (romanization, variants, name statistics, the match weight's parameters) | keep: reference data of the domain; one table (`hans-hant`) is loaded by two owners and should have one |
| `Description` and `Sensitivity` attributes | keep for now (finding 3 above) |
| `FellegiSunterParameters.Default` as the fallback where a caller gives no set | open: making the set required touches some 540 call sites, mostly tests |

## C4 level 4: code

- **Held.** One owner per rule. Decision tables are one theory with a row a cell, expected values from the documents. Time and outbound calls are injected. Missing values stay missing. Every emitted code is in the catalog.
- **Gap.** `Aml.Services` uses exceptions as control flow between a job and its worker in four places (input superseded, stage answer missing, fetch to retry, search pages pending); typed results would say the same without a throw.

**Values that own their rules**:

| Value | Owns |
|---|---|
| `PartyIdentification` with `IdentificationType` | what a type is, the compared country, the comparable number and key, "same kind as". The merge filters identification types and the index's identification route does not |
| `TaiwanNationalId` | the check digit, the gender digit, the three-position difference, and whether the number is written inside another ([hard conflict gate](../domain/identity-rules.md#hard-conflict-gate)) |
| `SourceProfile` | what kind of record it is, and whether its own data puts it in doubt: a suspect date of death, a deceased flag against the date, an unreadable field |
| `ScreenedPair` | what the subject and the Profile say together without a text or a rule's number: a death before the account opening, a direct identifier on both sides, whether the notes are read |
| `CandidatePair` | the pair prepared once: real dates kept, texts and notes read, national IDs compared, the analysis date. The contrast keeps its own two steps: it reads no text, and a pair made without the texts would read as one whose texts say nothing |
| `ProfileKey` and the ids in `SharedKernel/Ids` | a key's rules; an id of one kind cannot be passed as another's. Text only at the edges (JSON, SQL, a route, a log). Still text: `NewsStageRequest.ReadingKey` (an id, a key or a position by turns). Not typed, on purpose: a URL, whose reading already has an owner |
| `CountryCode` | an ISO 3166-1 alpha-2 code and nothing else; Taiwan is named once. The country text of a subject, a Profile or an identification stays as read, since text that names no country decides that it stays unknown |
| `Finding` | the written form `CODE:place`, and the question whether a field is ambiguous, unreadable or a placeholder. A field covers its numbered ones (`國籍` covers the reader's `國籍 1`), so equality of the place would change decisions. JSON turns it to text in one place, `AmlJson` |

Control statements in `src/` nest at most one level deep (user, 2026-12-12), held by the build (`AML0010`); no method is excepted.

## Identity and authorization

**As built.** Between the bank host and the platform: an identity token on every call where `Platform:Audience` is set, checked by Cloud Run and not by the code ([identity of the caller](../feature/platform-contract.md#operating-it)). Of a person or an Agent: nothing. No stored row names who created a Case, started a search, imported a list or downloaded a report, and the bank host's request limit is per instance.

**Proposed.**

1. **Three kinds of principal**, each a validated token, never a header the caller writes: a *person* at the bank host (the bank's Entra ID); a *service* (the bank host calling the platform; a batch client calling the bank host); an *Agent acting for a person*, a token that carries both the Agent (actor) and the person it acts for (subject), obtained by token exchange.
2. **The platform sees a service or an Agent, never a person.** No token, tag or record that reaches the platform names a bank employee, as none names a customer.
3. **Authorization by operation and by resource.** A scope per operation family on each host; on top of it, on the bank host, which Cases a person or an Agent may read (a decision asked for below), an Agent never more than the person it acts for. On the platform every page is public data and shared. A policy per endpoint; no check inside domain code.
4. **The caller as a value the application layer receives**, a small record made by the host from the validated token; Core never sees it. The platform reads the bank's identity token again to learn *which* caller it is.
5. **Quota per caller on the platform**, counted in the units queued (URLs, queries), not in requests, held in a counter that is updated atomically with the acceptance of the work and is separate from the usage ledger; refused with a problem code of its own. A ledger read at request time would be slow and would let a burst through before its rows are visible.
6. **Fair use of the fetch queue.** Work is taken by caller in turn, interactive before bulk, so one caller's 500 URLs do not hold another's ten.
7. **Who did what.** Each stored write names its caller; reads of Cases and report downloads leave an audit event, on the bank host.

## Observability

**As built.** One activity source and one meter; spans for the analysis, the search, the page and judgment jobs and the report besides the request spans. Logs are structured and carry ids, never a name or URL. Trace context does not leave the bank host; a random [request id](../feature/platform-contract.md#request-id) does, and is the one join between a bank call and the platform's record of it. The alert rules' thresholds are placeholders and no tool has checked their expressions.

**Gaps.**

1. **No actor on anything**: no span, metric or log says who asked.
2. **No audit trail distinct from telemetry.** Telemetry is sampled and lossy by design; who read which Case must be neither.
3. **Unmeasured work.** No instrument for the news models, the second look, bytes fetched, a search provider call, or the model's token counts. No sampler is set. No resource attribute but the service name.
4. **No alert watches a caller's quota or cost.**

**Proposed.**

1. **Caller on every platform span and log**, as a low-cardinality attribute (the service or Agent).
2. **An audit event store** on the bank host, append-only: who (caller, actor, subject), what operation, on what (Case id, search id, page id), when, outcome. On the platform the audit record names the service or Agent and the operation only. Where the store has no transaction with the write it describes, the event is written first and the write refers to it, so a write without an event cannot exist.
3. **Instruments for the units cost is counted in** (next section), and a stated sampler.

## Cost allocation

**As built: nothing that can be reconciled.** There are counters of model calls and logs of queries sent and pages kept for a search, but no token or character counts, no fetch volume, the caller only on the platform's [request line](../feature/platform-contract.md#request-id), and metrics are not a ledger.

**Proposed: a usage record, written once per billable attempt, by the one place that makes it**: an id and time per attempt that reached a provider or did the work (a retry is a second record, because it is a second cost; a failed or refused one is recorded with its outcome); the caller, from the validated token; the operation; the unit and quantity (queries; pages fetched with their hops; bytes; characters read by a model; model calls, seconds and tokens); the provider or model and its version; the caller's request id.

- **A fetch job carries its caller and request id**, so work done after the request ended is still attributed. Today the job's payload holds the page id and URL only.
- **A page fetched once and read by many.** The fetch is recorded against the caller whose request queued it; a later caller answered from the store gets a record of a stored read at no provider cost. Whether the first caller alone bears the fetch is [asked below](#decisions-asked-for).
- **No free-text tag crosses.** A caller-declared allocation tag would be a channel for Case-derived values and a key that joins a customer's search, URLs and readings on the platform. Allocation finer than the caller (a Case, a business line) is done by the caller in its own systems by joining on the request id.
- **On the platform** the records go to an append-only table beside the fact store; the platform's own running cost is shared out by each caller's share of the recorded units. **On the bank host** the same record covers the work done in the bank, and there it may name the Case.
- **Kept work nobody collects.** The platform finishes every queued fetch whether or not the caller returns (user, 2026-12-09); the usage record is what shows that cost and whom it belongs to.

## Order of work

Each step is usable alone; later steps depend on earlier ones.

| # | Step | Why here |
|---|---|---|
| 1 | Caller identity: the record, the token checks on both hosts, scopes by operation | everything Agentic and every cost figure needs it |
| 2 | The dead letter's page failure out of the job store's transaction | the last place where the page store needs one |
| 3 | Usage records, audit events, the quota counter, fair use of the queue | needs 1 |
| 4 | If still wanted, Core split by context (kernel, public data, screening) so the platform's image holds no deciding code | the build's checks give most of it |
| 5 | Images built and deployed by a pipeline; a first real deployment, with the stream run through its load balancer | needs the user's word and a project |

## Decisions asked for

1. **Latency targets**: an analysis (interactive and batch), a page answered from the store, a first fetch.
2. **Availability and recovery objectives** for each host.
3. **Retention** of audit events and usage records, beside the stores the [open questions](open-questions.md#external-sources) ask about.
4. The identity provider is the bank's Entra ID ([decisions](../decisions.md#application-persistence-and-batch), 2026-12-12). Still asked: whether workload identity federation to Google, as built, is acceptable from the bank's cluster, and **who may read which Case** (all officers, by branch, by assignment): the resource rule an Agent inherits.
5. **What cost is allocated to on the platform**: the caller alone (proposed), with anything finer done by the caller in its own systems.
6. **Who bears a fetch that others reuse**: the first requester, or shared among those who read it within a period.
7. **Whether Core is split by context** (step 4), which costs a wider change of every project file for a guarantee the build's checks give most of.
