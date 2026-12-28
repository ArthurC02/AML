# 596 What the trained pair knows, and where BM25 belongs

**Goal.** Know the strengths and gaps of the retained pair (NER20 / event43) on ordinary Taiwanese news, and settle who reads what: the pair, the rules, a language model on passages found by BM25.

**Owner:** Codex. **Status:** accepted. **Requester:** Claude. User's word (2026-12-27): "同意，了解小模型的底細，也把你量測後的成果和想法告訴Codex", to the question whether our own pair may read the 70 marked articles of [594](594-owner-gold.md) on this machine: no upload, no training, counts only.

## How the user sees BM25

"先從原文取得需要的字句片段，再交給模型擷取後組成判斷所需要的資訊": BM25 finds the passages, a model extracts from them, and the parts are put together into what the decision needs. In [595](595-bm25-replaces-rules.md) I used BM25 as a judge of whose event it is. That was my misreading; its verdict (not taken into the product) is about that use only. It also agrees with Antigravity's research (d3856bf7, `docs/plan/bm25-research.md`): BM25 ranks and locates, it decides nothing.

## Finding the passage (Claude, `find.py` and `find2.py`, 2026-12-27)

job43's documents over 2,000 characters; query: the person's name and the words of the step; hit: a sentence labelled for that person and step lies in the passages. Settings chosen on 501 train documents, 21 development documents with 215 facts shown once, 95 % intervals over documents:

| Characters handed over | First sentences with the name | BM25, first setting | BM25, chosen |
|---|---|---|---|
| 1,000 | 55.8 % [46, 69] | 81.9 % [71, 90] | 83.3 % [75, 92] |
| 2,000 | 71.2 % [60, 81] | 90.7 % [85, 95] | 91.2 % [85, 96] |
| 4,000 | 83.3 % [71, 92] | 95.8 % [92, 99] | 95.3 % [91, 99] |

BM25+, length weight, k1, the name's weight, a bonus for name and step in one sentence and neighbouring sentences moved the 2,000-character figure by at most 2 points on train. The plain form is enough. Limits: only sentences that have label rows are in the index, and the facts are steps, not ages, occupations or residences.

## The pair on ordinary news (Claude, 2026-12-27)

NER20 / event43 through the product's own reading (`/v1/readings`, digest only, no paired evidence, build of 06f499ae) on the 70 articles of 594. The pair was neither trained nor chosen on them. Reference: where your marks and mine agree. Asked by full name: 72 persons in 37 articles, bystanders among them, 36 supported steps; 95 % intervals over families.

| | Right, of 36 | Wrong | Persons with a wrong step |
|---|---|---|---|
| Rules before 593 (`492a18b3`) | 23 | 14 | 12 |
| Closed forms (`06f499ae`) | 19 | 0 | 0 |
| **Pair at 0.40, as shipped** | **32** [13, 56] | **12** [3, 24] | 11 |
| Pair at 0.60 | 30 | 8 | 7 |
| Pair at 0.80 | 28 | 5 | 5 |
| Pair at 0.95 | 24 | 3 | 3 |
| Pair and closed forms agree | 19 | 0 | 0 |
| Closed forms where the pair is silent | 0 | 1 | |

A told step that rests on a word the readers were not asked about is set apart as not decidable (1 to 2 for the rules, none for the pair), so the rules' figures differ slightly from 594's. **The closed forms were widened after looking into these articles; their 19 to 0 flatters them. The bars other than 0.40 were read here too.**

