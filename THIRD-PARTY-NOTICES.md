# Third-party notices

`Aml.Core` embeds four public reference tables as resources (`src/Aml.Core/SharedKernel/Normalization/Data/`, and `tw-name-statistics.txt` in `src/Aml.Core/PartiesAndLists/NameStatistics/Data/`). This file and the `licenses/` folder go with every copy of the source and every build that contains `Aml.Core`.

## 外交部領事事務局 護照外文姓名拼音對照表

- **File:** `romanization.txt`.
- **Attribution:** 外交部領事事務局 2026 護照外文姓名拼音對照表(發布 2026-05-28,更新 2026-05-29)。此開放資料依政府資料開放授權條款 (Open Government Data License) 進行公眾釋出，使用者於遵守本條款各項規定之前提下，得利用之。政府資料開放授權條款:https://data.gov.tw/license
- **Source:** https://www.boca.gov.tw/cp-2-4226-c0eff-1.html. The bureau's open data announcement (https://www.boca.gov.tw/cp-71-3817-6ceb8-1.html) releases its website content under the Open Government Data License, version 1.0 (OGDL-Taiwan-1.0).
- **Changes:**
  - The table is reformatted into one row per syllable with three columns: Hanyu Pinyin, Wade-Giles in passport form without apostrophes, and Tongyong.
  - Hanyu ü is written as V.
  - Where the table lists alternatives, they are kept.
- **Not an endorsement:** the Bureau of Consular Affairs has not reviewed or endorsed this software.

## 內政部戶政司 全國姓名統計分析

- **File:** `tw-name-statistics.txt`.
- **Attribution:** 內政部戶政司《全國姓名統計分析》(2023-10,資料基準日 2023-06-30)。此開放資料依政府資料開放授權條款－第1版 (Open Government Data License, version 1.0) 進行公眾釋出，使用者於遵守本條款各項規定之前提下，得利用之。政府資料開放授權條款:https://data.gov.tw/license
- **Source:** https://www.ris.gov.tw/app/portal/133 and the published book https://www.ris.gov.tw/documents/data/5/2/112namestat.pdf, released under the Open Government Data License, version 1.0 (OGDL-Taiwan-1.0), attribution required.
- **Changes:**
  - Only the published top-100 tables are kept: surnames, two-character given names per gender, one-character given names per gender, and full names per gender.
  - They are reformatted into one row per name with four columns: kind, gender, name, holders.
- **Not an endorsement:** the Ministry of the Interior has not reviewed or endorsed this software.

## OpenCC

- **File:** `hans-hant.txt`.
- **Source:** Open Chinese Convert (OpenCC), `data/dictionary/STCharacters.txt`, https://github.com/BYVoid/OpenCC.
- **License:** Apache License 2.0. The full text is in [licenses/Apache-2.0.txt](licenses/Apache-2.0.txt).
- **Changes:**
  - Only the one-to-one simplified → traditional entries are kept; one-to-many entries are dropped.
  - The file format is changed.
  - For reading public texts the project's own `hans-hant-reading.txt` changes and adds pairs on top; that file is not from OpenCC.

## Unicode Unihan

- **File:** `hanzi-pinyin.txt`.
- **Source:** the Unicode Character Database, Unihan 18.0.0 (`Unihan_Readings.txt`: `kMandarin`, `kTGHZ2013`, `kXHC1983`), https://www.unicode.org/Public/UCD/latest/ucd/Unihan.zip.
- **License:** Unicode License v3, Copyright © 1991-2026 Unicode, Inc. The full text, including the permission notice, is in [licenses/Unicode-3.0.txt](licenses/Unicode-3.0.txt).
- **Changes:**
  - Readings are toneless Hanyu Pinyin, with ü written as V.
  - The file is grouped by reading.
  - Only the CJK Unified Ideographs block and Extensions A and B are kept.

## EmbeddingGemma (optional, not bundled)

- **Model:** Google DeepMind's [`google/embeddinggemma-300m`](https://huggingface.co/google/embeddinggemma-300m), FP32 [ONNX export for Transformers.js](https://huggingface.co/onnx-community/embeddinggemma-300m-ONNX/tree/5090578d9565bb06545b4552f76e6bc2c93e4a66).
- **License:** [Gemma Terms of Use](https://ai.google.dev/gemma/terms), as stated on the export's model card.
- **Measured files (SHA-256):**
  - `onnx/model.onnx`: `ea91fd315a7c152d427d231746f0f811a1ac93beaba656abfdf2b24e091265e4`
  - `onnx/model.onnx_data`: `ef835ae565d8695236652475903078e8ed794c7c35faf1164d78ec3238e8a88d`
  - `tokenizer.json`: `4dda02faaf32bc91031dc8c88457ac272b00c1016cc679757d1c441b248b9c47`

## Unicode Security Mechanisms

The experimental third name screen uses twelve CJK character mappings from [Unicode 16.0.0 confusables.txt](https://www.unicode.org/Public/security/16.0.0/confusables.txt). Copyright © Unicode, Inc. See [Unicode License v3](licenses/Unicode-3.0.txt).
