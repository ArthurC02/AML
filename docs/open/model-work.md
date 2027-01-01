# Open work on models and labels

What waits, on whom, and when it is done. The ids are used by `handoff/` and `tools/`. How a model is trained and judged: [training](../models/training.md), [stage models](../models/stage-models.md), [news models](../models/news-models.md).

## The user, the bank or the data's owner decides

- **WI-04, the rule 45 sweep of the training labels.** The sweep covered the measured sets only. 211 training batches wait; the 60 stage-held and eight reserved court sources are excluded. Five one-pass additions, one duplicate training pair and one dev evidence-span edit are open. Handoff 283 is blocked on it. The user.
- **WI-05, real labelled Cases** with the bank's decision and reason per candidate row: the only truth for whether a reading changed a decision rightly. Done when the set has a `MANIFEST.json` role in the data bundle and a measurement prints decided rate, wrong conclusions and counts per model-read fact. WI-13, WI-14 and WI-16 wait on it. The bank supplies them.
- **WI-18, a stage set labelled independently of the classifier:** two blind passes, merged. Only then may a language-model fine-tune be tried again. The 40 targets that exist (`AML_DATA/labels/wi18-independent-stage`) were chosen on purpose, for training only: they cannot estimate precision. The user.
- **WI-22, the register of data copies:** every bundle copy encrypted and in `tools/data/COPIES.md`; after a document is removed, the models that learned it are retrained. The data's owner.
- Whether events of an earlier matter belong among the current labels: 94 keys in 34 documents await a source review. The labels' owner and the user.
- The queue of 86 court texts was chosen by a model session that had read them: not blind, approved for no use. The user.

## Engineering, waiting on something

- **WI-07, wrong ownership in news events.** Training is paused; no measurement justifies a run. A proposal needs new independent case families ([limits](../models/news-models.md)), a failure form that makes at least 10 % of a split's misses, and an adoption rule written before the run.
  - A design for sampling, not approved: a prevalence sample by date without a cue is the only one that gives a population figure; a challenge sample chosen by cue is never pooled with it. Count case families, not rows; freeze one validation set, split by case, before reading. Provisional stops: 30 adjudicated families a step type, or fewer than 5 in 200 screened documents; no expansion while blind agreement on scope is under 0.8.
- **The digest keeps 100 events** (`MaxEvents`): on the development sets eight labelled events of Profile persons fall behind it in long articles. Raising it lengthens the stored digest; not ruled on.
- **A firm named after the person takes the person's place.** 王大明公司被判罰金 and 王大明公司負責人被判處有期徒刑 give 王大明 the step, because the subject form (`OwnerForms.Subject`) does not read what follows the name. A conviction whose name stands after the verb is closed already (`OwnerForms.Sentenced`).
- **WI-09, court material:** one record per defendant before reading, and the evaluator reads the court releases, PDFs included, as `WebPages.FetchAsync` does. Done when recall rises with neither development set falling.
- **WI-11, the final held-back news measurement:** once, after every development gate passes and pair, thresholds and rules are frozen.
- **WI-13, a model-read role in the advisory age hint** in place of `ImplausibleAgeWords`; it may conclude only on an error rate measured on real Cases.
- **WI-14, event dates in the vendor Profile's notes:** `NotesEvents` and `NotesEventWords` against the bank's decisions, and a model-read subject and role in their place.
- **WI-16, several news items with different stages:** whether a combining rule (latest dated item, most advanced stage) beats UNKNOWN.
- The parity of `chat/completions` and Ollama's `/api/chat` for the stage reader is unmeasured.
