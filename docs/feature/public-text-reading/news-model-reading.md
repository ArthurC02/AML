# News model reading

Decided here: what the two news models and the language model's article facts read from a news text, and how their answers are corrected.
Code: `Core/PublicTextReading/NewsModels/NewsModelReading`, `Infra/PublicTextReading/Onnx/NewsModels/OnnxNewsModel`; article facts: `Core/PublicTextReading/Digest/ArticleFacts`.
Beside it: which models are kept, and what each rule gained, is [news models](../../models/news-models.md#reader-rules); the digest that carries the readout is [news digest](news-digest.md).

## What it is for

- With `NewsModels:Directory` set on the host that reads the digest (the platform's with `Platform:Url`), a digest carries `model`: people, organisations and their events, beside the rules' and never mixed with them. Without the setting it is absent. The repository ships no news models.
- It feeds no decision, with one exception: on a received page a person only the models found (`MODEL_READ`) becomes a name-only candidate with an identity decision like any page person ([received URL](received-url.md#persons-matched-against-the-customer)).
- In the report it may suggest whose a rule-read event is ([below](#whose-event)).
- With and without the models the same Case is equal in every stored value except the readout and `newsModelVersion` (`NewsModelCaseTests`).
- `newsModelVersion` in the lineage names both model files by hash and every input option in force, so identical weights with other features have another version. It is null when no article of an alert was read by them.

## The model directory

- It holds `ner/` and `ev/`, each with `model.onnx`, `config.json` and `vocab.txt`, both fine-tuned `bert-base-chinese`. The tokenizer and the windows reproduce the training ones.
- `aml_ner_ascii_lower` in the NER config is only for a checkpoint trained with that feature.
- `aml_ner_document_roles` (with `document-roles.onnx`) corrects each mention's role by the roles its form has in the whole document. The labels must be in tag order, or the load stops.
- The event model reads one form and one sentence. A checkpoint that asks for more (`aml_event_document_context`, `aml_event_caption_version`) is refused at start, since read by its sentences alone it would answer wrongly.

## From spans to entities

`Asking/TaggedEntities` corrects the tagger's known errors. **The steps run in a fixed order, each reading what those before it left, so reordering them changes who is joined.**

- Quote marks, brackets and a role word before the name are stripped while two characters or more remain. A one-character span and an organisation ending in 戶 (帳戶) are dropped.
- A well-formed name is two to four ideographs opening with a common surname. One that holds exactly one other well-formed name of three or more characters is its form (王大明等). A two-character name inside a three-character one stays apart (王明, 王明華), unless the third character is one that follows a name (王明涉, 王明犯).
- Any other personal span is the form of the one person it is related to (大明 → 王大明), is dropped when related to two, and stays itself when related to none. A shorter span inside exactly one longer name of another shape is its form (莫伊 → 阿莫伊斯達).
- A masked name is one name however its mask is written.
- An anonymised form or a bare surname (王男, 王姓) is the person of that surname and the same role only when the tagger found exactly one. Two anonymised forms are never joined to each other.
- A bare role word taken for a name (被告) is the one person of that party, else dropped. A short organisation name inside exactly one longer one is its abbreviation.
- The role is the majority over all mentions; party `OTHER` becomes null.
- **The Profile person.** When no entity has a Profile name as a form but exactly one person has a form that holds, or is held by, a Profile name written in the text, that person is the Profile person. A two-character name inside a three-character one is another person. A Profile name the tagger missed altogether stays unread.

## Which sentences are asked

`EventQuestions` puts one question a form and sentence, each distinct one once:

- **Named:** a sentence holding a form of the entity, unless it names them only to say whose relative another is (林美玲的丈夫王大明遭起訴 is not asked for 林美玲).
- **Carried:** the sentence after one naming a person, when it names no person and the person named last is a suspect, since a judgment goes on about the defendant without the name. In a court's press release it is asked for every suspect the sentence before names; a list running over a line break without punctuation keeps gathering names.
  - Cost: the sentence after a list goes to everyone listed even when it is about one.
- **Whole case:** a sentence that names no suspect, or names one for a group (王○○等5人), is asked for every suspect it does not name. Three limits:
  - in a judgment only for the defendants listed before 主文, in a court's press release only for those it writes as 被告 and the name (not 同案被告 or 另案被告);
  - in any other text only for a suspect who already has an event from a sentence about them; without that limit the measured result was worse;
  - with more than five suspects asked this way only investigation and referral count: an unnamed arrest in a large case is about some of them, and the text does not say which.
- **Case-only:** a sentence naming another suspect without group wording is asked for the others too, under the first two limits, giving only investigation and referral.
- **Never asked:** a judgment's closing formula (…判決如主文), which cites statutes and which the model reads as steps. Cost: any sentence ending so is dropped.

A text is asked at most `EventQuestions.MaxClassifications` questions: named and carried ones in text order, whole-case, case-only, then table rows. The order is part of the rule: past the limit the last are not asked, so case-only questions come after the whole-case ones, and the paired check below has only what is left.

## From answers to events

- A label's probability is that at least one of the entity's sentences says it (noisy-or). It is listed at 0.40 or more, with the sentence most likely to say it; the same bar makes a suspect "have an event" for the whole-case limit. The bar is measured and flat around its value: do not tune it.
- An organisation gets only the steps one can undergo (`OrganisationSteps`): never arrest, questioning, detention or bail.
- Limits set by a question's shape are applied while answers are aggregated, so an excluded answer adds nothing to a probability.
- **The ruling below.** In a court's press release a sentence with 前經 and a court within a few characters gives no prior record: it restates the ruling below. Cost: a real earlier case written so is left out.
- A table row's answer replaces a listed label only when it is stronger. A row whose name is only a form merged into another name is not asked.

**Checks after the model**, in this order. A check that removes an answer needs every one of its conditions, and each works only on a question that fits the model's input whole.

1. *Paired check* (`EventOwnership`, every text): a suspect's missing investigation, referral, indictment, questioning, arrest, detention or bail is supplied from a sentence that does not name them, when the model does not say it of the naming sentence alone but does of the two sentences joined in either order. Its own negated or requested answer, another suspect's name there, or a word of another case blocks it. Its limits: a rival is only a tagged suspect, the confirmation asks the same model, and a type without a negated or requested label has no contrary guard.
2. On prose only, neither a court's release nor a text with defendant rows:
   - `AttributionChecks` removes a prior record that rests only on this case's own custody and an indictment that rests only on a carried citation of the suspected offence, both in judgments only, and an investigation that rests only on a 另案偵辦 naming another suspect;
   - `SeparateBail` (no judgment) removes the bail of a suspect named as detained while the rest are granted cash bail;
   - `CountedDetention` adds a detention when a list of all suspects with their count is followed by a sentence affirming it of a named subset with the same count, and the model's own answer for the suspect reaches 0.40.
3. *An appeal filed and dismissed* is one event, the dismissal: the filing is dropped when the dismissal is at least 0.95 and no less likely than it; in a court's press release at 0.95 however sure the filing.
4. *A judgment's order* (`CourtOrderSteps`): a defendant the order sentences or acquits keeps a fine or a confiscation from the model only when the order states it for them, since the reasons discuss the co-defendants' and the law in general. A sentence of the order naming no defendant goes on about those of the sentence before. An order that decides nobody (上訴駁回) leaves all to the model.

- Known limit: a quote can omit the context that names the person.
- Event questions run one at a time: on a CPU that is faster than padded batches.
- Long texts with many suspects can come close to `Batch:Timeout`.

## Whose event

The rules find most events of an article but seldom say whose they are; the model finds the person more often, and is sometimes wrong. So the report keeps such an event to be checked and adds whom the model suggests: 「對象待核，請看原文：起訴（洗錢；新聞模型認為可能是張文華）」 (user). `OwnerSuggestions` does this when a report is written, and only there: the stored digest, its `summary` and every decision keep the rules' reading.

- Suggested is the Profile person, for an event `UNRESOLVED` by the rules, when the model lists **the same type and the same certainty** for that person and its quote is the event's sentence: one of the two quotes holds the other.
- A suggestion is never told as the person's: the lines on the person, the offences and the dates read as they do without the model. It stands first in the gist (P12), beside the up to three other events to be checked and not counted among them, and with a sum to be checked (P13).
- No suggestion when the rules give the person the same step themselves, when the sentence speaks of another case (`EventWords.OtherCaseWords`), when the model takes the Profile person for anything but a suspect or the rules give that person another role, or when the sentence names another party: another person, found by either reader, officials apart, or a firm named after the Profile person (王大明公司遭搜索，王大明被判罰金: the search stays to be checked, without a suggestion).
- Telling a suggested conviction or fine as the person's where its own sentence says so in a closed form recovered none of the five missed on development, so it is not done.
- It can still be wrong: the person meant may be named in the sentence before, or found by neither reader.
- Left out, because measured too often wrong: a model event in another state than the rules', and one the rules do not read at all. The second is told only where the rules read no event in the article, as the model's addition.
- No model, no answer or no name of the Profile person in the text: no suggestion. Unsetting `NewsModels:Directory` turns it off with the other news models.

**Firms named after people.** In 20 invented Cases no conviction and no search of such a firm is given to the person or suggested as theirs, and all five supported convictions stay. The guard covers the whole sentence, so it can withhold a useful suggestion for another step.

**Joint sentences and fines.** In 13 pseudonymised regression excerpts the rules recover one shared conviction and one personal fine, finding all eight convictions and five fines without a false link. Passages to check fall from five to three.

**Coverage and review work.** Count a stated conviction or criminal fine once per named Profile and type, against the latest outcome in each excerpt. Score model answers and stored events separately. Suggestions and surname matches do not count. A passage is counted once per Profile reading. Two independent Codex readings were locked before scoring each batch. Disputed or uncertain pairs stay out of the scores.

| Selected excerpts | Scorable pairs | Supported | Model correct / false | Stored correct / false | Passages to check |
|---|---:|---:|---:|---:|---:|
| Development, 24 excerpts from 13 domains, 39 Profiles | 66 of 78 | 49 | 49 / 1 | 44 / 2 | 22 |
| Separate check, 18 excerpts from 14 domains, 38 Profiles | 74 of 76 | 47 | 45 / 3 | 28 / 2 | 31 |

Separating defendants and recognising a name before an offence gained three links on development, keeping all 41 earlier ones. Two readings of **one** article account for the fall from 24 passages to 22, short of the target of 20. Of five missed convictions, two involve party labels before an officer, one a surname match, one a spouse and one a counted pair. Replacing the party label with a company name resolves both in a diagnostic only: the label comes from making the excerpts anonymous, so no rule is made for it. The two historical links counted as false carry the subsequent acquittal in the summary, P12 and P13.

On the separate check (nine excerpts in each script) neither coverage nor workload improved. Of 19 missed links the rules left 15 open (nine fines, six convictions), missed three steps and named only another person for one. Both false links come from one retrial whose acquittal P13 omitted in that run. An acquittal whose person is open is now told in P13; the retrial has not been scored again. A suspended sentence shared at the end of a list may appear for the last defendant only. These are limits for human review. No generalisation gain, prevalence estimate or saving in reviewer time has been established.

**Checking an alternative reader.** In an isolated Case run, change only the digest readings from `INewsStageReadings` before `CaseNews.Digests` calls `Cite`. Keep the stage reading and compare the resulting decisions. `Cite` derives the summary and the row references for review from the ordered events. Preserve the spelling of the actor on a conviction and its reversal. Compare the stored events, P12 and P13 separately. A suggestion leaves an event unresolved. P13 lists an unresolved event only when it carries an amount or is an acquittal.

A unique model quote can still describe another person or a firm. Compare the original passages as well as the scores. A trailing full stop alone can make two copies of one passage look different. Adding an event alongside the unresolved copy can raise coverage without removing any review work.

**Custody history for a named Profile.** On two fixed excerpt sets, the last linked step agreed with the reference in 4/15 and 4/11 cases (previously 3/15 and 0/11), counting a ruling explicitly marked as set aside in both the digest and report. Neither set reached its coverage target. All 12 safety controls held. A rule that carried a person from a request to its answer in a later sentence fired on none of 90 real excerpt and Profile pairs, so it was taken out.

**Open coverage gap for shared rulings.** The safety checks passed on constructed Cases for a denial by an authority and a list of people named by surname and title. News coverage did not improve. On two separately marked batches the stored states for a named person matched exactly on 8/16 and 9/14 expected procedures, with 12 and 13 passages left for review. These counts compare sets of recorded states. They cannot establish whether the latest ruling is effective or whether release occurred. Track coverage separately from the safety checks, especially when a reason separates a list from its ruling.

## Article facts

With `StageModels:LlmUrl` set the language model is also asked, once an article, for the pieces that tell how the deed was done, where and when. It is not right often enough to answer these, so it only points at sentences. They stand in the digest as `articleFacts` and in the report below the rules' own answer (P14 to P16), and decide nothing.

- The question (`LlmArticleFactReader`, `article-facts-prompt.txt`) holds the article's text and nothing else, not even a Profile name, so Profiles with the same text share one answer. A long article is cut by `ArticlePassages`: its first sentence, then the sentences of the events and persons with their neighbours, then the rest.
- **What is kept is decided by `ArticleFacts`, not by the model**: the first sentence of the article in which a piece stands literally, spacing and script aside. The piece itself is not kept. A place that stands only within or right before an agency's name (臺中 in 臺中地檢署) is dropped. What is dropped is counted by reason (`ARTICLE_FACT_DROPPED`).
- **Nobody is named as the owner**, and the model is not asked whose a deed is. The report shows the sentences as ones to be judged by the reviewer, without the piece or a converted date. In P14 a sentence the rules already quoted is not told again.
- **Not read is not nothing found.** `articleFacts` is absent when the model was not asked, was late or answered unreadably, and has an empty `facts` when nothing could be kept. The report adds nothing in either case: the model misses too much for its silence to tell anything.
- `ArticleFacts.Checks` is part of the version and is raised when the answer's form or the checks change what is kept.
- The articles are asked after the stage models, within what those left of the one budget, so a stage never waits for a fact. An article the budget no longer reaches, or one [still refused](stage-readers.md#time) when its call's time is out, is not read. A missing answer is logged as a stage reader's, under `article-facts`, and is no reason for a job to try again.
- Known limit: a sentence can tell of another deed, or of the arrest or a report instead of the deed.
- Firms are not asked for: measured, the model was mostly wrong there.
