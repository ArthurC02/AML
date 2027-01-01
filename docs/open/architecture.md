# Open architecture

What the architecture still lacks and which decisions it waits on. **Nothing proposed here is built, and no proposal is a ruling**: proposals are the project's, the decisions are the user's.
What is in force is in the [platform decisions](../decisions/platform-and-licences.md) and the [platform contract](../feature/platform/contract.md); questions of policy and sources are in [questions](questions.md).

## Requirements without a target

Each forces a structural choice, so it is architecture and not tuning.

| Missing | What cannot be chosen without it |
|---|---|
| latency of an analysis | an in-process worker or a managed queue |
| availability, recovery point and time | stores in one region or several, replication, backup |
| retention of revisions, pages, search runs, audit and usage records | lifecycle rules and deletion paths; only a search's own pages have a bound |
| who did what, undeniably | an audit record apart from telemetry |

Country rules are parameters for name statistics and identity numbers only; the rules that read a text are Taiwan's.

## Service targets, not measured

Adopted to start with, to be corrected by measurement. No load run and no outage run exists.

| Quality | Target | To be checked by |
|---|---|---|
| receipt of a Case, reading one, a report | under 1 s, 0.5 s and 2 s at the 95th percentile | a load run on synthetic Cases |
| time to finish | 15 minutes at the 95th percentile with the cloud up | the same Cases, the cloud switched off half way |
| load | 520 Cases a day, a peak of 60 an hour (assumed) | the same load run |
| provider quota | 520 Cases with 4 queries each exceed the default 1,500 a day; only Cases still open are searched, and their share is not known | counting queries a day |
| evolution | either side can be released first | the last release's bank client against the new platform |
| a Case running past its bound | an alert; none of the rules in `deploy/observability/alerts.yaml` watches it | the alert rules |

## Identity and authorization

As built, the bank host sends an identity token where `Platform:Audience` is set, and the platform reads from it which caller it is and what that caller may do. Of a person nothing is known: no stored row names who created a Case, imported a list or downloaded a report, and the bank host's request limit is per instance.

Proposed:

- Three kinds of principal, each a validated token and never a header the caller writes: a person at the bank host, a service, and an Agent acting for a person (a token carrying both, by token exchange).
- The platform sees a service or an Agent, never a person: no token, tag or record that reaches it names a bank employee.
- Authorization by operation on each host, and on the bank host by Case as well; an Agent never more than the person it acts for. One policy per endpoint, no check inside domain code.
- The application layer receives the caller as a small value made by the host. Core never sees it.

## Observability

- **No actor on the bank host**: no span, metric or log says who asked.
- **No audit trail.** Telemetry is lossy by design; who read which Case must not be. Proposed: an append-only event store on the bank host (who, which operation, on what, when, outcome), written before the act where it cannot share its transaction, so a write without an event cannot exist. Reads of Cases and report downloads count. On the platform the record names the service or Agent and the operation only.
- **Unmeasured work**: news models, the second look, bytes fetched, search provider calls, model tokens. No sampler is set, and the service name is the only resource attribute.
- No alert watches what a caller costs, and nothing limits it (by ruling there is no quota).
- The alert thresholds are placeholders.

## Cost allocation

Usage lines say who used what, one a request and one a page fetched. They count no tokens, bytes or retries, a log line can be lost, and the bank host has none.

- Proposed: one usage record per billable attempt, written where the attempt is made. A retry is a second record because it is a second cost; a failed one is recorded with its outcome.
- **No free-text allocation tag may cross to the platform**: it would be a channel for Case-derived values and a key joining a customer's search, URLs and readings. Anything finer than the caller is allocated by the caller, joining on the request id.
- Decided and built: cost is allocated to the caller alone, and a fetch is recorded under whoever queued it. A fetch nobody collects shows up there too.

## Structure

- **One `Aml.Core` serves both deployables**, so the platform's image contains the identity and Case code it must never run; only a build check (`AML0008`) keeps it from calling it.
- **Domain types are also the API's types**: `Description` and `Sensitivity` attributes on Core records build the published schemas, so the contract cannot move without the domain. A deliberate shortcut while the contract may move.
- **The dead letter fails a page in the job store's transaction** (`JobStore.TellOwnersAsync`, `Document.FailDeadLettered`), the last place where the page store needs a transaction. BigQuery has no cheap one, and a managed queue shares none with the data.
- **Outcomes thrown as exceptions between a job and its worker**: `CaseInputSupersededException`, `StageAnswerMissingException`, `PageFetchRetryException`, `DocumentsPendingException`, `SourceAwaitedException`. Typed results would say the same.
- **`hans-hant.txt` is read by two owners**, `CharacterVariants` and `WrittenText`; it should have one.
- **`NewsStageRequest.ReadingKey` is text**, by turns an id, a key or a position; the other ids are typed.
- **`FellegiSunterParameters.Default` is a fallback** where a caller gives no parameter set; making the set required touches about 20 places.
- `Cases` holds the page snapshots' file names (`DocumentCandidates`) beside the analysis; the other Case file names are in `Contracts/Cases/CaseFiles.cs`.

## Order of work

Each step stands alone.

1. Caller identity on the bank host; every audit record needs it.
2. The dead letter's page failure out of the job store's transaction.
3. Audit events on the bank host, after 1.
4. If still wanted, Core split by Context (kernel, public data, screening).
5. Images built and deployed by a pipeline, and a first real deployment with the streamed answer run through its load balancer. CI builds the images and deploys nothing. It needs the user's word and a project.

## Decisions asked for

1. Latency targets: an analysis, interactive and batch; a page answered from the store; a first fetch.
2. Availability and recovery objectives of each host.
3. Retention of audit events and usage records, beside the stores.
4. Who may read which Case (all officers, by branch, by assignment): the rule an Agent inherits. And whether workload identity federation to Google is acceptable from the bank's cluster.
5. Whether Core is split by Context: a change of every project file for a guarantee the build check gives most of.
