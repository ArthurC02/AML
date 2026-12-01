# 063 Which values are compared that are not values

## Goal

The system now concludes MATCH and NO_MATCH on compared fields, so a value that is not a value has become
dangerous: the review of handoff 060 built wrong MATCHes from a masked number (`****` against `????`), a blank type
equal to a blank type, and a number made only of punctuation. None was a fault of the decision logic; each was a
field that entered a comparison without being a real value. The check for that is scattered: some fields have one,
some do not. This handoff asks for the inventory of every compared field, so that one handoff can close them all.

Priority (user, 2026-12-01): the effort goes into concluding MATCH and NO_MATCH correctly. A wrong NO_MATCH closes a
Case nobody reads again, so it weighs most.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `ready`.

## Scope

- Read: the repository at the commit of the doorbell, and Copilot's branch of handoff 060 when it is rebuilt (the
  doorbell or a later one names it); where 060's return already fixes a case, say "fixed by 060" and do not count
  it.
- Run: probes in a temporary worktree of your own, removed afterwards.
- Write: this file, under Result, only. Invented values only (house example 張文華 / Chang Wen-hua); nothing from
  `samples/`.

## Rules

1. **The fields.** For each field that can move an identity decision: name (Chinese, romanised, aliases), date of
   birth, date of death, gender, nationality or citizenship, document (number, type, issuing country), the stated
   age, birth date and gender read from attached text, the dated role or event, the account opening date: where it
   is read (`Infra/Txt`, `Infra/Html`, `Infra/Excel`, the page path), where it is normalised, where it is compared,
   and which decision it can produce (a validated NO_MATCH code, the direct MATCH, a block of the direct MATCH).
2. **Not a value.** For each field, try the inputs that are not a value and report what the product makes of each,
   through the reader and through a record built directly: empty; white space; a placeholder (`N/A`, `NA`, `-`,
   `--`, `無`, `不詳`, `未提供`, `UNKNOWN`, `NULL`, `0`, `00000000`, `1900-01-01`, `0001-01-01`, `9999-12-31`); a
   masked value (`*`, `?`, `○`, `Ｏ`, `X`, `x`, U+FFFD, partly masked); punctuation only; one repeated character; a
   value of another field in this field (a date in the number column); a full-width or mixed-width form; a value
   with a leading or trailing label (`ID: A123456789`); two values in one cell; a date that does not exist
   (`1980-02-30`), a year alone, a year of two digits, a year in the Republic of China calendar read as Gregorian
   and the reverse, a date in the future, a birth date after the death date; a gender given as a title or a word
   the reader maps (`先生`, `M`, `Male`, `F`, `女性`, `1`, `2`) and one it should not map.
3. **Report only what decides wrongly or could.** A finding is an input for which a non-value (a) agrees and
   supports or concludes a MATCH, (b) differs and concludes or supports a NO_MATCH, or (c) hides a real conflict
   (the field is treated as missing although the other side's value would conflict with a real reading). Each with
   file:line, the input, what the product does, and the decision it reaches. Most severe first: a wrong NO_MATCH,
   then a wrong MATCH, then a hidden conflict.
4. **Recorded as uncertain.** List every place where a difference between the customer and the list person, or
   between the list person and the attached text, is recorded with a status or direction other than conflict
   (`Uncertain`, `Neutral`, `Partial`), with the code it carries and what it can and cannot block today. No
   judgement asked: the list, so that the requester and the user can say which are strong.
5. **Variant characters.** `NameComparison`'s fold table against the pairs a Taiwanese name commonly shows (傑/杰,
   峯/峰, 羣/群, 秀/琇 is not one, 黄/黃, 温/溫, 涂/凃, 鍾/鐘 is not one by household registration, 台/臺, 裏/裡, 麵/麪 …):
   which common variant pairs the table lacks, and which pairs it folds that are different names. From the table
   and general knowledge; say what the source of each claim is.
6. For rules 2 and 3 give counts at the end: fields checked, inputs tried, findings by severity.

## Tests

None.

## Acceptance

| Check | Expected |
|---|---|
| `git diff --stat` of the built commit | this file only |
| Result | rules 1 to 6 answered; every finding with file:line and a reproduced input |
| Five findings picked by the requester | reproduce |

## Questions

None.

## Result

(Antigravity writes here.)
