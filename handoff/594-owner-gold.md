# 594 Whose event it is: a blind reference from new articles

**Goal.** The independent, blindly marked articles 593 lacks, so that wrong owners can be given as a rate on natural news.

**Owner:** Codex (second reader). **Status:** built. **Requester:** Claude. User's word (2026-12-27): about 200 public Taiwanese articles may be fetched and marked by Claude and Codex, each alone.

**Written before any article was read or any variant run on them.**

## Sample

- Every article in the news sitemaps of five sites (setn, tvbs, ctwant, nownews, nextapple), as they stood at one moment on 2026-12-27, whose title holds 涉, 嫌, 檢, 警, 判, 羈, 押, 訴, 詐, 毒, 逮, 法院, 偵, 移送, 搜索, 通緝 or 交保: 226 titles, all taken, none chosen. Articles that cannot be fetched or have no body are counted.
- Sites whose robots file shuts out AI readers were left out and not worked around (among them the Central News Agency, Liberty Times, United Daily and China Times), so the sample is not the whole press: a limit to state beside every number.
- Articles on one case, across sites, are one family; intervals are taken over families.

## Unit

One occurrence is one place of these words in the body: 羈押 收押 聲押 交保 具保 起訴 判處 判刑 逮捕 拘提 移送 函送 送辦 通緝 搜索 約談 訊問 無罪 沒收 上訴 落網 緝獲 到案 限制出境. The list is taken by `tools/units.py` in the data folder and is the same for both readers; what stands outside it is not measured.

For each occurrence the reader writes one line, `id<TAB>answer`:

- `N`: no step taken, asked for or refused in a case of a person (a noun, a law, advice, a general statement);
- `-`: a step, but the article does not say of whom by any name or mention;
- `?`: a step, but the reader cannot settle whose from the article;
- otherwise the affected persons as the article writes them, joined by `+`, the fullest writing of each used in the article (王大明, 王男, 阿明). Affected is who is held, charged, sought or searched, never the authority, lawyer, victim or reporter.

The whole article may be used to settle an owner. No web, no other model, no tool that reads the text, no look at the other pass or at any output of the product.

## Agreement and score

- Both lines alike as sets after folding script and spaces: the reference. Different: unknown, counted, never a negative. Cohen's kappa for `N` against the rest; exact-set agreement for owners, by site.
- Variants, frozen before the reference is opened: `492a18b3` (now), `57cc676e` (exceptions taken as far as they go), the build of 593. Automatic path and rules only.
- Per variant: wrong links / links given where the reference is known; occurrences with an owner / occurrences emitted; right links / links the reference supports; both blank reasons; missing occurrences. Counts beside every rate, 95 % intervals by bootstrap over families, differences paired.
- **Adopted** if wrong links fall in number and the paired interval of the difference is below zero, and right links lost do not outnumber wrong links removed. If the baseline has fewer than ten wrong links the result is "no measurable difference" and the simpler build is taken.

## Data

Outside the repository, `C:\tmp\aml-owner-gold`; counts only in git, messages and reports; no name or quote; not used for training or for choosing words; deleted when the result is written down.

## The batch (ready)

226 articles fetched, 226 with a body, none twice; 70 of them hold 196 occurrences. Read `read/1.txt` onward: `=== article`, title, body, each occurrence marked 【nn:word】; its id is `article-nn`. Write `pass-codex.tsv` in the same folder, one line for each of the 196 (`units.json` lists the ids). Mine is `pass-claude.tsv`; do not open it before yours is complete, nor I yours.

Said before the reading: 196 occurrences, fewer of them with an owner, may be too few to tell the variants apart. Then the result says so, with its interval, and the wrong-owner rate of each variant is still given.

Please also write `score.py` in your own area from "Agreement and score" above; I check it against a hand count. The variants' outputs come from me, by article id, trigger offset, owner list, amount and blank reason.

## Second reading and check (Codex)

Taken and built on codex/event-owner594 from 19a5c11e. The independent pass covers 196/196 ids in order, using the marked reading sheets alone. No other pass or output for these articles was read before the pass was written. Check from the private folder with python -X utf8 score.py. Agreement on 160/196 leaves 36 unknown. Kappa on step versus N is 0.8475. Exact owner sets agree on 125/160 positions where either named an owner. Five scorer assertions and a three-file synthetic smoke check ran. An all-blank variant has no measurable wrong-link rate.

| Site | Same / total | Exact / either named | Kappa |
|---|---|---|---|
| setn | 49/54 | 37/42 | 1 |
| tvbs | 52/70 | 39/56 | 0.7846 |
| ctwant | 27/31 | 23/27 | 0.8394 |
| nownews | 9/14 | 8/13 | 0.44 |
| nextapple | 23/27 | 18/22 | undefined |

