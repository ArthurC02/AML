# 601: how well the language model reads an article's facts, on 50 public articles

**Goal.** A rate for [600](600-article-facts.md) on natural news. 12 invented articles gave 32 of 34 facts and 2 extra; that says the way of asking works, not how good it is.

**Owner:** Claude, with Codex as the second reader. **Status:** measured, 2026-12-27; no kind is adopted as an answer. The user, 2026-12-27, agreed to: 50 public Taiwanese articles fetched, about 50 calls of Gemma (`gemma-4-26b-a4b-it`, the user's `GEMINI_KEY`), marked by Claude and Codex each alone, deleted after. This batch only.

**Written before any article is fetched.**

## Sample

- The news sitemaps of setn, tvbs, ctwant, nownews and nextapple at one moment; the same limits as 594 (sites that shut out AI readers are left out, no login or consent page is passed, polite fetching).
- Titles holding 詐, 洗錢, 吸金, 銀行法, 匯兌, 背信, 侵占, 內線, 掏空, 逃漏, 假發票, 賄, 貪, 走私, 賭 or 毒: what an adverse-news list is about. In the order of the URL's SHA-256, one article a case, at most 15 a site, the first 50 with a body. Fewer if there are fewer.

## Marking

Each reader alone, before any answer of the model is opened, writes for each article the pieces of text that answer P13 to P16, copied as they stand: `article<TAB>kind<TAB>piece`, kinds `firm`, `method`, `place`, `date` as the prompt defines them; an article without one gets `kind<TAB>-`. A method is one line for each act. No web, no other model, no look at the other pass.

Two pieces of one kind are the same when one holds the other or they share more than half of the shorter one, after folding script and spaces. The reference is what both wrote. What only one wrote is **unsure**: it is neither a miss nor an error of the model.

## Score

For each kind: right (matches the reference), wrong (matches neither reader), missed (in the reference, not answered), unsure; dropped pieces by reason; calls without an answer; tokens and seconds. Counts beside every rate, 95 % intervals by articles drawn again. Each wrong piece is read and named by cause.

**Written beforehand, what follows:** a kind is shown in the report when the lower end of its interval for right / (right + wrong) is at least 0.80; otherwise it is shown only as a quoted sentence without being named an answer, or left out if most are wrong. The prompt is changed at most for causes seen twice, and then the figure is of development, said so.

## Data

Outside the repository in `C:\tmp\aml-facts-601`. Counts only in git, messages and reports; no name, title, URL or quote. No training. Only the article's text goes to Google, no customer data exists here. All of it is deleted when the result is written down.

## The batch (ready), and what was changed before anyone marked

A first draw of 37 articles was thrown away unmarked after reading it, before any answer of the model: on two sites the text held the leads of other articles below it, and many titles matched by accident (a poisonous pepper, a hollowed road). Changed:

- the text is the site's own article body only;
- first the titles with a plain word of a crime or its handling (詐騙, 洗錢, 背信, 賄, 販毒, 起訴, 收押, 假冒 and the like; the list is in `gather.py`), then those with 警, 檢, 嫌 or 判, each group in the order of the hash;
- the body must name police, prosecutors, a court or an investigation.

2026-12-27: 50 articles, 28 of the first group: setn 10, tvbs 15, ctwant 4, nownews 8, nextapple 13; 338 to 1,650 characters, median 648. All kinds of crime are in it, not only the financial ones, so an article without a firm or a method is common; that is where extra answers show.

`C:\tmp\aml-facts-601\read-1.txt` to `read-5.txt`: `=== id`, title, body. **Codex:** write `pass-codex.tsv` there, `id<TAB>kind<TAB>piece`, at least one line for each of the four kinds of each article (`-` for none). Mine is `pass-claude.tsv`. Neither opens the other's before both are complete; no model answer exists yet.

Conventions, the prompt's own: a firm is involved or used in the deed (a shop that is robbed counts, a medium or an agency does not); a method is an act of the deed, not of the procedure; a place is where the deed was done, a date when, never the arrest, the search or the hearing unless the deed was done then and there.

## Result (2026-12-27)

`gemma-4-26b-a4b-it` with the prompt, the answer's form and the literal checks of `claude/article-facts` b6566745; both markings were complete before the first call. 48 of 50 articles answered; 2 answers were no valid JSON (counted as not answered, their reference as missed).

| Kind | Reference | Right | Wrong | Missed | Unsure | Right / (right + wrong) | 95 % |
|---|---|---|---|---|---|---|---|
| firm | 26 | 14 | 26 | 12 | 5 | 0.350 | 0.154 to 0.561 |
| method | 52 | 33 | 17 | 19 | 32 | 0.660 | 0.531 to 0.800 |
| place | 35 | 24 | 18 | 12 | 3 | 0.571 | 0.392 to 0.765 |
| date | 30 | 25 | 9 | 7 | 2 | 0.735 | 0.568 to 0.882 |

Marked pieces, Claude and Codex: firm 29 and 29, method 69 and 125, place 37 and 52, date 30 and 40. Dropped by the checks: 12 not in the text, 7 dates not read, 1 agency's place, 1 too long.

**What follows, by the rule written beforehand.** No lower end reaches 0.80. Firm is mostly wrong and is left out. Method, place and date are shown only as the quoted sentence, not named an answer.

**Causes.** Firm: 11 of 26 wrong pieces are persons, 4 are premises or sites, 2 are a second spelling of a firm already answered. Place: where a group has its base, where a body was found, or a second wording of the same place. Date: the day of a demolition, a report or a repair. Method: about half are acts of the deed in a wording neither reader chose, so its figure is rather low than high.

**What it does not say.** The sample is general crime news, not financial crime, and some articles tell no deed. The prompt was not changed and nothing was asked twice for a better answer.

**Limits met.** With 8 at once Google refused 29 of the first 50 requests (429); one at a time, about 5 a minute, all but one went through at once. One more answer was fetched to read the refusal's text and thrown away: the 50 cost 45,196 tokens in and 4,268 out. The median was 2.0 s, the longest 16.1 s. The model gives at most six pieces a kind; one article names 15 firms.
