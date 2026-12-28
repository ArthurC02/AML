# 600: the facts of an article, read by the language model, quoted from the article

**Owner:** Claude (writer). **Status:** built on `claude/article-facts` and changed after the measurement ([601](601-article-facts-measured.md)), waiting for review. The user, 2026-12-27: yes to Gemma for P13 to P15, code first, no paid call.

P13 (persons, firms), P14 (how it was done), P15 (place and background) and P16 (when it happened) are read by no rule. Their wording is too free for one, and the news models were trained for names, roles and procedure events only: firms they can name; method, place and the date of the deed they cannot.

How it works now: [article facts](../docs/feature/watchlist-and-adverse-information.md#article-facts). This page keeps what was asked, what was measured and what was chosen.

## Changed after 601

By the rule written before the measurement, no kind is right often enough to be an answer.

- **The firm is out** (0.35): the question, the code and its place in P13, which says again what the rules and the news model read.
- **Method, place and date are pointers** (0.66, 0.57, 0.735): only the article's sentence is stored and shown, below the rules' answer, for the reviewer to read. The piece, the converted date and the drop `DATE_NOT_READ` are gone, and so is the line that the model read the article and found nothing.
- **The version** names the checks too (`facts-2`), since they change what is stored.

What follows below is of the first build where it speaks of firms, pieces or dates.

## What was asked

1. **Passages** chosen first, in the text's order and within a budget; a short article goes whole.
2. **One question an article** to the model of `StageModels:LlmUrl`, with a JSON schema.
3. **Nothing that is not in the text.** What fails is dropped, and counted.
4. **Only public text and Profile names** go to the model, never a customer field.
5. **It explains only.** Without a model, an answer or a readable one the reading is missing: the rules' answers stand and the Case goes on.

It is read where the news models' digest is read, travels with the digest, is stored in the revision and is shown in P13 to P16, marked as read by the model. A fact the rules read stays; the model adds.

## The trial

Run by the coordinating session on 12 invented articles, `gemma-4-26b-a4b-it`, temperature 0. The first form asked for the kind, the value, whose it is and the sentence; the second for four lists of literal pieces.

| Form | Expected facts kept, of 34 | Tokens out, 12 articles | Time |
|---|---|---|---|
| value, owner and quote | 14 | 2,026 | one answer never ended (70 s) |
| **four lists (built)** | 32, and 2 not expected | 766 | 1 to 3 s an article, one 7 s |

Tokens in: 307 to 349 an article of about 50 to 100 characters. So the model picks the pieces only, and Core finds the sentence. No owner is asked or told. The article that carries an instruction gave nothing invented.

`ArticleFactsTrialTests` holds the answers but the firms and shows what the product's check does with them: 臺中 (from 臺中地檢署) goes, and so does a piece of model nonsense; every other piece finds its sentence.

## Choices

- **One call an article.** The question names no Profile, so Profiles that share a text share its answer. Nothing but the article is sent.
- **After the stage models, in what is left of their budget**, so no stage answer can be lost to a fact, and no new setting is needed. A Case with much news may leave its last articles unread.
- **The first sentence that holds the piece is its quote.** A place's is the first where it is not part of, or right before, an agency's name.
- **On the platform every pinned page is asked too**, alert or not, since the platform must not learn which has an alert; list news comes first. Every re-analysis asks again.

## Left out

- **Background** (P15) is read by nobody: the measured form has no list for it.
- **The prompt without the firm** is not measured; 601 measured the one with it.

## Checked

`harness/test.ps1 -Module PublicTextReading,Cases,Host`: 5,114 run, 0 failed, 25 skipped; `-Module Build`: 352 run, 0 failed. No live model call was made with the built code: the product's prompt, schema and check have met the trial's answers, not a server.

## To deploy

In any order: a bank host that does not know the part ignores it.