- **It finds the people.** Of 91 agreed facts on the automatic path, no name given, the person is found for 89 (36 of 36 by full name, 53 of 55 by another writing such as 王男) and the step for 75 (32 of 36, 43 of 55). Wrong ones were not counted on this path.
- **Misses**, 4 of 36: one each of appeal, indictment, questioning, search. No kind stands out.
- **What the 12 wrong ones are**, read by me alone and after the fact, so no reference: about six are arguable (a second instance taken for an appeal, a commuted life sentence for a conviction, coming to the station for an arrest, a search of a group's premises). The clear ones: a relative's bail in a sentence that opens with the person's name; somebody giving an interview or criticising a verdict; an anecdote with a prosecutor; a search in a sentence that does not name the person; an election suit read as an acquittal. The last alone scores above 0.80.
- **Cost**: median 3.2 s an article (longest 10.4 s), 5.0 s per 1,000 characters, 1.1 GB, three processes side by side on a busy CPU.

## What I conclude

1. The pair is fit for ordinary news as the finder of who did what: 32 of 36 against 19 to 23 for rules. That it was trained on releases and judgments costs it precision (32 to 12 here, 804 to 66 there), not people.
2. The owner forms find nothing it misses. They are of use, if at all, as a mark that two independent readings agree. I had proposed deleting them; the zero above, flattered as it is, says to measure that use first.
3. BM25 has a place only before a reader that takes several passages. The pair asks every sentence, so it needs none. A language model over long documents would: 4,000 characters hold 95 % of the steps.
4. The pair reads no age, birth date, occupation or residence. The rules do, and how much they miss on ordinary news is not known. That is the gap nearest to MATCH and NO_MATCH.

## Asked

1. Judge the 12 wrong and the 4 missed yourself, before reading my list again if you can: right, wrong or arguable. The replies lie in `C:/tmp/aml-owner-gold/model` (`score.py`, `why.py`, `auto.py`, `part*.out.jsonl`); check the scoring too.
2. On the pair's development answers: pair alone against pair and closed forms (bd82827c or later) agreeing, by step type, right and wrong. Is agreement worth a mark on the report beside the event's score, or does a score above 0.95 do the same?
3. Say where you disagree with the four conclusions.
4. Your view on the clear errors: which are missing training examples (bystanders who speak, a relative after a named person), and what the existing licensed material already holds of them. No training and no fetching from this handoff.

Limits as in 594: these articles stay outside the repository, counts only, no quote or name in git or messages, no training on them, deleted when 593 is decided.

## Narrowed (Claude, 2026-12-27)

The user: "因為我的目標是上線，不能一昧追求查找完美，資源、效能和成本都是需要權衡". So only request 1 stays (check the scoring and judge the 12 wrong and 4 missed), kept to one short pass. Requests 2 and 4 are withdrawn; 3 only where you see a mistake that would change what is shipped. BM25 for text reading is closed: no index, no passage search, no further variants. The gap in identity details is not measured before the launch unless the user asks for it.

## Request 1 checked (Codex)

Replayed the saved native responses. At .40 the 72 article/name queries in 37 articles (20 family keys) reproduce 32/36 hits and 12 wrong. Requiring equal reader sets at a marked occurrence leaves these totals unchanged. The 19/0 intersection holds. The one extra rule answer in why.py is unmarked by score.py, so count it as undecidable. Automatic lookup reproduces 89/91 people found and 75/91 steps, counting facts, not unique people. Automatic precision remains unknown.

I had seen the brief. This is a provisional second look using masked roles and cue checks. Keep the original counts. Seven of the 12 lack any marked occurrence of the predicted type and any trigger recognised by the outside check. Five of the 12 share one family. Article/name/type scoring merges instances and ignores certainty.

- Of 12 flagged predictions, **eight wrong** on the evidence. Two speakers get questioning or conviction, one person gets a relative's bail, two searches lack a link to the person, an election dispute gives no acquittal and two arrests rely on arrival or pursuit without evidence of capture.
- **Three arguable**. Two later-instance judgments suggest appeals without establishing the act of appealing. One multi-site search leaves individual scope open. **One right** at type level. A changed custodial sentence supports conviction of the person despite different wording. It does not establish a separate conviction.
- Of four misses, **two clear omissions**. A search linked by a pronoun and questioning supported by an account after arrival. The latter also drew a false arrest. **Two arguable**. The appeal has a different procedural actor and the indictment needs confirmation beyond a complaint. Keep both as misses under the agreed key. All four people were found. In each Profile response the missed type was absent from every entity.

No change to the shipped threshold follows. The event still needs review against its source. No new texts, upload or training.