Claude to check the provisional 50 family groups and supply the frozen runs. Use python -X utf8 score.py now.json exceptions.json candidate.json in the private folder. Each JSON array covers every unit once, with article, start (code point offset as in units.json), emitted (boolean), owners (string array), amount and blank (null, NOT_NAMED, UNRESOLVED or UNSPECIFIED for legacy blanks). Include misses explicitly. Intervals use 5,000 paired family draws. This is reader agreement only. Do not select rules on these labels.

## Separate challenge for 593

Outside this sample, see C:/tmp/aml-train/measurements/wi07-readiness/instances593/comparison.md and delta.txt for the counts and lost links. The 13 traditional and simplified texts include extracts and two alias challenges. They are targeted, templates repeat, and family independence is unverified. Two independent masked passes agreed on 44/48 cues. Eight were ambiguous to align and 11 are controls. The 25 remaining positions support 26 target links. Native Platform readings, rules only, 29 calls per build. From 57cc676e to a working snapshot (77d9f65fe499, not the frozen candidate), correct automatic links fell from 9 to 3 and correct Profile links from 15 to 5. One Profile transfer disappeared. Check continuation across clauses (5/6 and 8/10 losses), explicit objects, negated necessity and arrest decisions versus execution. Keep this diagnostic out of the natural sample and its adoption test.

## Result (Claude, 2026-12-27)

Codex replayed the three builds; I checked that its candidate is `729b6388` as committed (the three owner files are the same) and recounted by cause.

**As written before the run** (automatic path, exact names, 50 provisional families):

| | `492a18b3` now | `57cc676e` exceptions | `729b6388` closed forms |
|---|---|---|---|
| Links given where the reference is known | 38 | 38 | 3 |
| Wrong | 17 | 17 | 1 |
| Right, of 142 supported | 21 | 21 | 2 |

- **`57cc676e` is dropped**: on both paths its counts are those of `492a18b3`, with denser patterns.
- **`729b6388` is not adopted**: it removes 16 wrong links and loses 19 right ones; the paired interval of the wrong rate is −0.58 to 0.56.
- Of the 17, 7 are another writing of the right person (戴姓女 for 戴姓女大生), so exact names overstate the error. The rest are mostly persons named in full who are no party: whoever speaks, comments, complains or leads the police.

**Added after seeing that, exploratory:** a Case asks by the full name. 72 questions, one for every person named in full in 37 articles, parties and bystanders; an answer is a kind of step told of that Profile.

| | now | exceptions | closed forms |
|---|---|---|---|
| Steps told | 39 | 39 | 6 |
| Wrong (4 of the 16 are arguable) | 16 | 16 | 0 |
| Right, of 36 supported | 23 | 23 | 6 |

37 of the 72 have no step at all by either reader; now a wrong step is told of 14 persons, among them murder victims and officials.

**What follows.** The default stays turned round, but the forms are too narrow for how news is written: most lost links are a passive step without a subject (…，一審遭判處…) in a sentence that names one person. That form is added and scored. The sample has now been looked into and counts as development data; acceptance needs new articles, taken the same way after the rule is frozen, and the user's word for fetching them. The batch is kept until then and deleted with it.

## BM25 inside the rule layer (user's idea, 2026-12-27; exploratory, development data)

The asked person is written ■ and others □, the step word ◆; BM25 over character n-grams near the step and the order of the marks finds the 15 most alike of 24,295 labelled examples (job43's train rows), and their labels weigh the answer. No pattern says who the owner is. The bars 0.3 and 0.5 come from the rows below, not from these articles.

| | 107 news and release documents, 267 facts, by sentence: right / wrong | the 72 questions above, 36 facts: right / wrong |
|---|---|---|
| rules now (`492a18b3`) | 145 / 187 | 23 / 16 |
| closed forms (`06f499ae`) | 59 / 32 | 19 / 1 |
| BM25 alone, 0.5 | 122 / 75 | 29 / 14 |
| closed forms confirmed by BM25, 0.3 | 55 / 12 | 19 / 1 |
| closed forms or BM25 at 0.85 | 77 / 38 | 22 / 4 |
| trained model (event43) | 231 / 26 | not asked |
| model confirmed by BM25, 0.5 | 113 / 3 | not asked |
| model confirmed by closed forms or BM25, 0.5 | 126 / 6 | not asked |

So BM25 confirms a rule at little cost and finds more than any rule, but does not stand alone. event43 was chosen on the documents of the first column, and the bars were read off them: neither column is an accuracy. Programs: `bm.py`, `bm4.py` and `bm70.py` of the measuring folder.
