# AML Screening PoC Documentation

Start with the [system overview](feature/system-overview.md), then the domain document that holds the rule, then the feature document that says how it is built.

## Writing documents

- **State what is so now**, around responsibilities, data flow, invariants, decisions and evidence, so that the reader builds a model of the system. Update a conclusion; never append a work log. Training and experiment logs stay with their artifacts.
- **One home for each fact**, and every other place, overviews and this index included, links to it: a decision and its reason in `decisions.md` (edit the section of its subject; add one only for a subject none covers); a term, rule or invariant in `domain/`, in the domain's words, moved there from a feature spec, never copied ([Domain Memory adoption](plan/domain-memory.md)); its engineering in the feature spec; status, measurements and open questions in the plan doc.
- **In the same change as the code.**

## Which document answers what

**Domain** (the authority for terms, rules and invariants, cited by the Registry of domain facts)

| Document | Answers |
|---|---|
| [Glossary](domain/glossary.md) | What the domain's terms mean and which values each state takes |
| [Contexts and boundaries](domain/contexts-and-boundaries.md) | Which Contexts the domain is cut into, which side of the bank's boundary each runs on and how they relate, and what customer data may leave the bank |
| [Standards](domain/standards.md) | How the terms and Contexts relate to BIAN and FIBO, and why ours are kept where they differ |
| [Identity rules](domain/identity-rules.md) | When two records are the same person or firm: the hard conflicts, the direct matches, the stage 3 table and the match weight, and which of them may conclude MATCH or NO_MATCH |
| [Screening and sources](domain/screening-and-sources.md) | When a source condition holds for each list type, the combination matrix and result labels, the stage vote, the disposition recommendation, and which sources may enter a Case |
| [Case and explanation](domain/case-and-explanation.md) | What a Case is and which states it takes, what starts an analysis, what the explanation and the evidence score must hold |

**Feature** (how it is built)

| Document | Answers |
|---|---|
| [System overview](feature/system-overview.md) | What the system is for, how a Case flows through it, where each part runs, the infrastructure definitions, and how the personal data boundary is built |
| [Identity adjudication](feature/identity-adjudication.md) | How candidates are retrieved and how the system decides whether a candidate is the same person |
| [Extraction and normalization](feature/extraction-and-normalization.md) | How inputs become fields: text cleaning, names, dates, ages, countries, identifications, addresses, missing values and quality findings |
| [Watchlist and adverse information](feature/watchlist-and-adverse-information.md) | How source conditions, the legal stage and the news digest are read |
| [Scoring rule](feature/scoring-rule.md) | How each pair's evidence is laid out with its points in the explanation (it decides nothing), and the points proposed for it |
| [External sources](feature/external-sources.md) | How court judgments, received URLs and grounding search become source Profiles |
| [Platform contract](feature/platform-contract.md) | What the bank asks the cloud public-data platform and by which key, the shape of a document reading, and the platform's fact store |
| [Pipeline, API and batch](feature/pipeline-api-and-batch.md) | How a Case is analysed, served and batched: REST resources, job table, data contracts, Case versions, persistence |

**Why, where and what is open**

| Document | Answers |
|---|---|
| [Decisions](decisions.md) | Why the system is shaped this way: the decisions in force, one section per subject |
| [Code map](code-map.md) | Where each task's code starts, and the spec that holds its rule |
| [PoC delivery plan](plan/poc-delivery-plan.md) | What is built, how it is validated and measured, the Golden Cases, the implementation baseline and operations |
| [Open questions](plan/open-questions.md) | Which decisions wait on the bank or the user |
| [Screening funnel](plan/funnel-experiments.md) | What the experiments on wide screening and accumulated evidence established |
| [Model training](plan/model-training.md) | How the news models and the stage readers are trained and measured, and the open work on them |
| [Architecture review](plan/architecture-review.md) | The requirements that shape the architecture, its gaps, and what identity, observability and cost allocation still need (proposals, not built) |
| [The platform on GCP](plan/cloud-platform.md) | How the public-data platform runs as three Cloud Run services: roles, state, settings, what was rehearsed, and what is open |
| [API plan](plan/api-plan.md) | How both APIs are to change before launch: callers, on-premises and cloud, non-functional requirements, and the slices it is built in |
| [Domain Memory adoption](plan/domain-memory.md) | Which sources the Registry of domain facts may cite, and what of it is built and open |
