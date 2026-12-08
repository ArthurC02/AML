# AML Screening PoC Documentation

| Document | Answers |
|---|---|
| [System overview](feature/system-overview.md) | What the system is for, how a Case flows through it, where each part runs and the infrastructure definitions for it, what personal data may leave, and what the terms mean |
| [Decisions](decisions.md) | Why the system is shaped this way: the decisions in force, one section per subject |
| [Identity adjudication](feature/identity-adjudication.md) | How candidates are retrieved and how the system decides whether a candidate is the same person |
| [Extraction and normalization](feature/extraction-and-normalization.md) | How inputs become fields: [text cleaning](feature/extraction-and-normalization.md#text-cleaning) (width, Unicode forms, white space, mask and sentence-end sets), names, dates, ages, countries, documents, addresses, missing values and quality findings |
| [Watchlist and adverse information](feature/watchlist-and-adverse-information.md) | Whether a source condition holds per list type (Sanction, PEP/RCA, official lists, adverse news, legal stage) and what the advisory disposition is |
| [Scoring rule](feature/scoring-rule.md) | The evidence score: how each pair's evidence is laid out with its points in the explanation (it decides nothing), and the points proposed for it |
| [External sources](feature/external-sources.md) | How web pages, PDFs, received URLs (with their [page judgment](feature/external-sources.md#page-judgment)), grounding search and judgments become source Profiles |
| [Platform contract](feature/platform-contract.md) | What the bank asks the cloud public-data platform and by which key, the shape of a document reading, and the platform's fact store (`readText` built, the rest designed) |
| [Pipeline, API and batch](feature/pipeline-api-and-batch.md) | How a Case is analysed, served and batched: REST resources, job table, data contracts, Case versions, persistence |
| [PoC delivery plan](plan/poc-delivery-plan.md) | What is built, how it is validated and measured, the Golden Cases, the implementation baseline and operations |
| [Screening funnel](plan/funnel-experiments.md) | The funnel under experiment (wide screening, then accumulated evidence concludes): its layers and gates, the scoring formulas compared, what the measurements established, what is open |
| [Model training](plan/model-training.md) | How the news models and the stage readers are trained and measured, and the open work on them |
| [Open questions](plan/open-questions.md) | Which decisions wait on the bank, and which questions are answered |
