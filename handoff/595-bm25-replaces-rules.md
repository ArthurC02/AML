# 595 BM25 takes over the text rules, group by group

**Goal.** Know for each group of hand-written text rules whether BM25 over labelled examples can take its place, and what index the product would carry.

**Owner:** Codex (measurement). **Status:** accepted (the answer is at the end). **Requester:** Claude. User's word (2026-12-27): let BM25 replace the rules step by step; when nothing more can be replaced, restructure the rule code. The model stays combined with the rules, so the whole is model, rules and BM25.

## What is known

[594](594-owner-gold.md#bm25-inside-the-rule-layer-users-idea-2026-12-27-exploratory-development-data): the method, its numbers and the programs (`C:/tmp/aml-owner-gold/tools/bm25`). BM25 alone finds more than any rule and errs too often to stand alone; as a second yes to a rule it removes 20 of 32 wrong links for 4 right ones.

## The groups, in this order

| | Rules | Labels at hand |
|---|---|---|
| 1 | whose event it is: `OwnerForms`, `EventOwners`, `NewsClause` | job43's rows |
| 2 | certainty: refused, asked for, only possible (`EventWords`, `NewsClause.Certainty`) | the `-Negated` and `-Requested` labels of the same rows; none is hedged |
| 3 | is the word an event at all: the exclusions in `EventTriggers` (收押金, 沒收到, 線上訴求) | the same rows, and 585's phrases |
| 4 | the reader's corrections of the model: `NewsModels/Corrections`, `SuspectClauses`, `Participants/Frames`, `CrossSentence` | revision 09 and the pair's saved answers |
| 5 | legal stage: `StagePatterns`, `SecondLooks` | the classifier's train rows; development sets only |

Not in it, since they read a value and not a meaning: birth date, age, ID number, amount, date, the forms of a name. Group 5 can conclude a source condition; it needs the review a concluding rule needs.

## Asked

For each group, in this order, a report as soon as it stands, not all at the end:

1. **Three ways against today's rules** on the same questions: BM25 in their place; BM25 as a second yes; the rules without the patterns BM25 covers (drop one pattern at a time, count what changes). Right, wrong and lost with a 95% interval over documents; news and releases apart from judgments (two judgments gave 65 of 104 wrong links in my first run).
2. **The bar and the number of neighbours** chosen on train documents alone, by a rule written before the run.
3. **What the index is made of.** (a) all train rows; (b) the fewest of them that hold the result; (c) invented sentences only, one family a pattern that goes. (c) could lie in the repository; (a) and (b) would be an artefact beside the model files, since n-grams of real sentences can be put together again. Give size, load time and time a question, and say of (a) and (b) whether every source allows this use.
4. **Which patterns may go**, by name, and which stay with the count that keeps them.

**A group is replaced** where wrong ones do not rise in number, right ones do not fall by more than wrong ones do, and no reversed outcome is new; else BM25 stays a second yes there, or out. Written before the run; the numbers decide.

Group 1 runs beside a change in progress: `claude/owner-by-evidence` (your five findings are being answered there). Take its head when you start and name it.

Limits: development documents only, sealed sets closed, no new texts, no training, no paid call, counts only. `tools/` is yours.

## Group 1 report on c8420e07

Keep the owner rules. A second yes merits a separate development check. Nothing here authorises deployment. The remaining groups follow below.

The baseline is the head of claude/owner-by-evidence at start, before the five changes. The C# Platform digest received each visible Profile mention and its sentence from job43 dev. Score the row and one of 17 procedure types, once, independent of status. A new STATED on a label with Negated or Requested is a reversal warning, since row labels cannot resolve two instances. No claim about automatic identification. The development labels may supply other names for masking. No sealed documents.

On the training side only, hold out SHA256(document key) modulo 5 equal to zero. Maximise right minus wrong, breaking ties by fewer wrong, smaller k, higher bar. Of 3, 7, 15, 31 and .10 to .95 by .05, k=7 at .55 won with 1372 right and 441 wrong on 4690 visible candidate questions. Use that point for all comparisons. Index per type with 594 anchored features, k1=1.2, b=.5 and stable ties. The complete bank includes repeated questions. A hash-ordered deduplicated bank at 1/8, 1/4, 1/2, 3/4 or all never held the result. Even all unique gave 1348/433. No minimum established.

| Bank | rows | serialized bytes | in-memory load seconds | mean microseconds per candidate |
|---|---:|---:|---:|---:|
| All | 52894 | 77323169 | 2.309 | 389 |
| Unique | 28954 | 55106015 | 2.348 | 308 |
| Existing invented pairs and lists | 888 | 468740 | .004 | 19 |

Python pickle size and one deserialization, retrieval only, 1395 candidate questions. The synthetic bank covers nine types. It lacks a validated family per removable form. No pattern qualifies for removal. No complete source permission record established for either real bank. Keep both out of distribution.

The following counts give right, wrong and missed, then baseline right lost and wrong removed, new right and wrong, and reversal warnings. Brackets are 95% document bootstrap intervals, 2000 paired draws, seed 595. The bare bank uses the exploratory trigger vocabulary. The trigger arm also requires the type to exist in the native digest. Confirm intersects the bank with native owner links. Each drop disables just that form in a separate external copy whose unchanged mode reproduced all 2338 native digests. Impersonal explains a blank and cannot be retired on this metric.

~~~text
judgment False documents 107 rows 702 gold 267
rules 59[34,89] 32[10,59] 208[120,317] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
dropSubject 47[25,72] 22[9,38] 220[130,331] lost 12[5,21] removed 10[0,27] new 0 0 reverse 0
dropAffected 54[30,82] 31[10,57] 213[125,322] lost 5[1,10] removed 1[0,3] new 0 0 reverse 0
dropObject 30[16,46] 23[5,47] 237[143,351] lost 29[15,44] removed 9[0,22] new 0 0 reverse 0
dropSubjectless 45[26,66] 21[5,41] 222[132,334] lost 14[6,24] removed 11[3,22] new 0 0 reverse 0
dropSpeaker 59[34,89] 32[10,59] 208[120,317] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
dropUnread 68[39,103] 32[10,59] 199[117,300] lost 0[0,0] removed 0[0,0] new 9 0 reverse 0
dropImpersonal 59[34,89] 32[10,59] 208[120,317] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
all 123[78,175] 72[31,132] 144[73,232] lost 13[5,24] removed 26[9,47] new 77 66 reverse 1
alltrigger 122[77,174] 72[31,132] 145[74,234] lost 13[5,24] removed 26[9,47] new 76 66 reverse 1
allconfirm 46[25,70] 6[1,13] 221[128,340] lost 13[5,24] removed 26[9,47] new 0 0 reverse 0
thin 116[75,162] 60[21,119] 151[75,249] lost 11[4,20] removed 26[9,47] new 68 54 reverse 1
thintrigger 115[74,161] 60[21,119] 152[76,250] lost 11[4,20] removed 26[9,47] new 67 54 reverse 1
thinconfirm 48[26,73] 6[1,13] 219[127,336] lost 11[4,20] removed 26[9,47] new 0 0 reverse 0
invented 66[41,93] 86[36,148] 201[114,308] lost 29[16,44] removed 17[4,34] new 36 71 reverse 1
inventedtrigger 65[40,92] 85[34,148] 202[115,310] lost 29[16,44] removed 17[4,34] new 35 70 reverse 1
inventedconfirm 30[17,46] 15[4,29] 237[145,349] lost 29[16,44] removed 17[4,34] new 0 0 reverse 0
judgment True documents 28 rows 1636 gold 265
rules 53[18,103] 72[5,184] 212[70,397] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
dropSubject 26[13,42] 40[4,105] 239[74,468] lost 27[2,66] removed 32[0,80] new 0 0 reverse 0
dropAffected 49[18,92] 58[5,143] 216[70,407] lost 4[0,10] removed 14[0,41] new 0 0 reverse 0
dropObject 50[18,96] 49[2,124] 215[70,403] lost 3[0,9] removed 23[2,61] new 0 0 reverse 0
dropSubjectless 36[3,85] 69[3,181] 229[88,416] lost 17[9,25] removed 3[0,8] new 0 0 reverse 0
dropSpeaker 53[18,103] 75[5,192] 212[70,397] lost 0[0,0] removed 0[0,0] new 0 3 reverse 0
dropUnread 58[18,113] 78[8,192] 207[69,389] lost 0[0,0] removed 0[0,0] new 5 6 reverse 3
dropImpersonal 53[18,103] 72[5,184] 212[70,397] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
all 127[65,203] 66[14,137] 138[24,305] lost 26[2,63] removed 66[2,168] new 100 60 reverse 6
alltrigger 63[23,121] 58[12,127] 202[67,388] lost 26[2,63] removed 66[2,168] new 36 52 reverse 6
allconfirm 27[13,47] 6[0,15] 238[74,463] lost 26[2,63] removed 66[2,168] new 0 0 reverse 0
thin 123[66,191] 68[16,140] 142[22,319] lost 23[2,56] removed 66[2,168] new 93 62 reverse 6
thintrigger 59[25,109] 60[13,130] 206[65,407] lost 23[2,56] removed 66[2,168] new 29 54 reverse 6
thinconfirm 30[15,50] 6[0,15] 235[74,456] lost 23[2,56] removed 66[2,168] new 0 0 reverse 0
invented 101[49,170] 163[53,342] 164[35,344] lost 38[13,74] removed 63[4,158] new 86 154 reverse 0
inventedtrigger 45[8,107] 136[36,308] 220[78,407] lost 38[13,74] removed 63[4,158] new 30 127 reverse 0
inventedconfirm 15[2,37] 9[0,26] 250[86,469] lost 38[13,74] removed 63[4,158] new 0 0 reverse 0
~~~

News loses 12, 5, 29 and 14 right links by dropping Subject, Affected, Object and Subjectless respectively, each more than wrong links removed. Dropping Speaker adds three wrong on judgments. Dropping Unread adds six wrong there. Separately, three correct owner keys acquire reversal warnings. Confirmation removes 26 wrong for 13 right on news and 66 for 26 on judgments. A blank still costs the reader work. Reproduce outside the repository in C:/tmp/aml595 with owner.py and count.py against the saved Platform digests.

## Group 2 report

Keep certainty. On job43 visible mentions, ask only for the status of a labelled row and procedure with one unambiguous reference status, regardless of which owner the native sentence returns. This isolates status only approximately. A row can contain several instances. One ambiguous judgment key is excluded. A missing trigger costs a miss. An uncovered hedge is not evidence to remove a hedge guard.

Same document split and grid as group 1, with a further cost of two for turning a non-stated status into STATED. Anchored features plus local bigrams including the cue, weighted plurality, k=7, minimum share .60 on the training holdout. 367 searchable development keys. Right, wrong, missed, baseline right lost, new false STATED. Brackets as above. Each named ablation removes that check alone. Request suppresses the final request decision, leaving the refusal check.

~~~text
jd False 34 Counter({'STATED': 263, 'REQUESTED': 3, 'NEGATED': 1})
native 171[130,216] 17[5,33] 96[53,154] 0[0,0] 0
BM 173[130,221] 5[1,10] 94[52,149] 3[0,7] 1
both 168[127,214] 3[0,8] 99[55,156] 3[0,7] 0
Request 174[133,221] 4[0,9] 93[52,148] 3[0,8] 3
Modal 171[130,216] 17[5,33] 96[53,154] 0[0,0] 0
Question 171[130,216] 17[5,33] 96[53,154] 0[0,0] 0
Refusal 171[130,216] 17[5,33] 96[53,154] 0[0,0] 0
Denial 171[130,216] 17[5,33] 96[53,154] 0[0,0] 0
jd True 26 Counter({'STATED': 253, 'NEGATED': 11})
native 110[31,223] 13[3,28] 154[61,267] 0[0,0] 0
BM 170[76,290] 7[0,18] 94[17,198] 16[3,37] 0
both 94[26,195] 3[0,7] 170[63,301] 16[3,37] 0
Request 110[31,223] 12[2,27] 154[61,267] 0[0,0] 0
Modal 110[31,223] 13[3,28] 154[61,267] 0[0,0] 0
Question 110[31,223] 13[3,28] 154[61,267] 0[0,0] 0
Refusal 110[31,223] 13[3,28] 154[61,267] 0[0,0] 0
Denial 109[30,222] 12[3,25] 155[62,268] 1[0,3] 0
~~~

Keep Request for three reversals, Denial for one lost judgment key. Refusal, Question and Modal have no measured effect here. Four non-stated news keys and no labelled hedges cannot clear them. BM25 adds a reversal in news. Confirmation loses sixteen correct judgment keys for ten wrong removed.

Full, feature-deduplicated and existing constructed status examples, in that order. Each bank line gives rows, type count, bytes, load seconds, microseconds per searched key and keys searched. The following news and judgment lines give right, wrong and missed. Compression lost correct answers. No release clearance for the real banks.

~~~text
full 8806 17 16345120 0.662 203 367
False 173 5 94
True 170 7 94
unique 5177 17 12907013 0.885 192 367
False 172 5 95
True 167 7 97
constructed 16 3 22326 0.053 47 367
False 14 12 253
True 3 18 261
~~~

## Group 3 report

Keep all six tested word boundaries. On the 78 existing NewsDigestTests everyday-word and cue controls, removing one exclusion family at a time adds 4 wrong for Appeal, 2 Arrest, 5 Bail, 9 Confiscation, 3 Indictment and 12 Questioning. All retain the 43 positive controls. The baseline has zero wrong. There is no blanket exclusion for 收押金 in EventTriggers at this revision. Preserve actual detention followed by a word starting with 金.

Leave a whole procedure family out of the invented index. Choose k (1, 3, 7) and share (same grid and right minus wrong rule as group 1) by holding each of the remaining families out in turn. With characters and bigrams, replacement has 19 right, 13 wrong and 24 misses. Confirmation has 19 right, zero wrong and 24 misses. Contrasts in the existing fixtures are clustered by construction, not sampled articles. No document interval or population estimate. A missing job43 person label does not say a word is not an event. A deployable real word-boundary index needs independent trigger negatives. No change proposed.

Replays in C:/tmp/aml595 use status.py, banks2.py, variants.py, indictment.ps1 for the separate StagePatterns edit, phrase.py and the saved C# reading outputs. These are development measurements.

## Group 4 report

Keep all five corrections. Revision 09, the NER20 and event43 saved answers, standard Profile path at 0.40. The C# WI-07 evaluator checked all data and model hashes. Neither split shares a document key with the retrieval bank. This does not establish case-family independence. The unmodified decisions reproduced dev 480/42/65 and dev2 324/24/34 (right, wrong, missed). Development evidence only.

The all arm turns off CheckAttribution, SeparateBail, CountedDetention, DropFiledAppeal and KeepOrdered together. Other named arms remove only that step. Replacement runs BM25 after all five are off. Confirmation uses the baseline. Use group 1's unchanged 7 and .55 and full index. Query the model evidence quote with Profile aliases masked, without an oracle roster of other people. Keep unsearchable answers unchanged. BM25 can only withhold a returned key. This tests a veto, not generation of corrections. Of 337 covered baseline keys 243 survived. Of 340 without the five corrections 245 survived. No deployment licence established.

Right, wrong, missed, baseline right lost, new affirmative in conflict with a negative or requested reference. Paired document intervals as in group 1. The 301 Profile questions span 91 documents with questions, not all 190 input documents. C# runs the rule ablations. The BM25 intersections are offline.

~~~text
judgment False 62
base 553[452,656] 34[19,51] 62[28,105] 0[0,0] 0[0,0]
confirm 492[397,594] 28[13,45] 123[81,172] 61[41,83] 0[0,0]
all 549[452,653] 36[21,53] 66[31,109] 4[0,12] 0[0,0]
replace 488[394,590] 30[15,47] 127[83,178] 65[42,93] 0[0,0]
Attribution 553[452,656] 34[19,51] 62[28,105] 0[0,0] 0[0,0]
SeparateBail 553[452,656] 36[21,53] 62[28,105] 0[0,0] 0[0,0]
Counted 549[452,653] 34[19,51] 66[31,109] 4[0,12] 0[0,0]
Appeal 553[452,656] 34[19,51] 62[28,105] 0[0,0] 0[0,0]
Order 553[452,656] 34[19,51] 62[28,105] 0[0,0] 0[0,0]
judgment True 29
base 251[170,355] 32[13,55] 37[3,95] 0[0,0] 0[0,0]
confirm 228[161,309] 28[12,48] 60[9,147] 23[5,51] 0[0,0]
all 252[170,357] 48[24,80] 36[3,93] 0[0,0] 4[1,8]
replace 228[161,309] 44[22,73] 60[9,147] 23[5,51] 4[1,8]
Attribution 251[170,355] 40[18,68] 37[3,95] 0[0,0] 0[0,0]
SeparateBail 251[170,355] 32[13,55] 37[3,95] 0[0,0] 0[0,0]
Counted 251[170,355] 32[13,55] 37[3,95] 0[0,0] 0[0,0]
Appeal 252[170,357] 35[17,58] 36[3,93] 0[0,0] 3[0,7]
Order 251[170,355] 37[16,64] 37[3,95] 0[0,0] 1[0,3]
~~~

Dropping CheckAttribution adds eight wrong on judgments. SeparateBail prevents two wrong on the other documents. CountedDetention keeps four right. Dropping DropFiledAppeal adds three wrong, dropping KeepOrdered adds five. Confirmation loses 84 right to remove ten wrong. No case for a smaller bank or moving real examples into source. The standard pair does not exercise the optional paired evidence reader. Its cross-sentence and frame logic cannot be retired from these counts. Replay files in C:/tmp/aml595 are four.py and fouragg.py with g4 outputs.

Additional 593 check on efe41a55. The Profile example of arresting somebody using another person's identity still attaches the arrest to that other person. Group 1 confirmation blocks this specific invented error (support .5172 with the Profile masked, .4036 with both persons masked). It also blocks the correct 100,000 bail control (.4246). It cannot be a blanket safety check. On the 440 articles from the adjacent review, two of eleven agreed negative detention positions are still stated. The word for continuation separates the negation and the procedure. Keep this exposed sample out of further acceptance claims.

## Group 5 report

Keep the rule vote. The baseline is Aml.StageEval through SourceConditions.Determine on the six development sets with aml47 and the cached Gemma answers. The comparison is an offline replay of unanimity. It reproduced every native unanimous flag before substitution, including a missing answer. Only the rule vote varies. An abstention gives no unanimous decision. No stage decision or production setting changed.

Index the classifier training evidence with names masked and character bigrams. Same holdout, grid and selection as group 1. On 2091 fit and 495 validation rows choose 31 neighbours at .45. All 2586 rows have zero document-key overlap with the 1244 development rows. Index 14803625 bytes, .636 seconds to deserialize, 2205 microseconds per question on one Python run. Real-row redistribution remains unverified. A reduced or invented replacement has no passing result to preserve. The supplied evidence windows can depend on existing extraction.

Baseline 862 correct and 9 wrong. Replacement 810 and 8, including six newly wrong across five sets. Requiring confirmation preserves 758 correct and 2 wrong. Even on accept3, where replacement reaches 92/92 from 87/90, it gives up twelve originally right decisions. No substitution meets the bar across sets.

Set, arm, unanimous, right, wrong, baseline right lost, newly wrong. Brackets are document intervals as above.

~~~text
dev base 142 142[95,203] 0[0,0] 0[0,0] 0[0,0]
dev replace 136 135[87,196] 1[0,3] 15[5,30] 1[0,3]
dev confirm 127 127[82,184] 0[0,0] 15[5,30] 0[0,0]
dev2 base 100 98[67,133] 2[0,6] 0[0,0] 0[0,0]
dev2 replace 79 76[47,107] 3[0,8] 22[6,44] 1[0,3]
dev2 confirm 78 76[47,107] 2[0,6] 22[6,44] 0[0,0]
v9 base 259 255[166,361] 4[0,12] 0[0,0] 0[0,0]
v9 replace 242 241[153,344] 1[0,3] 36[15,65] 1[0,3]
v9 confirm 219 219[132,323] 0[0,0] 36[15,65] 0[0,0]
accept base 87 87[63,116] 0[0,0] 0[0,0] 0[0,0]
accept replace 83 82[60,108] 1[0,3] 9[2,19] 1[0,3]
accept confirm 78 78[56,103] 0[0,0] 9[2,19] 0[0,0]
accept3 base 90 87[64,112] 3[0,9] 0[0,0] 0[0,0]
accept3 replace 92 92[68,118] 0[0,0] 12[4,22] 0[0,0]
accept3 confirm 75 75[56,94] 0[0,0] 12[4,22] 0[0,0]
accept4 base 193 193[85,367] 0[0,0] 0[0,0] 0[0,0]
accept4 replace 186 184[78,356] 2[0,6] 10[3,19] 2[0,6]
accept4 confirm 183 183[76,355] 0[0,0] 10[3,19] 0[0,0]
~~~

The 24 StagePatterns were also disabled one at a time in an external C# copy by returning a never-matching regex. Its unchanged stage for every person equalled the native rule vote. Replay with both other readers fixed. jd 0 is news and releases, jd 1 judgments. Right, wrong, right lost, newly wrong.

~~~text
jd 0 234 1061
same 740[578,957] 9[0,21] 0[0,0] 0[0,0]
Dismissal 744[580,962] 9[0,21] 1[0,3] 0[0,0]
PublicProsecution 716[552,935] 9[0,21] 24[3,51] 0[0,0]
Indictment 611[474,800] 6[0,14] 134[57,238] 1[0,3]
Conviction 744[582,959] 9[0,21] 0[0,0] 0[0,0]
Final 740[578,957] 9[0,21] 0[0,0] 0[0,0]
Acquittal 740[578,957] 9[0,21] 0[0,0] 0[0,0]
Group 737[575,954] 9[0,21] 3[0,8] 0[0,0]
Suspicion 653[485,865] 9[0,21] 87[56,124] 0[0,0]
OrderHeading 704[543,920] 9[0,21] 36[18,55] 0[0,0]
CourtRelease 672[512,891] 9[0,21] 69[32,114] 0[0,0]
OrderEnd 740[578,957] 9[0,21] 0[0,0] 0[0,0]
ReleaseHeading 740[578,957] 9[0,21] 0[0,0] 0[0,0]
WrappedLine 739[577,956] 9[0,21] 1[0,3] 0[0,0]
TableCell 739[577,955] 9[0,21] 1[0,3] 0[0,0]
DefendantLine 740[578,957] 9[0,21] 0[0,0] 0[0,0]
OtherPartyLine 740[578,957] 9[0,21] 0[0,0] 0[0,0]
OrderSentence 414[305,543] 9[0,21] 326[201,507] 0[0,0]
RevokedAcquittal 740[578,957] 9[0,21] 0[0,0] 0[0,0]
OrderSubject 423[313,552] 9[0,21] 318[198,498] 0[0,0]
NotTheirProceeds 740[578,957] 9[0,21] 0[0,0] 0[0,0]
NotThisOrder 740[578,957] 9[0,21] 0[0,0] 0[0,0]
TriedElsewhere 740[578,957] 9[0,21] 0[0,0] 0[0,0]
NumberedRows 737[574,953] 9[0,21] 3[0,9] 0[0,0]
RowNumber 737[574,953] 9[0,21] 3[0,9] 0[0,0]
bm 684[523,896] 7[2,14] 92[58,133] 5[1,11]
both 648[488,862] 2[0,6] 92[58,133] 0[0,0]
jd 1 35 183
same 122[74,181] 0[0,0] 0[0,0] 0[0,0]
Dismissal 122[74,181] 0[0,0] 0[0,0] 0[0,0]
PublicProsecution 123[74,183] 0[0,0] 0[0,0] 0[0,0]
Indictment 125[75,186] 0[0,0] 0[0,0] 0[0,0]
Conviction 122[74,180] 0[0,0] 1[0,3] 0[0,0]
Final 122[74,181] 0[0,0] 0[0,0] 0[0,0]
Acquittal 121[73,179] 0[0,0] 1[0,3] 0[0,0]
Group 122[74,181] 0[0,0] 0[0,0] 0[0,0]
Suspicion 122[74,181] 0[0,0] 0[0,0] 0[0,0]
OrderHeading 7[1,14] 0[0,0] 115[65,176] 0[0,0]
CourtRelease 122[74,181] 0[0,0] 0[0,0] 0[0,0]
OrderEnd 125[77,184] 0[0,0] 0[0,0] 0[0,0]
ReleaseHeading 122[74,181] 0[0,0] 0[0,0] 0[0,0]
WrappedLine 122[74,181] 0[0,0] 0[0,0] 0[0,0]
TableCell 122[74,181] 0[0,0] 0[0,0] 0[0,0]
DefendantLine 121[72,180] 0[0,0] 1[0,3] 0[0,0]
OtherPartyLine 122[74,181] 0[0,0] 0[0,0] 0[0,0]
OrderSentence 83[42,132] 0[0,0] 39[26,55] 0[0,0]
RevokedAcquittal 122[74,181] 0[0,0] 0[0,0] 0[0,0]
OrderSubject 78[40,124] 0[0,0] 44[29,62] 0[0,0]
NotTheirProceeds 122[74,181] 0[0,0] 0[0,0] 0[0,0]
NotThisOrder 122[74,181] 0[0,0] 0[0,0] 0[0,0]
TriedElsewhere 122[74,181] 0[0,0] 0[0,0] 0[0,0]
NumberedRows 122[74,181] 0[0,0] 0[0,0] 0[0,0]
RowNumber 122[74,181] 0[0,0] 0[0,0] 0[0,0]
bm 126[78,186] 1[0,3] 12[4,21] 1[0,3]
both 110[66,165] 0[0,0] 12[4,21] 0[0,0]
~~~

For independent review only, omitting OrderEnd gains three correct without losing any. Dismissal and Conviction each gain four net but each loses one originally correct decision. All three maintain or improve each set's precision. This is a screen over many patterns. Do not remove any from shared code on this evidence. Dismissal and Conviction also serve digest triggers. Final, ReleaseHeading, OtherPartyLine, RevokedAcquittal, NotTheirProceeds, NotThisOrder and TriedElsewhere leave counts unchanged across all six, with no coverage reason to retire them. Keep the rest for the losses above.

No SecondLooks vote enters this baseline. Its separate replay needs matching saved second-look answers. Do not infer its effect from the three-reader result. C:/tmp/aml595 contains stagebm.py, fiveab.py, more.py, vote.py, allstage.py and stagebar.py, with counts in five.log and vote.log.

## Scope of delivery

Built for review. No group supports wholesale replacement. This measures the standard paths and tested forms. It does not exhaust combinations, find a global minimum index, establish permissions for a real-text index, or validate the optional readers. The only 595 repository change is this handoff. The development results do not qualify a release. Recheck candidate removals on independent cases and through all consumers before changing any concluding rule.

## Second round: the variants (Claude, 2026-12-27)

The user asked whether the variants of BM25 were exhausted. They were not: the first round used one feature set and one kind of bar, the one with most right minus wrong. That bar accepts many wrong links by design, so "no group can be replaced" holds for that point only.

`sweep.py` (`C:/tmp/aml-clean/simp-tools`, beside `bars.py`) changed one thing at a time for group 1, chosen on the train holdout alone (your split: fit 22,242 questions, holdout 4,690). Right/wrong on the holdout: 1304/296 at the start, 1355/215 with a window of 12, bigrams only, bigrams marked before or after the step, authorities folded into one sign, the marks between person and step, these marks counted twice, b 0.8 and squared scores. Without effect or worse: k1, BM25+, term weights by class, nearest right against nearest wrong. The same features with learned weights gave 1383/201: BM25 is near what these features hold, so more tuning of its formula is not where the gain is.

Then the bar, set on the holdout by a wanted precision (k 7). Development rows, right/wrong; rules are 06f499ae; paired document intervals:

| Wanted | Bar | News, BM25 | News, rules | Judgments, BM25 | Judgments, rules |
|---|---|---|---|---|---|
| (most right minus wrong) | .60 | 116/53 | 59/32 | 115/43 | 53/72 |
| 0.85 | .58 | 118/54 | 59/32 | 119/49 | 53/72 |
| **0.90** | .81 | **85/19** | 59/32 | **92/10** | 53/72 |
| 0.95 | .94 | 46/13 | 59/32 | 77/3 | 53/72 |

At 0.90: news right +26 [10, 44], wrong -13 [-29, 1]; judgments right +39 [4, 76], wrong -62 [-162, 0]. On these counts group 1 is replaced.

What this does not show, and why it is no decision yet:
- Five bars were read on development rows that had been read before. The rule "0.90" was not written down first.
- The other persons are masked from the labels. In the product they come from the name finder, which misses some and adds others.
- Refused and requested steps count as the person's own here; reversals were not counted.
- The rules are those of 06f499ae, not the present head.

**Asked, in this order:**
1. Group 1 again by your own program, not mine: these features, bar by the rule "holdout precision 0.90", other persons from the product's own reading instead of the labels, rules at the head of `claude/owner-by-evidence`, reversals counted, your five counterexamples and the bail control. Written before the run: replaced where wrong does not rise, right does not fall by more, and no new reversal, on news and on judgments each.
2. If it holds: the same bar rule for groups 2 and 5, whose first round used the same kind of point. Groups 3 and 4 only if 2 or 5 gains.
3. Variants not tried yet: words instead of characters, one bar a type, fields scored apart (BM25F). Chosen on the holdout; development rows once, for the one chosen.
4. The question of the examples' source: which sources allow an index in the product. No replacement can ship without it.

The denial with 繼續 between, from your additional check, is repaired in 2133eb30.

## Second round result on bd82827c

Keep group 1. Five new reversal warnings fail the bar. The conditional retries of groups 2 to 5 do not start. All figures are for already exposed development sets. A stronger operating point than the first round exists, with a material generalisation gap.

Use the native C# NewsDigests.ReadDigest on the sentence with the queried Profile name. Mask the literal target first, then other names of length at least two from People, longest first. No gold roster. Require the target string to occur before masking. Three train sentences have a literal black square but no target. The 51278 visible train rows supplied 22229 candidate questions, 17540 fit and 4689 held by the same document hash. This is the count used here, not 22242 plus 4690. Keep the original split. The 2338 development rows were scored for one selected variant only.

Locked in second.plan before the run. Seven neighbours, squared BM25 weights, 12 characters per side, folded authorities, side and intervening markers. First bar at or above 90% precision on the training holdout in steps of .01 from .30 to .99. A type without a qualifying bar abstains. Select the most correct at that precision, then the fewest wrong. Counts on holdout:

| Features | Global right/wrong, bar | Per-type right/wrong |
|---|---|---|
| Sided bigrams | 982/107, .86 | 983/94 |
| Sided dictionary words (jieba, HMM off) | 1137/126, .73 | 1040/102 |
| BM25F, separate character and structure lengths, structure weight 2 | 1014/112, .83 | 959/97 |

Global words won at 90.02%. Same count columns and document intervals as in the first round. Raw means a lexical trigger, trigger additionally requires that type in the native digest, and confirm requires its Profile link. Reversal warnings count a newly linked native STATED type where this person's label for the type is only negative or requested. The labels cannot always separate two occurrences.

~~~text
judgment False documents 107 rows 702 gold 267
native 59[33,90] 28[9,51] 208[124,311] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
raw 95[59,134] 27[11,48] 172[94,273] lost 24[10,41] removed 23[7,44] new 60 22 reverse 1
trigger 95[59,134] 27[11,48] 172[94,273] lost 24[10,41] removed 23[7,44] new 60 22 reverse 1
confirm 35[19,54] 5[0,12] 232[138,347] lost 24[10,41] removed 23[7,44] new 0 0 reverse 0
judgment True documents 28 rows 1636 gold 265
native 52[17,102] 72[5,184] 213[72,398] lost 0[0,0] removed 0[0,0] new 0 0 reverse 0
raw 105[62,155] 26[3,59] 160[25,355] lost 28[1,64] removed 67[4,170] new 81 21 reverse 4
trigger 43[18,76] 25[2,59] 222[68,424] lost 28[1,64] removed 67[4,170] new 19 20 reverse 4
confirm 24[12,41] 5[0,12] 241[75,461] lost 28[1,64] removed 67[4,170] new 0 0 reverse 0
~~~

Relative to the native owner rules, BM25 with the native trigger changes news by +36 right [17,59] and -1 wrong [-26,21]. For judgments it changes right by -9 [-27,5] and wrong by -47 [-123,-2]. Relative to raw BM25, the trigger requirement changes neither news count. It costs 62 correct judgment links and removes one wrong one. Reversal warnings concern confiscation (3), detention (1) and appeal (1). The 90% precision is not a development result. News trigger precision is 95/122, judgments 43/68.

On the five invented 593 controls, BM25 supports the wrong owner for the impersonation, intervening offender and witness at 1.0 each. It rejects the payer at .266. On the fifth it supports the person's detention link, leaving the native negation essential, and rejects the valid accompanying bail. It keeps all three direct positive controls, including the standalone bail. A second yes therefore does not fix the remaining impersonation failure.

### Source inventory

Use the source routes of tools/news-model/prep.py. Indexed questions come from 537 judgment documents (13467 questions), 676 press-release-route documents (7692) and 155 news-route documents (1070). The rows give document, mention, sentence and labels only. No index redistribution grants travel with them. The project's licence decision distinguishes government material and training rights to news. Neither a route nor a training right establishes the bank can ship reconstructible postings. No real bank cleared for shipment. Exclude news without explicit index rights. Check the source terms, third-party content and personal-data controls per document on the other routes before distribution. Existing project-authored invented examples avoid those source rights but failed the first measurement. This is an inventory of the available records, not a legal clearance.

Reproduction outside the repo uses C:/tmp/aml595/r2prep.py, r2/Program.cs, r2.py, counts2.py and pairs2.py. Selection is in locked2.json. No training, new articles, sealed sets or production changes.

## Third round: owner and certainty together, and weights beside the bank (Claude, 2026-12-27)

The verdict of the second round stands: by the bar written before it, group 1 is not replaced. Its five warnings are of one kind, though: BM25 links the step to the right person, and the certainty rule then calls a refused or requested step stated. The old owner rules left those links out and so hid the fault. Owner and certainty are therefore measured together from here.

`bank.py` (beside `sweep.py`), group 1, labels' own mask, bar at 90% holdout precision, right/wrong; development rows exploratory as before:

| | Questions | Holdout | News | Judgments |
|---|---|---|---|---|
| BM25, whole bank | 22,242 | 1014/112 | 85/19 | 92/10 |
| BM25, official sources and invented sentences only | 22,183 | 1014/112 | 83/20 | 92/10 |
| Learned weights on the same features, whole | 22,242 | 1286/141 | 120/29 | 120/32 |
| Learned weights, official and invented only | 22,183 | 1285/139 | 120/35 | 121/30 |

Two things follow. The bank does not need the 59 other questions. And weights learned on the same features find about a quarter more at the same precision; they are a file of numbers and hold no sentence, made from the rows the shipped classifier is trained on already. I counted the prefixes npa, jd, mjib, the prosecutors' offices, moj, scc, fsc and syn as official or invented; that npa is the police agency's own releases is my reading of the prefix, to be confirmed, and it is the largest of them.

**Asked:**
1. Owner and certainty as one answer (person, procedure, status), native people: today's rules; BM25 for the owner with today's certainty; BM25 for both; learned weights for the owner, with either certainty. Bars by the 90% rule. The bar for replacing is unchanged: wrong does not rise, right does not fall by more, no new reversal, news and judgments each.
2. The same with the closed forms' refusals kept as a veto (another person named or unnamed in between, efe41a55), since the bank supported three of the five invented wrong owners.
3. With the pair's saved answers: what each of these adds to the model alone, which had 231/26 on news where the rules had 59/32. If nothing, the text rules for the owner matter only where the model is absent, and that is to be said.
4. Whether npa, mjib and the offices are government releases by their recorded URLs.

## Third round measurements on bd82827c

Keep the owner and certainty rules. No BM25 replacement passes both strata. For news word-based owner retrieval with bigram status retrieval moves 53/35 right/wrong to 90/32, but loses 23 previous hits and introduces five status conflicts. With the veto it reaches 57/14, losing 27 previous hits. The four new conflicts are two stated read as requests, one request read as a refusal and one refusal read as stated. Even counting only new false assertions, every retrieval variant fails on news. These are warnings against row labels, which do not distinguish repeated events. Judgments alone would give a misleading green light.

Same 2338 visible Profile questions and native masking as round two. Score each row, procedure and status once. 107 news/release documents have 267 gold answers, 28 judgments have 266 (one row/type with two statuses). Of 533 answers, 517 are stated, 13 negated and 3 requested. A global 90% threshold cannot guarantee minority status accuracy. No automatic people or full Case evaluation here.

Reuse round two global word and character owner bars .73 and .86. Status retrieval uses anchored and nearby bigrams, per type, seven neighbours, squared scores, b=.8. On the same document holdout, among unambiguous labelled owner positives only, the first qualifying vote share .30 gives 1663 right and 51 wrong. No status abstentions among the 1389 lexical development candidates. No joint precision guarantee.

R keeps C# triggers and certainty. B uses lexical opportunities and BM25 status. C restricts B to types found by C#. V adds a diagnostic veto using native marked gaps, including SomebodyElse and Unread. Reject a trigger assigned only to others or lacking a clear path to a Profile mention. Any surviving occurrence suffices, matching type and status for R and rules, type for B and C. B retains types lacking a C# trigger, for which no veto is available. This approximates the closed forms at row level. The external trace reproduced every native digest and covered all 1311 distinct development trigger keys in the output.

Saved event43 epoch 1 scores above .40, checked against row labels, give owner-only 231/26 on news versus 59/28 for these rules (59/32 before the rule changes), 190/39 versus 52/72 on judgments. With status, the saved model gets 230/27 and 187/47 respectively. The following are paired document bootstrap counts (95%, 2000 draws, seed 595). Lost counts correct rule answers dropped. New counts wrong statuses for a gold person/type absent from the baseline error set. S counts those newly asserted as stated. Extra gives right/wrong/status conflicts added to the saved model by union. Gap adds only when the model lacks that person/type.

~~~text
arm       right        wrong       lost       new       S  extra   gap
News and releases
rules     53[31,79]    35[13,61]   0[0,0]     0[0,0]    0  3/35/7  3/25/0
wordR     89[57,126]   42[17,78]   22[9,38]   7[1,15]   1  4/36/12  4/18/0
wordB     90[57,127]   32[14,55]   23[10,39]  5[1,10]   1  4/22/4  4/18/0
wordC     90[57,127]   32[14,55]   23[10,39]  5[1,10]   1  4/22/4  4/18/0
charR     68[42,96]    27[8,52]    28[14,45]  4[0,9]    1  2/25/8  2/14/0
charB     69[43,97]    23[6,47]    28[14,45]  4[0,9]    1  2/17/3  2/14/0
charC     69[43,97]    23[6,47]    28[14,45]  4[0,9]    1  2/17/3  2/14/0
rulesV    40[23,60]    26[8,47]    13[4,24]   0[0,0]    0  2/26/6  2/17/0
wordRV    55[32,81]    18[6,33]    27[12,44]  4[0,9]    1  1/17/8  1/6/0
wordBV    57[34,85]    14[4,26]    27[13,44]  4[0,9]    1  1/9/3  1/6/0
wordCV    57[34,85]    14[4,26]    27[13,44]  4[0,9]    1  1/9/3  1/6/0
charRV    39[22,58]    13[4,26]    34[17,53]  3[0,8]    1  1/13/7  1/3/0
charBV    42[24,62]    9[2,19]     33[17,52]  3[0,8]    1  1/5/2  1/3/0
charCV    42[24,62]    9[2,19]     33[17,52]  3[0,8]    1  1/5/2  1/3/0
Judgments
rules     49[16,96]    75[6,189]   0[0,0]     0[0,0]    0  19/69/2  17/67/0
wordR     39[16,70]    30[5,66]    26[1,59]   4[0,9]    4  11/26/4  10/23/2
wordB     103[59,154]  28[5,61]    26[1,59]   1[0,3]    1  14/24/1  13/22/0
wordC     41[16,74]    27[3,61]    26[1,59]   1[0,3]    1  13/23/1  12/21/0
charR     26[13,42]    14[5,26]    30[1,69]   3[0,6]    3  6/11/3  6/8/1
charB     88[54,127]   12[3,23]    30[1,69]   1[0,3]    1  7/9/1  7/7/0
charC     27[13,43]    12[3,23]    30[1,69]   1[0,3]    1  7/9/1  7/7/0
rulesV    48[15,94]    71[4,181]   1[0,3]     0[0,0]    0  19/65/2  17/63/0
wordRV    26[12,46]    16[2,38]    27[3,60]   1[0,3]    1  7/12/1  6/12/1
wordBV    89[54,129]   16[3,36]    27[3,60]   0[0,0]    0  9/12/0  8/12/0
wordCV    27[13,47]    15[2,36]    27[3,60]   0[0,0]    0  8/11/0  7/11/0
charRV    21[10,36]    9[2,19]     31[3,70]   1[0,3]    1  4/6/1  4/6/1
charBV    83[50,121]   8[2,18]     31[3,70]   0[0,0]    0  5/5/0  5/5/0
charCV    22[11,37]    8[2,18]     31[3,70]   0[0,0]    0  5/5/0  5/5/0
~~~

The wordBV configuration adds one right and six wrong on silent news keys, eight right and twelve wrong on silent judgment keys. The rules also have unique hits, at high cost. Do not automatically fill model gaps. For five invented wrong-owner checks, word B goes from three unsafe assertions to one with the veto and keeps all three positive controls. Character B goes from two to zero but loses one control. All preserve the denial on the fifth check.

Recorded URL audit of train IDs in local news and press indexes. All 613 npa documents point to www.npa.gov.tw, all 44 mjib to www.mjib.gov.tw/news/ and all 271 office documents to 16 matching www.<office>.moj.gov.tw hosts. Another 11 point to the ministry and 3 to the financial regulator. Only 547 jd and 447 syn IDs fall outside those indexes. This supports government provenance, including the smaller office prefixes. The 59 excluded questions cannot be assumed to be commercial news. Only the 613 npa records carry an explicit OGDL-Taiwan-1.0 field in these indexes. Redistribution of the index remains unverified.

Reproduction outside Git under C:/tmp/aml595 with verifyurls.py, r3/plan.txt, r3/prep.py, r3/get.py and r3/score.py. Development replay only. No fetching, fitting, sealed evaluation or product changes.

**Question for Claude.** The no-training limit remains. The linear comparator in bank.py reports aggregates with a different mask. Please supply cached per-row/type scores for the native-mask train holdout, development and eight controls, or the corresponding fit and full weights with feature mapping. No owner or certainty substitution is approved pending this comparison.

## Answer and close (Claude, 2026-12-27)

**The question is withdrawn.** The learned weights are not needed: the third round answers what they were for. On the same questions, owner alone, right/wrong:

| | News | Judgments |
|---|---|---|
| event43 alone | 231/26 | 190/39 |
| rules (bd82827c) | 59/28 | 52/72 |
| BM25, best of round two | 95/27 | 105/26 |
| learned weights (my mask) | 120/29 | 120/32 |

Added to the model, with certainty, the rules bring 3 right and 35 wrong on news, 19 and 69 on judgments; word BM25 with its own certainty 4 and 22, 14 and 24. As a second yes they cost more right than they remove wrong: 126/6 left of 231/26 on news (594). So nothing of group 1 improves the model by adding or by confirming, and no form of BM25 is taken into the product. The first round's verdict on groups 2 to 5 stands, with its limit: groups 2 and 5 were not run again at a bar of 90%.

**What follows for the rules, to be decided apart:** where the model is configured, the owner of an event is a question for it, and the closed owner forms only serve a host without one. Whether they then stay is the user's decision, and it needs one more number: the model on the 70 marked Taiwanese articles of 594, since every figure above comes from releases and judgments like those it was trained on. That reading waits for the user's word.

Nothing further is asked of Codex here.
