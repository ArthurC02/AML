"""100's short approval card and the isolated costs of its stated principles."""
from dataclasses import dataclass
from math import ceil, exp, lgamma, log, log1p
import re

from scorecard_math import FIELDS, Scorecard, _logit, _round

_GAP = re.compile(r"(?:partial|full)-gap-([0-9]+)\Z")
_NEGATIVES = {
    "near-name": ("The names differ by one edit or have the same reading in the same script.", "name", "OneError"),
    "native-name": ("The native-script spellings differ under the same romanised name.", "name", "NativeConflict"),
    "title-gender": ("The honorific indicates the other gender and the Profile has no stated gender.", "title-gender", "different"),
    "office-age": ("The office or reported event occurred before the customer turned 18.", "role-age", "different"),
    "birth-outside": ("A comparable birth year differs by more than two years on an open identity comparison.", "birth", None),
    "document-different": ("Comparable documents of the same type and issuing country have different numbers.", "document", "different"),
    "country-different": ("The Profile country differs from both the stated nationality and the residence.", "country", "different"),
}


def _binomial_tail(n, k, p):
    if k == 0 or p == 1:
        return 1.
    if p == 0:
        return 0.
    if k <= n * p:
        return max(0., 1 - _binomial_tail(n, n - k + 1, 1 - p))
    term = 1.
    total = 1.
    for j in range(k, n):
        term *= (n - j) / (j + 1) * p / (1 - p)
        total += term
        if term <= total * 1e-16:
            break
    return min(1., exp(lgamma(n + 1) - lgamma(k + 1) - lgamma(n - k + 1)
                       + k * log(p) + (n - k) * log1p(-p)) * total)


def _lower(k, n):
    """Lower endpoint of the 97.5% two-sided marginal exact interval from 095."""
    if not k:
        return 0.
    low, high = 0., 1.
    for _ in range(52):
        mid = (low + high) / 2
        if _binomial_tail(n, k, mid) < .0125:
            low = mid
        else:
            high = mid
    return low


def _gap(level):
    match = _GAP.fullmatch(level)
    return int(match[1]) if match else None


def _tolerated(row):
    approval = row["approval"]
    if approval["birthOutsideTolerance"] or approval["birthPath"] in ("calendar", "mixed-evidence"):
        return False
    if approval["birthPath"] == "within-tolerance":
        return True
    # A direct decision may override the path label. Inspect its dated evidence
    # because it is still a peer in the free model's cardinality normalisation.
    sources = approval["birthSources"]
    return (bool(sources) and _gap(row["levels"][0]) in (1, 2) and
            not any(d["outsideTolerance"] for d in sources))


def _outside_group(field):
    # Collapse only the prespecified event, with the complement as one bin.
    # The observed denominator is conditional on a comparable birth date.
    totals = field["sameObserved"], field["differentObserved"]
    selected = [counts for level, counts in field["raw"].items() if (_gap(level) or 0) > 2]
    same = sum(v[0] for v in selected)
    different = sum(v[1] for v in selected)
    p = (same + .5) / (totals[0] + 1)
    q = (different + .5) / (totals[1] + 1)
    dlow = _lower(different, totals[1])
    upper = (1 - _lower(totals[0] - same, totals[0])) / dlow if dlow else None
    uhigh = 1 - _lower(totals[1] - different, totals[1])
    lower = _lower(same, totals[0]) / uhigh if uhigh else 0.
    return dict(same=same, different=different, sameRate=p, differentRate=q, rawRatio=p / q,
                ratio=p / q if upper is not None and upper < 1 and p < q else 1.,
                intervalLow=lower, intervalHigh=upper, sameObserved=totals[0], differentObserved=totals[1])


@dataclass(frozen=True, slots=True)
class ApprovalScore:
    total: int
    items: tuple
    negatives: tuple
    eligible: bool
    birth_path: str | None

    def clears(self, threshold):
        return self.eligible and self.total <= threshold


