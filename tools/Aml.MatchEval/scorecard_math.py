"""Additive log-odds scorecard for the 095 cardinality model.

For name likelihood ratios s[i] and non-name evidence products v[i], let
w[i] = s[i] * v[i]. Write e[k](x) for the elementary symmetric polynomial
of degree k in x (e[0]=1), and a[k] = mass[k]/e[k](s). Only k <= number
of candidates is feasible. The exact marginal odds for candidate i are

    w[i] * sum_k a[k+1]*e[k](w excluding i) / sum_k a[k]*e[k](w excluding i).

The scale is 25 / ln(LR for full-date agreement). The candidate gets points
for ln(w[i]), including its name once. Its offset is the log of the remaining
ratio on the same scale. The offset includes list/cardinality prior, name
normalisation and competing candidates. In the singleton case it subtracts
the name weight already used to normalise selection. The local sum must be
strictly below scale*logit(cut) - offset. Only item points are rounded.

Held items are excluded from every candidate before selecting the stronger
birth/role or gender/title term. Offsets are recomputed with the same prior
mass. Observed product support remains available to the optional MEDIUM guard.
"""
from dataclasses import dataclass
from itertools import product
from math import ceil, exp, floor, fsum, isclose, isfinite, log, log1p


FIELDS = ("birth", "gender", "country", "document", "address", "work", "other",
          "role-age", "title-gender", "name")
CUTS = (.01, .001, .0001)


def _round(points, step):
    if step == 0:
        return points
    if step not in (1, 5):
        raise ValueError("point rounding must be 0, 1 or 5")
    scaled = points / step
    return step * (floor(scaled + .5) if scaled >= 0 else ceil(scaled - .5))


def _disagrees(level):
    return level != "calendar-gap-11" and (
        "gap-" in level or level.endswith("conflict") or
        level in ("different", "within-year-different", "NativeConflict", "OneError",
                  "ShortTwoErrors", "TwoErrors", "SameReading"))


def _logit(p):
    if not 0 < p < 1:
        raise ValueError("an operating cut must be between zero and one")
    return log(p) - log1p(-p)


def _logistic(x):
    if x >= 0:
        return 1 / (1 + exp(-x))
    e = exp(x)
    return e / (1 + e)


@dataclass(frozen=True, slots=True)
class Arm:
    cut: float
    step: int
    two: bool
    name_guard: bool
    medium: bool
    strict: bool
    original_guard: bool = False

    @property
    def key(self):
        key = (f"L{self.cut:g}/P{self.step}/two{int(self.two)}/name{int(self.name_guard)}"
               f"/medium{int(self.medium)}/strict{int(self.strict)}")
        return key + "/model-guard" if self.original_guard else key

    def effective_cut(self, sanction):
        return self.cut / 10 if self.strict and sanction else self.cut


def arms():
    factorial = [Arm(*args) for args in product(CUTS, (1, 5), (False, True), (False, True),
                                               (False, True), (False, True))]
    parity = [Arm(cut, step, True, True, False, False, original_guard=True)
              for cut, step in product(CUTS, (1, 5))]
    return factorial + parity


@dataclass(frozen=True, slots=True)
class CandidateScore:
    scale: float
    exact_offset: float
    items: tuple
    model_lower: bool
    comparable: bool
    medium: bool
    _totals: dict
    _probabilities: dict
    _negative: dict
    _by_step: dict

    @property
    def negative_count(self):
        return self._negative[0]

    def points(self, step=0):
        """Local evidence sum, before the candidate-specific offset."""
        return self._totals[step]

    def offset(self, step=0):
        return self.exact_offset

    def probability(self, step=0):
        return self._probabilities[step]

    def item_points(self, step=0):
        return self._by_step[step]

    def threshold(self, cut, step=0):
        """Exclusive upper limit for the local point sum."""
        return self.scale * _logit(cut) - self.exact_offset

    def eligible(self, arm):
        if arm.original_guard:
            return self.model_lower
        return (self._negative[arm.step] >= (2 if arm.two else 1)
                and (not arm.name_guard or self.comparable)
                and (not arm.medium or not self.medium))

    def clears(self, arm, sanction=False):
        return self.eligible(arm) and self._probabilities[arm.step] < arm.effective_cut(sanction)


def _extend(coefficients, value):
    return [1.0, *(coefficients[k] + value * coefficients[k - 1]
                    for k in range(1, len(coefficients)))]


def _offsets(mass, names, evidence):
    """Compute each leave-one-out polynomial without subtracting close terms."""
    n = len(names)
    if not n:
        return []
    if len(mass) < 2 or any(not isfinite(x) or x < 0 for x in mass) or mass[0] <= 0:
        raise ValueError("invalid 095 prior mass")
    degree = min(n, len(mass) - 1)
    if not any(mass[1:degree + 1]):
        raise ValueError("no feasible nonempty candidate subset")
    one = [1.0] + [0.0] * degree
    normalizers = one
    prefix = [one]
    combined = [s * v for s, v in zip(names, evidence, strict=True)]
    for name, weight in zip(names, combined, strict=True):
        normalizers = _extend(normalizers, name)
        prefix.append(_extend(prefix[-1], weight))
    factors = [mass[k] / normalizers[k] for k in range(degree + 1)]
    offsets = [0.0] * n
    suffix = one
    for i in range(n - 1, -1, -1):
        others = [fsum(prefix[i][j] * suffix[k - j] for j in range(k + 1))
                  for k in range(degree + 1)]
        numerator = fsum(a * b for a, b in zip(factors[1:], others))
        denominator = fsum(a * b for a, b in zip(factors, others, strict=True))
        offsets[i] = log(numerator) - log(denominator)
        suffix = _extend(suffix, combined[i])
    return offsets


