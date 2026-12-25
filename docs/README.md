# AML Screening PoC Documentation

| Document | Answers |
|---|---|
| [System overview](feature/system-overview.md) | What the system is for, how a Case flows through it, where each part runs and the infrastructure definitions for it, and how the personal data boundary is built |
| [Glossary](domain/glossary.md) | What the domain's terms mean and which values each state takes (the first of the domain documents the Registry of domain facts cites) |
| [Identity rules](domain/identity-rules.md) | When two records are the same person or firm: the hard conflicts, the direct matches, the stage 3 table and the match weight, and which of them may conclude MATCH or NO_MATCH (a domain document the Registry cites) |
| [Screening and sources](domain/screening-and-sources.md) | When a source condition holds for each list type, the combination matrix and result labels, the stage vote, the disposition recommendation, and which sources may enter a Case (a domain document the Registry cites) |
| [Case and explanation](domain/case-and-explanation.md) | What a Case is and which states it takes, what starts an analysis, what the explanation and the evidence score must hold, and that the system identifies while humans dispose (a domain document the Registry cites) |
| [Contexts and boundaries](domain/contexts-and-boundaries.md) | Which Contexts the domain is cut into, which side of the bank's boundary each runs on and how they relate, and what customer data may leave the bank (a domain document the Registry cites) |
| [Code map](code-map.md) | Where each thing lives in the code, by project and by task: a folder's entry type, the port it serves, the spec that holds its rule |
| [Decisions](decisions.md) | Why the system is shaped this way: the decisions in force, one section per subject |
| [Identity adjudication](feature/identity-adjudication.md) | How candidates are retrieved and how the system decides whether a candidate is the same person |
| [Extraction and normalization](feature/extraction-and-normalization.md) | How inputs become fields: [text cleaning](feature/extraction-and-normalization.md#text-cleaning) (width, Unicode forms, white space, mask and sentence-end sets), names, dates, ages, countries, documents, addresses, missing values and quality findings |
| [Watchlist and adverse information](feature/watchlist-and-adverse-information.md) | Whether a source condition holds per list type (Sanction, PEP/RCA, official lists, adverse news, legal stage) and what the advisory disposition is |
| [Scoring rule](feature/scoring-rule.md) | The evidence score: how each pair's evidence is laid out with its points in the explanation (it decides nothing), and the points proposed for it |
| [External sources](feature/external-sources.md) | How web pages, PDFs, received URLs (with their [page judgment](feature/external-sources.md#page-judgment)), grounding search and judgments become source Profiles |
| [Platform contract](feature/platform-contract.md) | What the bank asks the cloud public-data platform and by which key, the shape of a document reading, and the platform's fact store |
| [Pipeline, API and batch](feature/pipeline-api-and-batch.md) | How a Case is analysed, served and batched: REST resources, job table, data contracts, Case versions, persistence |
| [PoC delivery plan](plan/poc-delivery-plan.md) | What is built, how it is validated and measured, the Golden Cases, the implementation baseline and operations |
| [Screening funnel](plan/funnel-experiments.md) | The funnel under experiment (wide screening, then accumulated evidence concludes): its layers and gates, the scoring formulas compared, what the measurements established, what is open |
| [Model training](plan/model-training.md) | How the news models and the stage readers are trained and measured, and the open work on them |
| [Architecture review](plan/architecture-review.md) | The system as built against C4, the context map, how plain Core is, the requirements that shape it, and what identity, observability and cost allocation still need (proposals, not built) |
| [The platform on GCP](plan/cloud-platform.md) | How the public-data platform becomes three Cloud Run services with their state in Cloud Storage and BigQuery: roles, state, settings, the packages of work and their state |
| [Open questions](plan/open-questions.md) | Which decisions wait on the bank, and which questions are answered |
| [Domain Memory adoption](plan/domain-memory.md) | Which sources the Registry of domain facts may cite, the dedicated domain documents planned, the order of extraction, and what is built and open |