class ApprovalCard:
    def __init__(self, rates):
        self.free = Scorecard(rates)
        self.scale = self.free.scale
        self._rates = {}
        self.items = {}
        for field, sample in zip(FIELDS, rates["independent"], strict=True):
            for g in sample["groups"]:
                (level,) = g["levels"]
                ci = g.get("interval", {})
                self._rates[field, level] = dict(same=g["same"], different=g["different"],
                    sameRate=g["sameRate"], differentRate=g["differentRate"], ratio=g["ratio"],
                    rawRatio=ci.get("rawRatio"), intervalLow=ci.get("low"), intervalHigh=ci.get("high"),
                    sameObserved=sample["sameObserved"], differentObserved=sample["differentObserved"])
        self._rates["birth", "outside"] = _outside_group(rates["independent"][0])
        for item, (sentence, field, level) in _NEGATIVES.items():
            levels = ("OneError", "SameReading") if item == "near-name" else (level or "outside",)
            weights = {label: self._points(field, label, negative=True) for label in levels}
            self.items[item] = dict(sentence=sentence, points=weights,
                rates={label: self._rates.get((field, label)) for label in levels},
                source="095 corrected level rates" if item != "birth-outside" else
                "binary outside-tolerance event over comparable dates; training counts include open and conclusive pairs")
        birth = {k: self._positive("birth", k, default)
                 for k, default in (("day-agree", 25), ("month-agree", 15), ("year-agree", 8))}
        self.items.update({
            "document-agree": dict(sentence="Comparable document numbers agree.", points={"agree":self._positive("document","agree",40)},
                                   source="095 measured document agreement; product evidence required"),
            "birth-support": dict(sentence="The birth dates agree at the available precision or fall within the two-year tolerance.",
                                  points={**birth, "within-tolerance":10},
                                  source="095 day/month/year; tolerance uses proposed +8 rounded to +10. Stated text uses actual source-adjusted support."),
            "address-support": dict(sentence="The product identifies a compatible-period address agreement.",
                                    points={"district":5, "house-number":15}, source="product precision-specific support; no matching timed-address rate"),
            "association-support": dict(sentence="The product identifies a supported employment, company or relationship association.",
                                         points={"supported":15}, source="product-supported association; broad title agreement is insufficient"),
        })
        self._restriction_models = {}

    def _points(self, field, level, *, negative):
        ratio = self._rates.get((field, level), {}).get("ratio", 1.)
        if (negative and ratio >= 1) or (not negative and ratio <= 1):
            return 0
        return _round(self.scale * log(ratio), 5)

    def _positive(self, field, level, proposed):
        return self._points(field, level, negative=False) or _round(proposed, 5)

    def thresholds(self, share=.05):
        """Largest attainable multiple of five strictly below the log-odds cut."""
        return {scope: 5 * (ceil(self.scale * (_logit(cut) - _logit(share)) / 5) - 1)
                for scope, cut in (("Other", .01), ("Sanction", .001))}

    def score(self, row):
        a = row["approval"]
        levels = dict(zip(FIELDS, row["levels"], strict=True))
        terms = {}

        def add(fact, key, points):
            # One term per fact. At equal magnitude the supportive reading wins.
            if points and (fact not in terms or (abs(points), points) > (abs(terms[fact][1]), terms[fact][1])):
                terms[fact] = (key, points)

        path = a["birthPath"]
        outside = bool(a["birthOutsideTolerance"] and a["birthYearGapOverTwo"])
        birth_downgrade = (outside and path == "downgraded-conflict" and
                           a["hardConflict"] in ("FULL_DOB_CONFLICT", "DOB_CONFLICT", "STATED_DOB_CONFLICT") and
                           "SOURCE_QUALITY_DOWNGRADE" in a["reasonCodes"])
        outside = outside and (path in ("context-review", "notes-review", "structured-review",
                                        "news-review", "multiple-review") or birth_downgrade)
        protected = (a["entity"] or path in ("calendar", "mixed-evidence", "pending-conflict", "entity-review") or
                     (a["held"] or a["hardConflict"] or "SOURCE_QUALITY_DOWNGRADE" in a["reasonCodes"]) and not birth_downgrade)
        if row["direct"] != "REVIEW" or protected:
            return ApprovalScore(0, (), (), False, path)
        for key, (_, field, trigger) in _NEGATIVES.items():
            level = levels[field]
            if key == "birth-outside":
                if not outside:
                    continue
                level = "outside"
            elif key == "near-name":
                if level not in ("OneError", "SameReading"):
                    continue
            elif level != trigger:
                continue
            if key == "title-gender" and levels["gender"] != "missing":
                continue
            fact = {"role-age":"birth", "title-gender":"gender"}.get(field, field)
            add(fact, key, self._points(field, level, negative=True))

        tolerance = _tolerated(row)
        saw_tolerance = False
        for support in a["support"]:
            code, group, value = support["code"], support["group"], support["points"]
            if value <= 0:
                continue
            if group == "Document" and code in ("UNIQUE_IDENTIFIER_AGREEMENT", "document-agree"):
                points = self._positive("document", "agree", 40) * value / 40 if levels["document"] == "agree" else value
                add("document", "document-agree", _round(points, 5))
            elif group == "DateOfBirth":
                if code == "DOB_AGREES_WITHIN_TOLERANCE":
                    saw_tolerance = True
                    add("birth", "birth-support", _round(value, 5))
                    continue
                match = {"SCORE_DOB_DAY":("day-agree",25), "SCORE_DOB_MONTH":("month-agree",15),
                         "SCORE_DOB_YEAR":("year-agree",8), "birth-year-agree":("year-agree",8)}.get(code)
                if match is not None:
                    level, proposed = match
                    points = self._positive("birth", level, proposed) * value / proposed
                    add("birth", "birth-support", _round(points, 5))
            elif group == "StatedBirthDate" and code == "NEWS_BIRTH_DATE_AGREES":
                add("birth", "birth-support", _round(value, 5))
            elif group == "Address" and code == "SCORE_ADDRESS":
                add("address", "address-support", _round(value, 5))
            elif group in ("Employment", "CompanyAssociation", "Relationship") and code == "SCORE_ASSOCIATION":
                add("association", "association-support", _round(value, 5))
        if tolerance and not saw_tolerance:
            add("birth", "birth-support", 10)
        items = tuple(sorted(terms.values()))
        negatives = tuple(k for k, v in items if v < 0)
        eligible = len(negatives) >= 2 and not row["mediumSupport"]
        return ApprovalScore(sum(v for _, v in items), items, negatives, eligible, path)

    def principle_scores(self, mass, rows, held=()):
        """Each single change and the joint change, with the other 098 semantics intact."""
        principles = ("address-difference", "employer-difference", "location-difference", "birth-tolerance",
                      "gender-agreement", "nationality-agreement", "name-agreement", "missing")
        result = {}
        for label in (*principles, "all"):
            active = set(principles) if label == "all" else {label}
            model = self._restriction_models.get(label)
            if model is None:
                # Exported odds for the synthetic tolerance level merely implement
                # the rule's additive +8 on the existing log scale. No positive
                # likelihood was estimated for one/two-year discrepancies.
                model = object.__new__(Scorecard)
                model.scale = self.scale
                model._ratios = dict(self.free._ratios)
                model.weights = dict(self.free.weights)
                if "birth-tolerance" in active:
                    key = "birth=rule-tolerance"
                    model._ratios[key] = exp(8 / self.scale)
                    model.weights[key] = 8.
                self._restriction_models[label] = model
            inputs = []
            for row in rows:
                levels = list(row["levels"])
                if "address-difference" in active and levels[4] in ("conflict","different"):
                    levels[4] = "rule-neutral"
                if "employer-difference" in active and (levels[5] == "different" or levels[5].endswith("conflict")):
                    levels[5] = "rule-neutral"
                if "location-difference" in active and levels[2] == "different":
                    levels[2] = "rule-neutral"
                if "birth-tolerance" in active and _tolerated(row):
                    levels[0] = "rule-tolerance"
                if "gender-agreement" in active:
                    for j in (1, 8):
                        if levels[j] == "agree":
                            levels[j] = "rule-neutral"
                if "nationality-agreement" in active and levels[2] == "agree":
                    levels[2] = "rule-neutral"
                if "name-agreement" in active and levels[9] == "SameName":
                    levels[9] = "rule-neutral"
                inputs.append(dict(row, levels=levels))
            result[label] = model.case(mass, inputs, held)
        return result
