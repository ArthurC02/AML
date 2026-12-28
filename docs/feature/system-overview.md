# System Overview

> What is built, validated and still open: [PoC delivery plan](../plan/poc-delivery-plan.md#state).

## Objective

Build a traceable identity adjudication flow for customer and related-party screening against Sanction, PEP/RCA, official-list and adverse-information Profiles.

## Scope

### Included

- structured HTML or controlled source documents (PoC input: the supplied `.txt` exports and HTML pages);
- multilingual names, partial dates, nationality, identification and address evidence;
- candidate retrieval and Profile-level deduplication;
- identity decisions NO_MATCH, REVIEW, internal PROBABLE_MATCH and MATCH, concluded by the rules in [identity rules: outcomes](../domain/identity-rules.md#outcomes);
- source-condition HIT, NOT_HIT and UNKNOWN;
- the [explanation](../domain/case-and-explanation.md#the-explanation) of every system decision, with the [evidence score](../domain/case-and-explanation.md#the-evidence-score), which decides nothing;
- batch execution, retry, idempotency and analysis revision;
- API with OpenAPI / Swagger UI ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

### Excluded for Phase 1

- unrestricted web search ([grounding search](external-sources.md#grounding-search-source-3));
- OCR where structured HTML is available;
- universal news event extraction;
- automatic identity decisions for organization, vessel and other non-person Profiles beyond an equal valid registration number of an organisation record or an equal valid IMO number between a ship and a vessel record ([direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)): every other entity pair stays REVIEW, never NO_MATCH, until the entity rules are validated with an entity Golden Case ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities));
- any model's verdict as the identity decision or the score, and AI-assigned match probabilities ([decisions: identity and identification](../decisions.md#identity-and-identification));
- photo or face comparison;
- the scoring rule's score deciding a result: ruled out, not deferred (user, 2026-12-07; [the evidence score](../domain/case-and-explanation.md#the-evidence-score)); the match weight's parameter set is the one set the user ruled may decide, under its guards ([calibration weight](identity-adjudication.md#calibration-weight));
- any UI;
- the human workflow ([identification, not disposition](../domain/case-and-explanation.md#identification-not-disposition)).

A wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make; what guards against it and what is not yet shown: [review priority](../domain/screening-and-sources.md#review-priority), [open questions](../plan/open-questions.md#identity-policy).

## What evidence is worth reading

The principles every reader, rule and measurement is judged by; the specs apply them.

1. **Public documents serve the match.** News, judgments, agency releases and web pages are read to help decide whether a Case matches. A fact is worth extracting only if it can support MATCH or NO_MATCH and has a counterpart on the customer record; anything else is not built, tuned or measured.
2. **Three outcomes change a Case today**: NOT_APPLICABLE, NO_HIT and HIT, by the [combination matrix](../domain/screening-and-sources.md#combination-matrix) (`Cases/Assessment/Assessment.cs`, `AssessmentPolicy.Combine`). HIT needs an automatic MATCH on a HIT condition; every other pair is REVIEW. Support evidence short of MATCH (PROBABLE_MATCH, partial support) changes only review priority and the explanation, and the legal stage only the explanation and, for a page person, a condition's HIT or UNKNOWN, which combine alike unless the identity is MATCH.
3. **A wrong MATCH or NO_MATCH costs far more than a REVIEW.** A rule concludes only where the evidence is direct or its error risk is measured; the decided rate, the primary measure, is judged after that, never in its place.
4. **Synthetic sets check logic.** Decided rates on the synthetic sets show that the rules do what the specs say; they are not performance figures.
5. **The real Case shape** (fields, no data). The customer side has a full birth date, gender, identification number with its type and issuing country, nationalities, a coded occupation, alias, title, birth place and addresses; no employer name and no relatives. The vendor Profile is in English, often without a birth date, with names, gender, country rows, a relatives table, a category and free-text notes. Attached news has a dated header. The case file carries the bank's recorded decision and reason per candidate row, read as an imported decision and never used as evidence ([extraction](extraction-and-normalization.md#file-layouts), [legacy review records](extraction-and-normalization.md#legacy-review-records)).
6. **What real documents allow** ([the counts](../plan/poc-delivery-plan.md#real-material)). On agency releases and judgments names are mostly masked and an age or birth date beside a full name is essentially absent, so the [stated-value rule](identity-adjudication.md#two-year-conflict-on-stated-values) rarely fires there. Readings too rare on real material, or without a counterpart on the customer record (company and position: no employer field), are not built.

## Operating architecture

Explicit rules decide the match, never a model; models only read text upstream: the news models for the reviewer, and two optional stage models in the vote on the legal stage ([three readers](watchlist-and-adverse-information.md#three-readers)). The architecture has two halves split by personal data.

- **Data Processing** handles lists and public data (official lists for Sanction/PEP/RCA, public news and court rulings, other public sources). It holds and uses no customer personal data and refreshes on a schedule or on an event.
- **Runtime Query** analyzes and adjudicates one Case. Customer personal data enters here; what may leave the bank is listed once in the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary).

| Step | Half | Content | Spec |
|---|---|---|---|
| 1 Acquisition and pre-processing | Data Processing | fetch files or data, clean and convert formats, parse structure | [extraction](extraction-and-normalization.md#sources-and-refresh), [external sources](external-sources.md) |
| 2 Normalization | Data Processing | names, date precision, country, identification, address | [extraction](extraction-and-normalization.md#name-normalization) |
| 3 List index and Profile | Data Processing | list Profiles, the search index, Profile deduplication | [retrieval modes](identity-adjudication.md#retrieval-modes), [Profile import](pipeline-api-and-batch.md#profile-import) |
| 4 Case input | Runtime Query | customer data and candidate table; every source in the input is used | [REST resources](pipeline-api-and-batch.md#rest-resources) |
| 5 Candidate retrieval and deduplication | Runtime Query | the case table's candidates, the list search on request, one alert per Profile | [deduplication](identity-adjudication.md#profile-level-deduplication) |
| 6 Field comparison and evidence | Runtime Query | employment and relatives have no customer-side data yet | [comparison measures](identity-adjudication.md#comparison-measures) |
| 7 Hard conflict and identity decision | Runtime Query | same person, different person or cannot tell | [identity rules](../domain/identity-rules.md) |
| 8 Source condition, matrix and recommendation | Runtime Query | list conditions, combination matrix, advisory Article 22; the 65% ruling is flagged, not applied ([the ruling](../domain/screening-and-sources.md#the-2026-10-14-ruling)) | [screening and sources](../domain/screening-and-sources.md) |
| 9 Report | Runtime Query | Case summary, alert views, revision records, the Case report | [case report](pipeline-api-and-batch.md#case-report) |

## Deployment

Phase 1 baseline:

- the bank's ASP.NET Core host (`Aml.Api`), which alone holds Cases and decides; by default it also reads attached news, fetches received pages and asks the search provider itself, as one application, and with `Platform:Url` set takes all of it from the public-data platform's host (`Aml.Platform`, [platform contract](platform-contract.md));
- one relational database: SQLite in the PoC, replaced by Microsoft SQL Server or Oracle ([persistence](pipeline-api-and-batch.md#persistence));
- one durable job table;
- OpenTelemetry traces, metrics and structured logs; trace context stays inside the bank host, and a platform request is joined to its bank call, inside the bank only, by a random [request id](platform-contract.md#request-id);
- containerized deployment to approved Kubernetes/OpenShift or server platform.

The deployment the system is headed for, decided by the user, puts the two halves in two systems: Runtime Query on-premises inside the bank, and Data Processing for the public sources on a platform in the cloud. It is a plan; [what the PoC has of it](#what-the-poc-has-of-it) says what exists. This section says where each part runs and what crosses between the two; the rules of each part stay in the feature documents.

### The split

```text
 On-premises, inside the bank                     Cloud, GCP Taiwan (asia-east1)
┌──────────────────────────────┐   news URL /    ┌──────────────────────────────────┐      ┌────────────────────────┐
│ AML system ──► KYC system    │   query /       │ AML public-data platform         │ ◄─── │ public sources         │
│  case, customer data,        │   lookup        │  fetch, parse, extract, check,   │      │ judgments, news, web   │
│  KYC list                    │ ──────────────► │  store public data               │      └────────────────────────┘
│  list check, identity match, │                 │                                  │ ─ ─► ┌────────────────────────┐
│  decision, report            │ ◄────────────── │  no customer record, no Case id, │      │ external search        │
│        │                     │   public data   │  no match result, no report      │ ◄─ ─ │ approved interface     │
│        ▼                     │   and sources   └──────────────────────────────────┘      └────────────────────────┘
│ report (xlsx) ──► reviewer   │
└──────────────────────────────┘
```

| | On-premises (the bank) | Cloud (GCP Taiwan, asia-east1) |
|---|---|---|
| Half | Runtime Query | Data Processing, for the public sources |
| Holds | Cases, customer and transaction data, the KYC list, the Sanction / PEP list index (`list_profile`), every comparison, decision and report | public documents, the facts read from them, their sources and versions |
| Never holds | | a customer record, a Case id, a match result, a report |
| Decides | whether a list or public person is the customer, the source condition, the result | nothing about a customer; it reads public text into facts with their evidence |

The Sanction / PEP list index is on-premises because the list arrives with the case. The link between a Case and what the cloud returned for it is kept on-premises only. The report and every reviewer-facing text are in Traditional Chinese, for the bank's officers in Taiwan ([result labels](../domain/screening-and-sources.md#result-labels)), and a person confirms the result.

### Cloud: the AML public-data platform

Three Cloud Run services, a Gemma server on a GPU instance in the region, Cloud Storage for the documents, BigQuery for the facts and Cloud Scheduler for the collection of court judgments: [the platform on GCP](../plan/cloud-platform.md). No Gemma version is fixed; the 26B model is expected. The GPU is an option GCP offers at its Changhua (彰濱) data centre in Taiwan.

One path serves every document, whatever flow brought it: fetch safely ([URL guard](#external-lookups)) and parse; extract the persons, organisations and events, each person's legal stage, each with the original text it rests on; check the format and that every quote is in the text, marking what is missing and keeping what is stated apart from what is inferred; store or not, by flow, once per content and with the extraction version; answer with the sources and the checker's findings.

The legal stage is read by the three readers and their vote ([three readers](watchlist-and-adverse-information.md#three-readers)); the classifier and the small news models are ONNX files, Gemma the language model. Whether a person is the customer is not asked in the cloud at all.

### Three data flows

| | A: court judgments, collected on a schedule | B: news by URL | C: grounding search |
|---|---|---|---|
| Started by | the scheduler | the KYC system sends news URLs, all of one request together | the KYC system sends a query |
| Leaves the bank | nothing for the collection; the lookup carries the name forms, the birth year and whether the customer is a natural or a legal person | the URLs | the query, which holds the customer's name |
| Cloud does | collects the judgments that changed, processes them | fetches the page, processes it | queries the approved search interface, filters the results by its allowlist, fetches and processes the pages of those kept, as in B |
| Stored in the cloud | yes | yes | nothing of the search; the pages found are held for a bounded time only ([the transient bound](platform-contract.md#transient-bound)) |
| Returned | on a lookup, the persons found, each with its document | the extraction, after it is stored | the results, and the extraction of the pages kept of them |
| Specified in | [court judgments](external-sources.md#court-judgments-source-1) | [received URL](external-sources.md#received-url-source-2) | [grounding search](external-sources.md#grounding-search-source-3) |

- **A is collected without the bank and looked up by the bank.** The collection knows no customer. The bank then asks a lookup and receives the persons of that name with the judgments that name them; the news of flow B the platform has kept can be looked up with them. It is the only exit where more than the name leaves ([the lookup](#the-flow-a-lookup)).
- **B returns only what is stored.** The answer is sent after the store succeeded, so the bank never holds a reading the platform cannot show again.
- **C carries the customer's name**, since a search for a customer cannot be run without it; the platform runs one query at a time (`searchWeb`) and keeps nothing of it ([what the platform keeps](../domain/contexts-and-boundaries.md#what-the-platform-keeps)). The snapshot a Case uses is pinned in the Case inside the bank, and the record of the search (`search_run`) stays with the Case too.
- **The search interface is outside the region.** It is a third party: where it processes a query and what the provider keeps are reviewed separately, before flow C is used. Only the pages it finds are used, never a generated answer.

### The flow A lookup

A lookup is candidate retrieval: it brings back the public persons who could be the customer. Whether one of them is the customer is decided inside the bank, so the lookup needs what finds them, the name, and nothing that decides. It looks in the court judgments the platform collects, the news submitted before by its URL and kept, or both. Of news it can say only what those pages say, never that there is none. The birth year is sent for one reason only: a common name returns many persons who are plainly someone else.

| Field of the Case | In a lookup | Why |
|---|---|---|
| name forms (as written, Traditional, romanized) | always | the key the persons are found by |
| natural or legal person | always | a legal person is not covered (below), so a lookup for one is refused instead of finding nobody |
| birth year | yes, the year only | leaves out persons whose stated birth year or age cannot be the customer's |
| the sources | when not both | the bank's choice of where to look, nothing of the customer |
| gender | not sent | only a list Profile's own gender field concludes `NO_MATCH` ([opposite genders](identity-adjudication.md#opposite-genders)), and every gender the platform holds is read from a text, so it could leave nobody out |
| everything else the [personal data boundary](../domain/contexts-and-boundaries.md#what-never-leaves) names | never | each points at one person, or ties the lookup to a Case |

What the platform may do with the birth year:

- **It leaves out a person only where the bank's own rule would conclude `NO_MATCH` on the same facts**, the [two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values), under that rule's own conditions, all of them:
  - the person is named by a full name form ([which forms conclude](identity-adjudication.md#age-stated-in-a-source));
  - every stated birth year and age of that person is off, not just one: a stated birth year three or more years from the customer's, a stated age whose possible birth years at the report date are all three or more years away. Two dates in years two apart can be little more than a year apart, so a difference of two years counts as not off;
  - an age counts only against the page's publication date: not against an update date, and never an age the text gives for an earlier time (時年);
  - the person has no published ID number, whole or masked, which the bank could still compare;
  - every day of the birth year is one the bank takes as a date of birth. It concludes nothing on a placeholder (1899-12-31, 1900-01-01) or on a day still to come, so the years 1899 and 1900 and the current year leave nobody out;
  - the birth year comes from a customer whose full date of birth is known; for a customer known by the year only, none is sent.
- **A person with no stated birth year or age is returned**, and so is one whose age has no report date to count from. Missing is not a conflict.
- **The answer says how many persons were left out**, not who, so the Case records that the lookup was narrowed and by how much.
- The platform compares nothing else and scores nothing.

The narrowing (`StatedBirthYears`; `LookupNarrowingSweepTests` compares it with the bank's rule) works at year precision and keeps one range of years a person, so where the stated values lie on both sides of the customer's year the person is returned, though that rule would conclude. The bank's rule gives way to strong support elsewhere; no fact of a page can give it today, since a page's person is compared by name and stated values alone (`DocumentCandidates.Profile`). The narrowing is made when the lookup is answered, on the page as it then stands, and nothing of it is stored. How often the rule is wrong on real labelled pages is not measured yet ([open question](../plan/open-questions.md#external-sources)); a lookup without the birth year stays possible and returns everyone.

**Whom the name finds** is whom the bank would make a candidate: a document's person one of whose names, none masked, is EXACT to one of the customer's in the bank's own name comparison (`PersonKeys`). Not found, since the bank makes none of them a candidate: a masked or anonymised person (王○明, 王姓男子), and a name that agrees by its romanized reading alone.

**A legal person is not covered.** The keys are made of the persons a document names; the firms on a page are the [page judgment](external-sources.md#page-judgment)'s parties and have none. A lookup for a legal person is refused as not supported yet, never answered with nobody found ([open](../plan/open-questions.md#target-architecture)).

**An answer can be incomplete, and says so and why** ([the codes](platform-contract.md#operations)); the bank must not then take a missing person as none. A common name comes in several answers, each with a token for the next; all of them together are the lookup. The answer also says which days' judgments are collected and read, how many of theirs could not be read, and of which kinds and courts: a judgment of another day, kind or court, or one of that number, is not known to be absent.

**What the platform keeps of a lookup** is [nothing](../domain/contexts-and-boundaries.md#what-the-platform-keeps). The parameters travel in the request body, never in the URL, so they stay out of access logs, and [a lookup never becomes a query](../plan/cloud-platform.md#choices) in BigQuery's history. The fact store holds public data only ([the fact store](platform-contract.md#the-fact-store-bigquery)).

- The narrowing by birth year reads the stated values from the page's text again rather than from the stored person, whose one stated age hides the others, and the day it counts from is no later than the bank's own.

### Invariants

1. Customer data leaves the bank only as the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) lists.
2. The cloud stores public data only. Public data can still be personal data (a news page names people, [web text](external-sources.md#sources-whose-text-may-be-used)), so it needs retention and access rules; how long it is kept is [open](../plan/open-questions.md#external-sources).
3. Every fact the cloud returns carries its source and the original text it rests on; a fact the checker cannot tie to the text is marked, not dropped silently and not repaired.
4. A missing reading stays missing from the cloud to the report: no default value stands in for it.

Open items of the target deployment: [open questions](../plan/open-questions.md#target-architecture).

### What the PoC has of it

The one place that maps the target's components to today's code.

| Target | In the PoC today |
|---|---|
| Two systems joined by a service API | two hosts, the bank's `Aml.Api` and the platform's `Aml.Platform` ([platform contract](platform-contract.md)). With `Platform:Url` set the bank host takes a Case's stage readings, digests, received pages and search results from the platform and composes no model and no search provider; unset (the default) it reads them itself. Each host has a container image (`deploy/Dockerfile`; its build context admits `src/` and the licence notices only, so no supplied data can enter an image), and `deploy/compose.yaml` runs the two on one machine. Nothing is deployed to a cloud or a cluster ([infrastructure definitions](#infrastructure-definitions)) |
| Flow A | the collection and the lookup are built on the platform and a Case's [judgment lookup](external-sources.md#the-judgment-lookup-of-a-case) on the bank host, which asks for judgments alone; the two have not run together, and without the source's account, which does not exist yet, nothing is collected |
| Flow B | built: `POST /api/v1/documents`, and a Case naming pages by `documentIds` or carrying its URLs as `pageUrls` ([received URL](external-sources.md#received-url-source-2)), on either host ([where the page lives](external-sources.md#where-the-page-lives)) |
| Flow C | built in both modes, not yet run against the live API; without `Search:Provider`, `SEARCH_NOT_CONFIGURED`. The presentation of results and the search in the report are not built ([grounding search](external-sources.md#grounding-search-source-3)) |
| Fetcher and extractor | built; the language model is reached through an Ollama endpoint, and every model is optional |
| Evidence checker | every field carries its raw value and location, and missing data is a finding; a separate check of quotes against the original text is not built |
| Cloud Storage, BigQuery, Scheduler | built behind the ports, run over a fake of the cloud only ([packages of work](../plan/cloud-platform.md#packages-of-work)); as one process, SQLite (`document`) |
| List check, identity match, decision, report | built, with the list index in the bank host; cases arrive by `POST /api/v1/cases` and `POST /api/v1/batches`, none is scanned for |

### Infrastructure definitions

`deploy/` holds the definitions of the split as code. **None of it has run against a real environment**: CI checks them offline only, no cloud account or cluster is created by this repository, and no key is handled. Who applies them, and when, is the user's decision. How to validate and apply: [`deploy/README.md`](../../deploy/README.md).

| Folder | Defines |
|---|---|
| `deploy/cloud/` (OpenTofu, `asia-east1`) | the platform as the three services of [the platform on GCP](../plan/cloud-platform.md#services), a file a layer (below) |
| `deploy/onprem/` (Kustomize) | the bank host as a StatefulSet of one pod (the next starts only when the old one is gone, since both would write one SQLite file) with its own Kubernetes service account and a mounted token only Google accepts, its Case database on a persistent volume, and an in-memory `/tmp` (uploads buffered there are customer data); its network policy |
| `deploy/observability/alerts.yaml` | Prometheus alerting rules on the metrics the hosts emit |

The cloud side, by layer:

- **Collection and search** (`collection.tf`): the services `search` and `acquisition`, from the one image; the two Cloud Tasks queues between them, one for pages and one for court judgments; the names of the two secrets that hold the judgment source's account, their values added by hand and never in the state; the scheduler's calls `POST /internal/sweep` and `POST /internal/collection`. `acquisition` scales to `acquisition_max_instances` (2 by default) for the pages' queue and one more for the judgments'; a site's delay [holds among them](external-sources.md#among-instances).
- **Extraction and evidence** (`extraction.tf`, `facts.tf`): Gemma behind Ollama's API on one L4 instance with no way to the internet, its weights on a read-only disk made from a snapshot; the bucket of page objects, without versioning or soft delete so a deleted text is gone; the six tables of the [fact store](platform-contract.md#the-fact-store-bigquery); a second bucket for the model files, a folder a version, mounted read-only.
- **The bank's API** (`bank-api.tf`): `evidence-api` behind a regional internal load balancer with the bank's certificate, reached over HA VPN with BGP. The bank learns one route, the load balancer's address. Cloud Interconnect is not defined.
- **Identity** (`identity.tf`): an account for each service, for the Gemma instance, for the tasks, for the schedules and for the bank host, with no key for any. The bank host becomes its account by workload identity federation, which accepts one Kubernetes service account of one cluster, and may invoke `evidence-api` only. No service is public.
- **Governance** (`governance.tf`): customer-managed keys, rotated, for the bucket, the dataset, the instance's disks and the services; the log of every read and write of a page object (BigQuery's own access log is always on); Cloud Monitoring's alerts on the cloud side.

What they do not carry, or what nothing uses yet:

- **Applying it costs money before it is used**, the GPU instance most of all ([what bills](../../deploy/README.md#apply-for-the-person-who-applies-it)).
- **Where a right is wider than its use.** Object rights are limited by name prefix, but listing the bucket cannot be, so each service can list every object's name (a document's id, a site's hash); each needs it, because Cloud Storage otherwise answers `403`, not `404`, for an object that does not exist. The three services leave through one subnet, so the firewall lets `evidence-api` and `search` reach web servers too, though only `acquisition` fetches pages and judgments. Adding a reading's rows and removing a withdrawn judgment's take rights by which `acquisition` could also change or delete any row by a query, though not drop a table: that it does neither is held by the code.
- **The bucket's own deletion of transient pages is a backstop** of the [transient bound](platform-contract.md#transient-bound), which the code keeps: the bucket's rule deletes an object two days after its `Custom-Time`, a transient page's latest request or a `sites/` object's last turn. A kept page has none, so that rule never deletes it.
- **No retention of kept documents.** `kept_document_retention_days` is unset, so nothing expires; set, it covers the document objects and not the BigQuery facts. How long is [open](../plan/open-questions.md#external-sources).
- **The stage classifier and news models are used only once a version is named** (`models_version`, unset by default: the rules and Gemma alone read). The image holds no model files. The [paired evidence](watchlist-and-adverse-information.md#paired-evidence-opt-in) of the news models stays off. With a version named, `evidence-api` and `acquisition` get 8 processors an instance instead of 1: held to two cores of a busy 12-core machine, one article of 667 characters took 37 s against 6 s on all of them (2026-12-27), and the bank gives up a call after 100 s. A reading costs about the same number of processor seconds either way, so the larger size costs mainly while an instance stands idle: the one `evidence-api` instance that always runs is about 79 USD a month at the list price of 2026-12-27, 39 of them for the processors above two. At their most instances the two services ask for 56 processors: compare that with the Cloud Run quota of the project and region before applying. How many readings one instance can take at once is not measured.
- **Cloud Tasks has no customer-managed key** (the provider version has no argument for it); a task holds a page id. The judgment source's two secrets have none either: it would take a fifth key and a right for Secret Manager's agent, for one account's name and password, which Google encrypts by default.
- **Cloud Run ends a stopping instance after 10 s** by default (a longer grace period is a preview feature), so the job worker's 150 s wait (`Batch:ShutdownTimeout`), for which the bank's StatefulSet and the compose file give 180 s, is not available there. Nor has it a setting for a read-only root file system: of the containers' limits elsewhere, the image's unprivileged user is what is kept.

**What each side's network rule enforces.** On-premises, the namespace denies all traffic by default; the bank host may send only to DNS, to the platform's address, to the way to Google's token endpoints and to the telemetry collector inside the cluster, and is reached only from namespaces the bank labels as callers. A network policy limits addresses and ports, nothing more: that customer data leaves only as the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) lists stays the code's rule. What it does not cover:

- **DNS.** Queries go to the cluster resolver, which forwards any name outward, and a name can carry data (a changed `Platform:Url` whose host name encodes a value is resolved even though the connection is then dropped). Closing this needs the cluster network plugin's DNS policy or an egress gateway; not built here. The resolver's labels are per cluster (kube-dns in `kube-system`; OpenShift's in `openshift-dns`, on port 5353) and are to be set.
- **What lies behind the way to Google's token endpoints.** The address the policy allows is the bank's egress proxy or Google's shared private address, and either leads to every Google API or further; the policy allows the first hop only. A standard policy matches addresses, not host names: the two hosts alone (`sts.googleapis.com`, `iamcredentials.googleapis.com`) must be allowlisted at the proxy, or by the plugin's FQDN policy or an egress gateway. The address is a placeholder for the bank's network team.
- **Telemetry.** The bank host exports to the collector over plain OTLP/gRPC inside the cluster, and the spans carry Case ids (`url.path`, `aml.case_id`; [what does not cross](platform-contract.md#what-does-not-cross)): they are readable on that path and by the collector, and where the collector sends them next is its own configuration.
- **A plugin that does not enforce it.** Kubernetes accepts network policies on any cluster, but only a network plugin that enforces them (Calico, Cilium, OVN-Kubernetes, among others) applies them; on another, nothing is limited.

In the cloud, the platform's page fetches leave from one reserved address, so a site, or the bank, can tell them apart. Its firewall is the second line behind the fetcher's own guard (`UrlGuard`): it allows TCP 80 and 443 to the internet and the Gemma server's one address and port to `evidence-api` and `acquisition`, and denies every other private, shared and link-local range, so the routes the VPN brings lead no service into the bank. Google always lets an instance reach its metadata server (`169.254.169.254`, which also answers DNS), whatever the rules say. The Gemma server admits the services' whole subnet, since a Cloud Run tag cannot be matched as a source; that `search` does not reach it is held by the egress rules.

**Alerts.** Seven rules in `deploy/observability/alerts.yaml`; what each fires on, and how the metrics reach them: [deploy/README.md](../../deploy/README.md#alerts). A platform that hangs inside a batch job is counted as unavailable only because `deploy/onprem/bank.yaml` sets `Platform:TimeoutSeconds` below `Batch:Timeout` ([platform settings](pipeline-api-and-batch.md#platform-settings)). No alert probes the platform's health; Cloud Run restarts it when `/health` fails. The cloud's alert on the Gemma instance says only that it is not running: an Ollama that does not answer on a running one shows as readings without an answer. The rules' expressions are not checked by any tool here, and every threshold is a placeholder, to be measured.

## Security and privacy

### Personal data boundary

What may leave the bank, and what never does, has its one home in [contexts and boundaries: personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary). How each exit is built:

| Exit | As built |
|---|---|
| the grounding search (flow C) | per sent query one request to Gemini, whose body holds the query string and the fixed search tool ([the Gemini provider](external-sources.md#the-gemini-provider)), then a `GET` of each cited source's redirect link: it carries no customer field, though Google can tie it to the query it answered. With `Platform:Url` set the platform sends both, and what leaves the bank is one `searchWeb` request a query, `{ query, count }` |
| the lookup (flow A) | `lookupPersons`, for judgments alone, one Case at a time ([what is sent](external-sources.md#the-judgment-lookup-of-a-case)) |
| list data that leaves with a Case | `readText`, one request per analysis (`CaseAnalyzer.NewsReadingRequests`, [platform contract](platform-contract.md#operations)). A Profile no stage is read for is sent as `digestOnly`, although that shows its kind: reading the stage of every item would spend the language model's one budget per analysis on texts the bank does not need, could leave an ADVERSE_MEDIA item without an answer (`STAGE_READER_NO_ANSWER`) and so change a decision |

The grounding search sends a query only on a host with `Search:Provider` set, or with `Platform:Url` set to a platform with it set, and the lookup needs `Platform:Url`, so a host with neither setting sends no customer data out.

No external AI service reads anything for a decision today; that is the state of the PoC, not a ruling. The one hosted model called is Gemini, as the search provider (user, 2026-12-08). A hosted Gemma API may read, since it is given public data ([user, 2026-12-27](../decisions.md#licences)); still to settle are the service and its region, and a pinned model version in the lineage. The optional language model that reads attached news and judges pages runs on an Ollama endpoint the bank runs (`StageModels:LlmUrl`), or with `Platform:Url` set on the platform's side; what a call carries: [models that read for the bank](../domain/contexts-and-boundaries.md#models-that-read-for-the-bank).

### External lookups

The rules of what a query may hold: [queries](../domain/contexts-and-boundaries.md#queries); the [domain allowlist](../domain/screening-and-sources.md#the-domain-allowlist), built as `Search:AllowedHosts` ([filtering](external-sources.md#grounding-search-source-3)), its content open; and [attached URLs](../domain/screening-and-sources.md#attached-urls). Checks made outside the system for [verifications](../domain/screening-and-sources.md#verifications) follow the same rules.

**URL guard** (`Infra/Net/UrlGuard`): a URL the system fetches is untrusted input and must never reach the bank's own network; the rules every request and redirect hop passes are in [fetching](external-sources.md#fetching).

### Controls

- least-privilege service and database identities;
- TLS and approved secret management;
- authentication and policy-based authorization by the bank's Entra ID (not built, [decisions](../decisions.md#application-persistence-and-batch));
- immutable or tamper-evident audit events (not built, [architecture review](../plan/architecture-review.md#observability));
- no full identification number, address, phone, email, DOB or raw Profile Notes in general application logs;
- sensitive evidence returned only by authorized Case API endpoints;
- retention, deletion and access policies aligned with bank compliance requirements.

### Data classification

The JSON Schemas of the stored records mark personal data with `x-sensitivity` ([published schemas](pipeline-api-and-batch.md#published-schemas)). The Case, alert and Profile are returned whole by default, identifier values included ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). A consumer that passes data on, for example to a model, uses the marks to leave fields out, or asks for `view=summary`, which holds no `IDENTIFIER` field and no compared value, only names ([views](pipeline-api-and-batch.md#views)). The Case report leaves the system as a file, so it is the summary by default ([case report](pipeline-api-and-batch.md#case-report)).

`subjectRef`, the caller's opaque reference for the screened subject, appears in summaries, so it must not be a customer, account or identification number.

The input files of every revision (`case_input`) are stored unmasked, so a later re-analysis can run on them, and so is an `ANALYZE_CASE` job's payload until the job succeeds; database access is restricted accordingly. What else is stored, and in which half: [external sources](external-sources.md#what-is-stored-for-how-long).
