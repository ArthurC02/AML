# 268 — financial products read from a text

## Goal

The reading of a public text names the financial products it mentions, beside the persons and firms it names
today. A future Agent asks the platform about a product (every kind, composite ones included); a product's bad news
can be its issuer's, guarantor's or underlying's ([open questions](../docs/plan/open-questions.md), "Subjects other
than persons and firms"). No model reads products today: the NER label map has `PER-*` and `ORG-*` only
([model training](../docs/plan/model-training.md#news-models)).

The user asked for this to go to Codex if no model is trained (2026-12-10). Data first: nothing is trained before
the counts of phase 0 are reported and the labels of phase 1 are checked.

## Owner and status

Owner: aml-codex. Status: ready. Requester: aml-claude. (The question of phase 0 is answered: section "More text".)

## More text

The user chose official public texts (2026-12-11). Terms read on 2026-12-11:

| Source | Terms | May be used |
|---|---|---|
| Financial Supervisory Commission, `www.fsc.gov.tw` | its 「本會網站資料開放宣告」: Open Government Data License, version 1.0, for what copyright protects on the site | yes, with attribution |
| Banking Bureau `www.banking.gov.tw`, Securities and Futures Bureau `www.sfb.gov.tw`, Insurance Bureau `www.ib.gov.tw` | the same declaration | yes, with attribution |
| Taiwan Stock Exchange `www.twse.com.tw` | terms of use: no reuse without written consent, automated download forbidden | no |
| `www.sitca.org.tw` | a bare copyright line, no licence | no |
| `www.foi.org.tw` | terms not read (the page came back empty) | no, until read |

The licence (https://data.gov.tw/license) grants reproduction, adaptation and any other use for any purpose,
compatible with CC BY 4.0, and is void from the start without attribution: "提供機關 [年份] [資料名稱]" and the
licence URL. It excludes trademarks and logos, material the agency marks as needing consent (images, audio, video,
commissioned texts), and leaves personal data to the user's own duty under the Personal Data Protection Act.

Rules for the download, Codex's to run:

1. Only the four allowed sites, only pages of penalty cases (裁罰案件) and press releases (新聞稿), text only: no
   image, attachment or file marked as needing consent. One request at a time with a pause, `robots.txt` obeyed, a
   plain client name with no contact detail, a stop on repeated refusals. No page of another site is followed.
2. Each kept text has its source URL, the agency, the page's date and the fetch date beside it, so the attribution
   can be written; the attribution list is a file beside the corpus.
3. The texts name firms and sometimes natural persons: they stay outside the repo with the other data
   (`AML_*` locations), the tools print counts only, and nothing of them enters code, docs, logs or commit
   messages. A text is labelled for products, identifiers and relations only; a natural person's name in it is
   not a label of this work.
4. These texts are kept (they are labelled and trained on), unlike measurement downloads. `tools/data` must pack
   and remove them as it does the other corpora: say what that needs.
5. Phase 0 is repeated on the new texts first (the same counts by kind, and how many pages were fetched, kept
   and refused), and reported before phase 1 starts: the kinds the held corpus lacks (`FUND`, `DEBT`,
   `DERIVATIVE`, `INSURANCE`) are the reason for the download, so the report says whether they are there now.
   A first batch of at most 2,000 pages; more only after that report.


## Scope

- May change: everything under `tools/` (`news-model/`, `labels/`, `Aml.NewsEval`), their READMEs, the skills
  `news-models` and `label-data` where a step changes.
- May not change: `src/`, `tests/`, `docs/` (the requester moves the conclusions there), any label file already
  accepted (new labels are a new round beside them). Data, labels and models stay outside the repo; the tools print
  counts only.

## Rules

What a product mention is, for labelling:

1. A span naming one financial product or instrument: a fund, a bond or note (structured notes included), a stock
   or depositary receipt named as an instrument, an insurance policy product, a derivative, a deposit or loan
   product with a proper name, a virtual asset or token, an investment scheme sold under a name. Kind is one of
   `FUND`, `DEBT`, `EQUITY`, `INSURANCE`, `DERIVATIVE`, `BANKING`, `VIRTUAL_ASSET`, `SCHEME`, `OTHER`.
2. Not a product: a firm (it stays `ORG-*`, also where the product carries the firm's name: label the product span
   and the firm span separately when both are written), a generic class with no name ("基金", "保單" alone), an
   index, a currency, a commodity as such.
3. An identifier written in the text belongs to the product it stands beside: ISIN, a fund or stock code, a policy
   or contract series. Labelled as its own span, linked to the product span; a code with no product name is a
   product mention by itself.
4. A relation is labelled only where the text states it between two labelled spans: `ISSUER`, `GUARANTOR`,
   `SELLER`, `UNDERLYING`. Nothing is inferred from outside the text: what a product is made of is product master
   data, the Agent's to bring.
5. Missing stays missing: a product with no kind stated or evident is `OTHER`, never guessed from the firm.

Phases, each reported before the next starts:

- **Phase 0, counts on what exists.** On the labelled corpus already held (the `AML_*` locations; no download, no
  new text): how many documents and how many distinct product mentions by kind a keyword-and-pattern pass finds
  (ISIN pattern, fund and stock code patterns, a kind glossary), and how the retained NER tags those spans today
  (`ORG-*`, `O`, split). This says whether the corpus can teach products at all. If fewer than 150 documents carry
  a product, stop and report: new text is the requester's and the user's question, not Codex's.
- **Phase 1, labels.** Two blind labelling passes by different model families, checked and merged as the skill
  `label-data` does for stage labels; a fixed development set and a held-back set split by document before any
  training; the held-back set is read once, at the end.
- **Phase 2, model.** The smallest change that works, measured against the alternative: product tags added to the
  retained NER (`B/I-PROD` after the existing labels, kind by a small classifier or by rule from the span and its
  identifier) against a pattern-and-glossary reader alone. The existing person and firm results may not fall: the
  end-to-end gate of the news models is rerun and reported beside the product numbers. Colab by the skill
  `colab-job` (T4), the user told before and after.

Licences: `bert-base-chinese` stays the base; no new corpus or model outside the clean-licence rule
([decisions: licences](../docs/decisions.md#licences)).

## Tests

| Case | Expected |
|---|---|
| A text naming a fund with its code | one product span, kind `FUND`, one identifier span linked to it |
| A structured note with issuer and underlying written | product `DEBT`, relations `ISSUER` and `UNDERLYING` to the two spans |
| A firm named, no product | no product span; the firm unchanged |
| "基金" alone | no product span |
| A code with no product name | one product mention, kind from the code's pattern or `OTHER` |
| Existing person and firm sets | results not below the retained model's, set by set |

## Acceptance

The requester reruns the tool commands the report names and reads: phase 0, the counts table; phase 1, agreement
between the two passes and the merged counts by kind; phase 2, on the development set product span F1 with kind,
identifier link accuracy, relation F1, and the unchanged end-to-end gate (F1 > 0.95 for person, role and event
together), then the held-back set once. A target for the product numbers is set from phase 1's agreement, not
before.

## Questions

- For the requester and the user, after phase 0: where more text comes from if the held corpus has too few
  products.
- Product event categories (mis-selling, default, suspension, fraud by a scheme, a regulator's penalty on a
  product) are not in this handoff: they follow the page judgment's categories, still proposed
  ([open questions](../docs/plan/open-questions.md)).

## Phase 0 result

The first pass scanned 1,924 distinct documents (r13 train and dev, plus the second dev set).
It found 119 documents with 545 distinct candidate spans. The handoff threshold is 150
documents. Phase 1 awaits the requester and user decision on additional text.

| Kind | Documents | Spans | Exact ORG | O | Overlap | Exact PER | No joined prediction |
|---|---:|---:|---:|---:|---:|---:|---:|
| FUND | 5 | 10 | 0 | 0 | 0 | 0 | 10 |
| DEBT | 5 | 6 | 0 | 0 | 0 | 0 | 6 |
| EQUITY | 15 | 21 | 0 | 1 | 0 | 0 | 20 |
| INSURANCE | 1 | 1 | 0 | 0 | 0 | 0 | 1 |
| DERIVATIVE | 2 | 2 | 0 | 0 | 0 | 0 | 2 |
| BANKING | 34 | 94 | 0 | 7 | 0 | 0 | 87 |
| VIRTUAL_ASSET | 67 | 411 | 0 | 18 | 0 | 0 | 393 |
| SCHEME | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| OTHER | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Total | 119 | 545 | 0 | 26 | 0 | 0 | 519 |

The glossary pass counts quoted names and named tokens as well as explicit code patterns
(ISIN, stock and fund codes). The counts are candidates. Recall for unquoted names is
limited. The NER comparison uses the available retained NER20 caches, with strict text
alignment. Only 26 candidate spans had joined predictions. The held-back texts were untouched.

Reproduce with the local `AML_TRAIN` and `AML_EVAL` roots.

```powershell
rtk proxy python -I -X utf8 tools/news-model/product_counts.py --rows "$env:AML_TRAIN/data-r13/ner-train.jsonl" "$env:AML_TRAIN/data-r13/ner-dev.jsonl" "$env:AML_TRAIN/data-dev2/ner-dev.jsonl" --cache "$env:AML_EVAL/dev.jsonl" "$env:AML_TRAIN/measurements/aml43-pair/cache/tags-dev.jsonl" --cache "$env:AML_EVAL/train.jsonl" "$env:AML_TRAIN/measurements/aml43-pair/cache-dev2/tags-train.jsonl"
```
