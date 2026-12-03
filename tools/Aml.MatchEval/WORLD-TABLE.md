# Ordinary world model

The default table is a Taiwan-facing bank's *scenario model*. Frequencies are explicit stand-ins, not empirical prevalence estimates. This revision contains no approved population name-statistics artifact. Only invented people are generated. Adjust [world-table.json](world-table.json) through the `table=` option to change the mix without changing the analyser. A fresh seed tests sensitivity to the particular records drawn.

### Sampling

| Element | Distribution and interpretation |
|---|---|
| List mix | Sanction 12%, PEP 20%, RCA 13%, news 36%, court 19%. |
| Name styles | Han 82%, compound Han and married Han 1% each, indigenous Han and Latin 1% each, Vietnamese 5%, Japanese 3%, Indonesian 3%, Western 3%. Han-mutating scenarios draw Han names by construction. |
| Han names | Draw a surname and each given-name glyph independently with the unequal weights in `surnameWeights` and `givenWeights`. A basic Han name has one given glyph with probability 7%, otherwise two. Compound and married surnames have two glyphs and two given glyphs. A Han namesake pair uses squared weights: the probability that two independent draws both yield a given name is its probability squared. This intentionally overrepresents common names in the namesake stratum. |
| Romanisation | Pinyin 40%, Wade–Giles 30%, Tongyong 20%, mixed surname/given systems 10%. Passport given syllables use a hyphen (50%), space (38%) or no separator (12%). |
| Other names | Uniform draws within each table's invented family and given components. Vietnamese records pair the family-first diacritic form with a reversed unaccented form. Japanese pair kanji and romaji. Indonesian names have one component. Western names pair given-first order with the uppercase list surname followed by a comma. Indigenous-style small invented pools exercise written forms; they do not represent a particular people's naming frequencies. |
| Person facts | Uniform birth day 1943–2005 inclusive; 50% female. Country follows the chosen naming population in the default fixture. Test residential street and employer components are invented. |
| Customer file | Presence probabilities: name 100%, gender 92%, birth date 95%, country 90%, document 88%, address 82%, employer 43%, title 30%; alternate name 46% when one exists. Taiwan document mix is 85% national ID, 15% passport; foreign-resident mix is 70% resident certificate, 30% passport. Check digits use synthetic numbers. |
| Candidate relationship | Scenario weights below model a *candidate population*, not a random pair of people. Same-name strangers share the drawn name and its regional origin. Their remaining personal fields are drawn independently. A parent or adult child shares a surname, a given-name character, an address and a 28-year generation gap. A near-name stranger retains all but the final character. Each ordinary case has one candidate. |
| Missingness | Draw ordinary bank and list omissions separately from the latent person. A scenario that requires a given observation pins the relevant fields on its two sides. A name-only unresolved case intentionally removes every non-name fact. All other truth labels describe the constructed relationship and may remain empirically indistinguishable. |
| Narrative | One stock surrounding clause per list type, stored in the table. It identifies the named party without supplying additional identity evidence. |

### List file probabilities (%)

Birth precisions form one categorical draw; the remaining share has no birth date. An additional date is conditional on a supplied date. A January 1 placeholder is conditional on full precision; a second citizenship is conditional on citizenship being supplied. Field omissions are independent conditional on the scenario.

|List|Gender|Birth day/month/year|Add date|Jan 1|Country|2nd citizenship|Doc.|Address|Employer|Title|Alias|Narrative|
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
|Sanction|83|64/15/9|12|12|58|35|22|75|42|23|72|70|
|PEP|80|38/12/8|5|4|64|55|2|20|90|89|65|65|
|RCA|60|28/10/7|3|3|44|35|1|20|22|16|43|63|
|News|46|8/3/22|1|1|20|17|1|9|36|39|27|97|
|Court|53|10/6/16|1.5|1|26|14|2.5|18|27|22|26|99|

### Ordinary scenario counts

The 10,000-case regression composition has 9,500 ordinary cases. The configured weight of each row below is its exact default count. Deliberate perturbations retain the truth of the underlying person. The three stranger/relative rows represent different people and the name-only row has undecidable truth.

|Scenario|Count|Scenario|Count|
|---|---:|---|---:|
|same-record|1350|same-name-stranger|1900|
|family-household|800|near-name-stranger|1100|
|name-only-unresolved|650|homophone|180|
|shape-typo|130|keyboard-neighbour|110|
|dropped-character|150|added-character|95|
|simplified-script|260|variant-character|110|
|romanisation|270|name-order|210|
|former-name-only|170|married-prefix|125|
|legal-name-change|80|roc-conversion|90|
|day-month-swap|100|birth-digit|100|
|birth-year-only|460|renewed-document|155|
|document-check-digit|90|different-document-types|140|
|nationality-change|75|dual-nationality|180|
|gender-missing|160|address-move|260|

Beyond these 9,500 cases the table reserves 500 for 39 equal-weight edge kinds. With largest-remainder allocation, the first 32 edge IDs in ordinal order receive 13 cases each and the final seven receive 12 each. Each accounts for at most 0.13% of the default world.
