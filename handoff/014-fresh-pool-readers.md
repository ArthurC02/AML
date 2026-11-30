# 014 The three stage readers on a pool of unlabelled documents

## Goal

The validation fixed in [handoff 004](004-stage-second-look.md#validation-of-classifier_llm-on-fresh-documents) needs,
for every person of a pool of fresh documents, the stage each of the three readers gives. The pool has no labels: the
persons are the ones the news models read. This handoff delivers that table. Its one language-model job is also the
live L4 run that [handoff 002](002-colab-start-retry.md) still waits for.

## Owner and status

Owner: Codex. Requester: Claude. Status: `blocked` (input text to freeze).

## Scope

May change: `tools/` (only what is needed to build a set from unlabelled documents and to run the readers on a set
without reference stages), the READMEs of the tools changed, their selfchecks.

May not change: `src/`, `tests/`, the stage prompt, the classifier or the news models, any existing set, label or
measurement file, the pool's manifest and texts. Nothing of the pool enters the repo: no text, name, document id or
file name; counts, timings and hashes only, in this file, in commits and on the terminal.

## Rules

1. **Pool.** `AML_TRAIN/measurements/fresh1/manifest.jsonl`, SHA-256 `c75cf63748fef6ee8ee2bbd00fccdfd960b0e240a2635b25d76ff8e9a53225db`: one line a document (`id`, `kind`,
   `path` of its `.main.txt`, `chars`, `sha256` of that file). 544 documents: 362 court releases, 177 press releases and 5 judgments, 866,355 characters. Stop if the manifest's hash or any text's hash
   differs. For a document that has a `.para.txt` beside its `.main.txt` (a PDF), read the text the way the court sets
   do.
2. **Persons.** Per document, the persons of `PageReadings.Read` (`src/Aml.Core/Pages/PageReading.cs`,
   [external sources](../docs/feature/external-sources.md#received-url-source-2)) whose party is suspect, read with
   the retained news models (`AML_NEWS_MODELS`) loaded as the API loads them (`NewsModels:Directory` and nothing else
   set) and no stage reader. Persons the rules read and persons the models read both count; the reading itself holds no
   organisation. A person's `id` is its position among the document's suspects, from 1; its `forms` are the name and
   every other written form the reading gives for it. A document with no such person stays out of the set; its id goes
   into the list of rule 6.
3. **Set.** `AML_TRAIN/measurements/fresh1/fresh1.jsonl`, one line a document in the form an inference job's data line
   has (`doc`, `text`, `persons` with `id` and `forms`), and no reference stage anywhere: a reference that is absent
   stays absent, it is not filled with a stage.
4. **Readers.** The readers as they are at `4742750`, nothing retrained or reworded.
   - Rules and classifier: through `SourceConditions.Determine` as `tools/Aml.StageEval` runs them on a measured set.
   - Language model: one inference job, the deployed tag `gemma4:12b-it-q4_K_M`, the repo's stage prompt, one person a
     call, on a Colab L4, started with `tools/colab/run_job.sh` as it is at `4742750` (with handoff 002's start retry).
   - A call without a usable answer stays a missing answer: no retry beyond what the job does today, no stage put in
     its place.
5. **Colab.** The requester asked the user about this job on 2026-11-30 and was told to go ahead; this file is not
   that permission, and the owner's own standing Colab rules decide: every call under a timeout; the user told before
   the start and after the end; the session closed and `colab sessions` checked; the balance reported. Expected size,
   an estimate only: about 2,500 persons (the pool's documents at the development sets' 4.5 to 5 suspects a document),
   so about 2,500 calls, 3 to 3.5 hours at the 735 to 867 calls an hour of the last two L4 jobs, 7 to 8 compute units;
   12 if the texts read slowly.
6. **Result outside the repo**, in `AML_TRAIN/measurements/fresh1/`: the set of rule 3; the language model's answer
   file as downloaded; and `readers.tsv`, one line a person: `doc`, person `id`, the stage of `rules`, of `classifier`
   and of `llm` as the vote receives them (a missing answer written `MISSING`), tab-separated, header line first; and
   `no_person.txt`, the ids of the documents left out by rule 2, one a line.
7. **Not done here:** no vote statistics are read for choices, no second look, no labelling, nothing opened or changed
   in the label folders.

## Tests

Selfcheck cases for whatever tool code is added, on invented text (house example names only):

| Case | Expected |
|---|---|
| a document whose models read two suspects and one organisation | one set line, two persons, forms kept |
| a document with no suspect | no set line; its id in `no_person.txt` |
| a set without reference stages through the readers | three stages a person, no error, no reference written |
| a language-model answer missing for one person | that person's `llm` is `MISSING`; the others unchanged |
| a text whose hash differs from the manifest's | stops with exit 1 before any reader runs |

## Acceptance

The requester checks, with the files of rule 6:

1. The manifest's hash is the one above; every manifest document is either in the set (its text's hash equal) or in
   `no_person.txt`, never both; the two counts add up to the manifest's.
2. `readers.tsv` has one line for every person of the set and no other; each of the three columns holds a stage name
   or `MISSING`.
3. The requester reruns rules and classifier on the whole set with the changed `tools/Aml.StageEval` (the Result gives
   the command) and gets the same two columns; and reads the `llm` column again from the answer file for every person.
4. The Result states: documents and persons by kind; documents without a person; missing language-model answers;
   calls, wall time, calls an hour, compute units used and the balance; the news-model settings; the hashes of the
   stage prompt, the classifier and the two news models.
5. Handoff 002's live check on this job: after it, `colab sessions` lists no session of the job and `docker top colab`
   shows no `colab exec` left. Start retries the runner made are counted in the Result.
6. `python -I -X utf8` selfchecks of the tools changed print their OK lines; `harness/verify.ps1 -Head` prints
   VERIFIED.

## Questions

The manifest and all 544 main-text hashes match. For 187 documents the paragraph sidecar exists and its decoded text differs from the main text, even after BOM and newline handling. Rule 1 calls for the court-set reading on those documents, while acceptance 1 checks the set text against the manifest, which hashes only the main text. Which text should define the frozen pool? If the paragraph version is intended, please specify how to verify it and whether the pool exclusions in handoff 004 were checked on that version. No inference job has started.