def selfcheck():
    import json
    from pathlib import Path
    from zipfile import ZipFile

    with ZipFile(Path(__file__).with_name("SCORE-ITEMS-COUNTS.zip")) as archive:
        rates = json.loads(archive.read("reg.json"))["results"]["rates"]
    card = ApprovalCard(rates)
    assert len(card.items) == 11 and card.thresholds() == {"Sanction": -20, "Other": -10}
    counts = card.items["birth-outside"]["rates"]["outside"]
    assert (counts["same"], counts["different"]) == (10, 7996)
    assert card.items["birth-outside"]["points"]["outside"] == -30
    assert card.items["country-different"]["points"]["different"] == 0

    def candidate(path="context-review", **fields):
        a = dict(birthPath=path, birthOutsideTolerance=True, birthYearGapOverTwo=True,
                 birthSources=[], hardConflict=None, reasonCodes=[], held=False, entity=False, support=[])
        levels = [fields.get(k, "missing") for k in FIELDS]
        return dict(levels=levels, direct="REVIEW", approval=a, mediumSupport=False)
    def update(row, **metadata):
        return dict(row, approval=dict(row["approval"], **metadata))

    near = candidate(birth="partial-gap-3", name="OneError")
    assert card.score(near).items == (("birth-outside", -30), ("near-name", -10))
    assert card.score(near).clears(-40) and not card.score(near).clears(-45)
    for excluded in (dict(near, direct="NO_MATCH"), update(near, entity=True),
                     update(near, birthPath="mixed-evidence"), update(near, birthPath="calendar"),
                     update(near, birthPath="pending-conflict"),
                     update(near, birthPath="downgraded-conflict", held=True, hardConflict="NATIONAL_ID_CONFLICT",
                            reasonCodes=["SOURCE_QUALITY_DOWNGRADE"])):
        assert not card.score(excluded).items
    assert card.score(update(near, birthPath="downgraded-conflict", held=True, hardConflict="FULL_DOB_CONFLICT",
                             reasonCodes=["SOURCE_QUALITY_DOWNGRADE"])).clears(-40)
    assert not card.score(dict(near, mediumSupport=True)).eligible
    alone = candidate(**{"name":"OneError", "birth":"partial-gap-3", "role-age":"different"})
    assert card.score(alone).negatives == ("near-name", "office-age")
    assert card.score(update(near, birthYearGapOverTwo=False)).negatives == ("near-name",)

    two = candidate(birth="full-gap-2", name="OneError", address="conflict", work="title-conflict")
    two = update(two, birthYearGapOverTwo=False)
    assert not card.score(two).eligible and not _tolerated(two)
    compatible = update(two, birthPath="within-tolerance", birthOutsideTolerance=False)
    assert card.score(compatible).items == (("birth-support", 10), ("near-name", -10))
    assert "birth=rule-tolerance" in dict(card.principle_scores([1, .05], [compatible])["birth-tolerance"][0].items)
    assert "birth=rule-tolerance" not in dict(card.principle_scores([1, .05], [two])["birth-tolerance"][0].items)
    untimed = candidate(path="missing", address="agree", work="title-agree")
    untimed = update(untimed, birthOutsideTolerance=False, birthYearGapOverTwo=False)
    assert not card.score(untimed).items
    supported = update(untimed, support=[dict(group="Address", code="SCORE_ADDRESS", points=5),
                                          dict(group="Employment", code="SCORE_ASSOCIATION", points=15)])
    assert card.score(supported).items == (("address-support", 5), ("association-support", 15))
    document = candidate(path="missing", document="agree")
    document = update(document, birthOutsideTolerance=False, birthYearGapOverTwo=False,
                      support=[dict(group="Document", code="document-agree", points=40)])
    assert card.score(document).items == (("document-agree", 35),)


if __name__ == "__main__":
    selfcheck()