class Scorecard:
    def __init__(self, rates):
        if not rates.get("corrected"):
            raise ValueError("098 requires corrected 095 level rates")
        self._ratios = {}
        for field, fitted in zip(FIELDS, rates["independent"], strict=True):
            for group in fitted["groups"]:
                (level,) = group["levels"]
                ratio = group["ratio"]
                if not isfinite(ratio) or ratio <= 0:
                    raise ValueError("invalid likelihood ratio")
                self._ratios[f"{field}={level}"] = ratio
        anchor = self._ratios.get("birth=day-agree", 1)
        if anchor <= 1:
            raise ValueError("full-date agreement cannot anchor +25")
        self.scale = 25 / log(anchor)
        self.weights = {key: self.scale * log(r) for key, r in self._ratios.items() if r != 1}

    def _row(self, row, held):
        levels = row["levels"]
        keys = [f"{f}={v}" for f, v in zip(FIELDS, levels, strict=True)]
        present = [v != "missing" and key not in held for v, key in zip(levels, keys)]
        ratios = [self._ratios.get(k, 1) if seen else 1
                  for k, seen in zip(keys, present)]

        def stronger(primary, other):
            if not present[primary]:
                return other
            if present[other] and abs(log(ratios[other])) > abs(log(ratios[primary])):
                return other
            return primary

        chosen = [stronger(0, 7), stronger(1, 8), 2, 3, 4, 5, 6]
        nonname = 1.0
        for i in chosen:
            nonname *= ratios[i]
        comparable = any(present[i] for i in chosen)
        items = tuple((keys[i], self.weights[keys[i]]) for i in [*chosen, 9] if ratios[i] != 1)
        disagreements = sum(present[i] and _disagrees(levels[i]) for i in [*chosen, 9])
        lower = comparable and disagreements >= 2 and any(points < 0 for _, points in items)
        return ratios[9], nonname, items, comparable, lower

    def case(self, mass, rows, held=()):
        holds = frozenset(held)
        parts = [self._row(row, holds) for row in rows]
        offsets = _offsets(mass, [p[0] for p in parts], [p[1] for p in parts])
        result = []
        for row, (_, _, items, comparable, lower), intercept in zip(rows, parts, offsets, strict=True):
            by_step = {0: items}
            for step in (1, 5):
                rounded = ((key, _round(points, step)) for key, points in items)
                by_step[step] = tuple((key, points) for key, points in rounded if points)
            totals = {step: fsum(points for _, points in values) for step, values in by_step.items()}
            negative = {step: sum(points < 0 for _, points in values) for step, values in by_step.items()}
            probabilities = {step: _logistic(points / self.scale + intercept) for step, points in totals.items()}
            result.append(CandidateScore(self.scale, self.scale * intercept, items, lower, comparable,
                                         row["mediumSupport"], totals, probabilities, negative, by_step))
        return result


def selfcheck():
    # Enumerated unnormalised subset masses are 1, 1, 4, and 3. The name
    # probabilities are 1:3 and the non-name ratios are 2 and 8/3.
    names, field = [1, 3], [2, 8 / 3]
    offs = _offsets([1, 2, 9 / 16], names, field)
    for i, expected in enumerate((4 / 9, 7 / 9)):
        assert isclose(_logistic(log(names[i] * field[i]) + offs[i]), expected, abs_tol=1e-14)
    assert _round(2.5, 5) == 5 and _round(-2.5, 5) == -5
    assert Arm(.0001, 1, True, True, False, True).effective_cut(True) == .00001
    assert len({arm.key for arm in arms()}) == 102
    groups = [{"day-agree": 4}, {"different": .25}, {}, {}, {}, {}, {}, {}, {"different": .125},
              {"NativeConflict": .5, "SameName": 2}]
    card = Scorecard({"corrected": True, "independent": [
        {"groups": [{"levels": [l], "ratio": v} for l, v in group.items()]} for group in groups]})
    raw = ["missing"] * 10
    raw[1], raw[8], raw[9] = "different", "different", "NativeConflict"
    row = {"levels": raw, "strict": "SameName", "mediumSupport": False}
    scored = card.case([1, .01], [row])[0]
    assert scored.model_lower and len(scored.items) == 2
    assert isclose(scored.probability(0), .00125 / 1.00125, abs_tol=1e-14)
    assert scored.clears(Arm(.01, 1, True, True, False, False))
    hidden = card.case([1, .01], [row], {"title-gender=different", "name=NativeConflict"})[0]
    assert not hidden.model_lower and hidden.items == (("gender=different", -25.0),)
    peer = {"levels": ["day-agree", *["missing"] * 8, "SameName"], "strict": "SameName", "mediumSupport": True}
    base = card.case([1, .1], [row, peer])
    held = card.case([1, .1], [row, peer], {"birth=day-agree"})
    assert base[0].offset() != held[0].offset() and base[0].points() == held[0].points()
    # A neutral but observed country disagreement satisfies the original two-
    # disagreement rule alongside the native conflict. Only one item has points.
    raw = ["missing"] * 10
    raw[2], raw[9] = "different", "NativeConflict"
    neutral = card.case([1, .001], [dict(row, levels=raw)])[0]
    assert neutral.clears(Arm(.01, 1, True, True, False, False, True))
    assert not neutral.clears(Arm(.01, 1, True, True, False, False))
    assert not base[1].model_lower and not base[1].clears(Arm(.9, 1, False, False, False, False))


if __name__ == "__main__":
    selfcheck()
