# 604: how well Gemini 3.5 Flash-Lite reads real news

**Goal.** The model chosen on 2026-12-28 ([decisions](../docs/decisions.md#licences)) was measured on 13 invented items and for the legal stage only. This gives its figures on natural news for its three tasks: the legal stage, the article's facts and the page judgment.

**Owner:** Claude, with Codex as the second reader. **Status:** measured, 2026-12-28; the stage is under the bar set beforehand, the page judgment over it; the next step is the user's to choose. The user, 2026-12-28, agreed to: about 50 public articles fetched, about 200 calls of `gemini-3.5-flash-lite`, all of it deleted after. This batch only.

**Written before any article is fetched.**

## Sample

- The news sitemaps, limits and body extraction of [601](601-article-facts-measured.md#sample): setn, tvbs, ctwant, nownews, nextapple; polite fetching; no login or consent page passed.
- 35 articles whose title holds a plain word of a financial crime or its handling, and whose body names police, prosecutors, a court or a regulator; then 15 whose title holds none of these words and none of 警, 檢, 嫌, 判, 罪, 死: the ordinary pages on which the page judgment must say `NONE`. Each group in the order of the URL's SHA-256, one article a case, at most 15 a site. Fewer if there are fewer; the first group is filled up from general crime titles, said so.

## Marking

Each reader alone, before any answer of the model exists, without web, other models or a look at the other's pass. The definitions are the product's own prompts in `src/Aml.Infra/PublicTextReading/Llm/` (`stage-prompt.txt`, `article-facts-prompt.txt`, `page-judgment-prompt.txt`). One tab-separated line each:

- `id  stage  name  STAGE`, for each line of `persons.tsv`: one of the prompt's seven.
- `id  method|place|date  piece`, copied as it stands; none: `-`.
- `id  page  CATEGORY`: one of the prompt's six, or `NONE`.

## Score

The reference is what both wrote alike. What the two mark differently is **unsure**, counted and neither right nor wrong. Counts beside every rate; 95 % intervals by articles drawn again.

- **Stage**, one call a person as the product asks, for the persons of `persons.tsv`: right, wrong, no answer, and quotes not verbatim. Each wrong one is read. An error that turns a source condition from not hit to hit, or the reverse, is counted by itself.
- **Page**: adverse or `NONE` first (missed adverse pages, false alarms), then the category.
- **Facts**: as [601](601-article-facts-measured.md#marking), after the product's literal checks.

**Written beforehand, what follows:** the model stays when the lower end of the interval is at least 0.80 for the stage and for adverse-or-`NONE`. Under that, the errors are named by cause and the user is asked whether to measure `gemini-3.7-flash` on a new batch. A fact kind is named an answer only at 0.80, as in 601. The prompt is not changed on these articles.

## The batch, and what was changed before any model answer

50 articles, 2026-12-28: 20 of financial crime, 15 of general crime, 15 ordinary; setn 13, tvbs 15, ctwant 2, nextapple 13, nownews 7; 263 to 1,637 characters, median 629.

- Few articles write a suspect's full name, so `persons.tsv` (40 persons, chosen by Claude after reading) also holds forms like 張男 (an invented example), as the text writes them. The full names are counted apart, since the product asks by a Profile's name.
- Several cases are told by two articles (the title comparison missed them): the intervals are drawn by case, not by article.

**Codex:** in `C:\tmp\aml-news-604`, read `read-1.txt` to `read-5.txt` (`=== id`, title, body) and `persons.tsv`, and write `pass-codex.tsv`: a stage line for each person, at least one line for each of `method`, `place`, `date` of each article, one `page` line each. Do not open `claude-only/` or `mine.py`. Then ring; no model answer exists yet.

## Data

`C:\tmp\aml-news-604`, outside the repository. Counts only in git, messages and reports; no name, title, URL or quote. No training. Only the public text goes to Google. Deleted when the result is written down.

## Result (2026-12-28)

140 calls of `gemini-3.5-flash-lite` with reasoning effort `low`, the product's prompts and schemas, three at a time, both markings complete before the first: every call answered, none refused, 0.63 s at the median and 1.17 s at the longest; 170,412 tokens in and 7,259 out, about 0.07 USD. Asked by a script with the product's prompts, not through the product's own classes. The two markings agree on 39 of 40 stages and on 42 of 50 pages.

| Task | Right | 95 % | Bar |
|---|---|---|---|
| Stage, all | 33 of 39 = 0.846 | 0.714 to 0.947 | 0.80: **not reached** |
| a person with a step in the case | 15 of 16 = 0.938 | 0.800 to 1.000 | |
| a person without one (victim, official, bystander) | 18 of 23 = 0.783 | 0.591 to 0.923 | |
| full names only | 17 of 21 = 0.810 | 0.571 to 0.955 | |
| Page, adverse or `NONE` | 38 of 42 = 0.905 | 0.814 to 0.976 | 0.80: reached |

| Fact | Reference | Right | Wrong | Missed | Unsure | Right / (right + wrong) | 95 % |
|---|---|---|---|---|---|---|---|
| method | 34 | 19 | 10 | 12 | 18 | 0.655 | 0.464 to 0.846 |
| place | 16 | 15 | 9 | 1 | 5 | 0.625 | 0.407 to 0.840 |
| date | 13 | 14 | 8 | 0 | 4 | 0.636 | 0.409 to 0.840 |

**The six wrong stages.** Two give a person a step that is another's, and these are the harmful kind: a victim read as indicted, a police spokesman read as alleged. Two read a case that is not criminal (a fine, a civil suit) as `ACQUITTED`. One reads a reward offered for an arrest as `WANTED`, which can be defended. One misses a minor's arrest. No quote was altered.

**Pages.** Two missed (a civil suit won, a quarrel of politicians over a murder judgment), two false alarms (a trafficking victim, a theft). The eight pages the readers mark differently (gambling dens, card runners without a name, bank fines, an old acquittal) are not in the figure; the model calls all eight adverse.

**Facts.** No kind reaches 0.80, as with Gemma in 601: they stay quoted sentences. Most wrong pieces come from articles that tell no deed at all (a train accident, a navy ship, a fire).

**What it says about the choice.** The figure for the stage is the model alone. In the product it is one of three readers and never decides alone ([the vote](../docs/domain/screening-and-sources.md#the-vote-of-three-readers)); on the labelled sets Gemma alone was right for 0.87 to 0.91 ([per reader](../docs/plan/model-training.md#decisions-in-force-and-their-evidence)), inside this interval. 39 persons cannot say whether Flash-Lite is as good as Gemma or worse. What can: the same labelled sets, where Gemma's answers are kept, so that the two are compared person by person and the vote's precision is seen.

The articles, both markings and the answers were deleted on 2026-12-28.
