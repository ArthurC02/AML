# Plans

How the PoC is built, validated and accepted.

| Document | Covers |
|---|---|
| [PoC delivery plan](poc-delivery-plan.md) | what is built and not, what waits for a decision, validation dimensions, metrics, the measured figures (Golden Cases, real material, synthetic sets), requirement scorecard, Gates A–D, Phase 1 release controls |
| [Target architecture](target-architecture.md) | the deployment the system is headed for: the KYC system inside the bank, a public-data platform in the cloud (GCP Taiwan), the three data flows between them, what never leaves the bank, and what the PoC has of it |
| [Golden cases](golden-cases.md) | Golden Case walkthroughs, regression rules, validation backlog, augmented cases |
| [Implementation baseline](implementation-baseline.md) | solution structure, implementation notes, third-party data, build settings, packages, technology summary |
| [Open questions](open-questions.md) | pending bank decisions and answered questions |
| [Operations runbook](operations-runbook.md) | Gate D draft: operations, audit, disaster recovery |
| [Model training: start here](model-training.md) | entry point for training or measuring the models: what a model result can change, how a change is judged, data and its handling, where jobs run, licences, current state, tried and not adopted |
| [Model training work items](model-training-work-items.md) | the goals in force for the models with their measured gap, and the work items that close it: done-when, dependencies, size, owner decisions |
| [News model training](news-model-training.md) | model/data/runtime boundaries, acceptance gates, error diagnosis, verified candidate choice and artifact map |
| [Stage model training](stage-model-training.md) | how the stage classifier and the language model are built and measured, the criterion (unanimous precision and coverage), tools, Colab, decisions in force with evidence |
