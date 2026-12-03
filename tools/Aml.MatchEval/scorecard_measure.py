"""Case outcomes for the frozen 095 model and the 098 item bands."""

from collections import Counter
from functools import lru_cache
import math

from scorecard_math import arms


LISTS = ("Sanction", "PEP", "RCA", "News", "Court", "Election")
SCOPES = (*LISTS, "Other", "overall")
VERDICTS = {"NoHit": 0, "Review": 1, "Hit": 2}


@lru_cache(maxsize=None)
def upper95(wrong, known):
    """One-sided exact binomial error bound, excluding unknown truths."""
    if not known:
        return None
    if wrong == known:
        return 1.0
    if not wrong:
        return -math.expm1(math.log(.05) / known)
    log_choose = math.lgamma(known + 1) - math.lgamma(wrong + 1) - math.lgamma(known - wrong + 1)
    lo, hi = wrong / known, 1.0
    for _ in range(48):
        p = (lo + hi) / 2
        term = total = 1.0
        for k in range(wrong, 0, -1):
            term *= k / (known - k + 1) * ((1 - p) / p)
            total += term
            if term < total * 1e-15:
                break
        lower_tail = log_choose + wrong * math.log(p) + (known - wrong) * math.log1p(-p) + math.log(total)
        if lower_tail > math.log(.05):
            lo = p
        else:
            hi = p
    return hi


def _band_counts(right, wrong, unknown):
    return dict(right=right, wrong=wrong, unknown=unknown, upper95=upper95(wrong, right + wrong))


def _key(arm):
    return arm.key


def _tie(arm):
    return (arm.cut != .01, arm.step != 1, arm.strict, not arm.original_guard,
            not arm.two, not arm.name_guard, arm.medium, _key(arm))


def _scopes(name):
    return (name, "overall") if name == "Sanction" else (name, "Other", "overall")


def _prepare(patterns, model, holds):
    prepared = []
    for p in patterns:
        rows = p["rows"]
        today = max(VERDICTS[r["today"]] for r in rows)
        truth = VERDICTS[p["truth"]]
        scope = "Sanction" if p["list"] == "Sanction" else "Other"
        needs_scores = today == 1 or any(r["direct"] == "REVIEW" for r in rows)
        scores = model.case(p["mass"], rows, held=holds.get(scope, ())) if needs_scores else ()
        if not holds.get(scope):
            for row, score in zip(rows, scores):
                if row["lowerEligible"] != score.model_lower or not math.isclose(
                    row["posterior"], score.probability(0), rel_tol=1e-9, abs_tol=1e-12
                ):
                    raise ValueError("Unrounded scorecard differs from the frozen model")
        open_rows = [(i, r) for i, r in enumerate(rows) if r["today"] == "Review"]
        closable = today == 1 and all(r["direct"] == "REVIEW" and r["noMatch"] == "NoHit" for _, r in open_rows)
        opened = [(r, scores[i]) for i, r in open_rows] if today == 1 else []
        # A lower-cut-only arm acts on each open identity. It cannot settle a source-only review.
        model_cut = max((r["posterior"] if r["lowerEligible"] else 1 for _, r in open_rows), default=1) if closable else 1
        prepared.append((p, today, truth, closable, opened, model_cut, scores))
    return prepared


def _outcomes(tallies):
    result = {}
    for name in SCOPES:
        t = tallies[name]
        known_no = t["rightNoHit"] + t["wrongNoHit"]
        result[name] = {k: t[k] for k in (
            "cases", "review", "rightNoHit", "wrongNoHit", "unknownNoHit", "rightHit", "wrongHit", "unknownHit",
            "newRight", "newWrong", "newUnknown", "scorecardOnly", "modelOnly", "both", "onlyVs095", "missedVs095")}
        result[name]["wrongNoHitUpper95"] = upper95(t["wrongNoHit"], known_no)
        result[name]["bandUpper95"] = upper95(t["newWrong"], t["newRight"] + t["newWrong"])
    return result


def _outcome_add(t, today, truth, closed, model_closed, reference_closed, n):
    outcome = 0 if closed else today
    t["cases"] += n
    if outcome == 1:
        t["review"] += n
    elif outcome == 0:
        t[("rightNoHit", "unknownNoHit", "wrongNoHit")[truth]] += n
    else:
        t[("wrongHit", "unknownHit", "rightHit")[truth]] += n
    if closed:
        t[("newRight", "newUnknown", "newWrong")[truth]] += n
    if closed or model_closed:
        t["both" if closed and model_closed else "scorecardOnly" if closed else "modelOnly"] += n
    if closed != reference_closed:
        t["onlyVs095" if closed else "missedVs095"] += n


def _cause(opened):
    if all(row["direct"] != "REVIEW" for row, _ in opened):
        return "1-source-unknown"
    if len(opened) > 1:
        return "2-multiple-open"
    row = opened[0][0]
    return row["cause"] if row["direct"] == "REVIEW" else "1-source-unknown"


def _arm_result(prepared, arm, detail=False, benchmark=False):
    tallies = {key: Counter() for key in SCOPES}
    items = {kind: {scope: {} for scope in ("Sanction", "Other")} for kind in ("union", "local", "offset")}
    causes = {scope: Counter() for scope in SCOPES}
    differences = {scope: Counter() for scope in SCOPES}
    for p, today, truth, closable, opened, model_cut, scores in prepared:
        name, n = p["list"], p["count"]
        sanction = name == "Sanction"
        effective_cut = arm.effective_cut(sanction)
        model_closed = model_cut < effective_cut
        reference_closed = model_cut < .01
        if benchmark:
            closed = reference_closed
        else:
            closed = closable and all(score.clears(arm, sanction=sanction) for _, score in opened)
        for scope in _scopes(name):
            _outcome_add(tallies[scope], today, truth, closed, model_closed, reference_closed, n)
        if detail and today == 1:
            if closed != model_closed and closable:
                reasons = set()
                for r, score in opened:
                    if closed and not (r["lowerEligible"] and r["posterior"] < effective_cut):
                        if not r["lowerEligible"]:
                            reasons.add("095-lower-guard")
                        if r["posterior"] >= effective_cut:
                            reasons.add("rounding" if score.probability(0) >= effective_cut else "held-items")
                    elif model_closed and not score.clears(arm, sanction=sanction):
                        negative = sum(points < 0 for _, points in score.item_points(arm.step))
                        if arm.original_guard and not score.model_lower:
                            reasons.add("held-model-guard")
                        if not arm.original_guard and negative < (2 if arm.two else 1):
                            reasons.add("two-negative-items" if arm.two else "no-negative-item")
                        if not arm.original_guard and arm.name_guard and not score.comparable:
                            reasons.add("name-only")
                        if arm.medium and score.medium:
                            reasons.add("medium-support")
                        if score.probability(arm.step) >= effective_cut:
                            reasons.add("rounding" if score.probability(0) < effective_cut else "held-items")
                key = ("scorecard-only/" if closed else "model-only/") + "+".join(sorted(reasons))
                for scope in _scopes(name):
                    differences[scope][key] += n
            if not closed:
                remaining = [(r, s) for r, s in opened if r["direct"] != "REVIEW" or r["noMatch"] != "NoHit" or
                             not s.clears(arm, sanction=sanction)]
                cause = _cause(remaining)
                for scope in _scopes(name):
                    causes[scope][cause] += n
            else:
                local = {key for _, score in opened for key, _ in score.item_points(arm.step)}
                # Every exact name enters the subset normaliser, even for a singleton.
                # For each closing candidate, its rivals' exact retained terms enter its
                # offset even when the rival was already settled or its term rounds to zero.
                offset = {key for row, score in zip(p["rows"], scores, strict=True) for key, _ in score.items
                          if key.startswith("name=") or row["today"] != "Review" or len(opened) > 1}
                for kind, active in (("local", local), ("offset", offset), ("union", local | offset)):
                    records = items[kind]["Sanction" if sanction else "Other"]
                    for key in active:
                        counts = records.setdefault(key, [0, 0, 0])
                        counts[truth] += n
    participation = {
        kind: {scope: {k: _band_counts(c[0], c[2], c[1]) for k, c in sorted(table.items())}
               for scope, table in scopes.items()} for kind, scopes in items.items()}
    return _outcomes(tallies), participation, causes, differences


def _tails(prepared, arm):
    edges = (.00001, .0001, .001, .01)
    tails = {method: {scope: {str(edge): dict(count=0, same=0, predictedSum=0.) for edge in edges}
                      for scope in SCOPES} for method in ("model", "scorecard")}
    for p, _, _, _, _, _, scores in prepared:
        name, n = p["list"], p["count"]
        for r, score in zip(p["rows"], scores):
            if r["direct"] != "REVIEW" or r["identityTruth"] not in (0, 1):
                continue
            methods = []
            if r["lowerEligible"] and r["posterior"] < edges[-1]:
                methods.append(("model", r["posterior"]))
            if score.eligible(arm) and score.probability(arm.step) < edges[-1]:
                methods.append(("scorecard", score.probability(arm.step)))
            for method, posterior in methods:
                edge = next(e for e in edges if posterior < e)
                for scope in _scopes(name):
                    b = tails[method][scope][str(edge)]
                    b["count"] += n
                    b["same"] += n * (r["identityTruth"] == 0)
                    b["predictedSum"] += n * posterior
    return tails


def measure_scenario(cases, model, selection=None, holds=None, *, full_grid=True):
    """Select on regression only. A supplied selection/hold map is applied verbatim."""
    grid = {_key(a): a for a in arms()}
    prepared = _prepare(cases, model, holds or {})
    measured = grid if full_grid or selection is None else {selection: grid[selection]}
    tables = {key: _arm_result(prepared, arm)[0] for key, arm in measured.items()}
    if selection is None:
        def criterion(key):
            t = tables[key]["overall"]
            return (t["onlyVs095"] + t["missedVs095"], t["onlyVs095"], _tie(grid[key]))
        selection = min(measured, key=criterion)
    chosen = grid[selection]
    _, participation, causes, differences = _arm_result(prepared, chosen, detail=True)
    benchmark = _arm_result(prepared, chosen, benchmark=True)[0]
    baseline = {scope: Counter() for scope in SCOPES}
    for p, today, truth, _, _, _, _ in prepared:
        for scope in _scopes(p["list"]):
            _outcome_add(baseline[scope], today, truth, False, False, False, p["count"])
    return dict(selection=selection, arms=tables, reference095=benchmark, today=_outcomes(baseline), items=participation["union"],
                localItems=participation["local"], offsetItems=participation["offset"], causes=causes,
                tails=_tails(prepared, chosen), differences=differences)


def pool_confidence(reports, item_ids):
    """Pool disjoint cohorts, always conditioning item/band risk on newly concluded Cases."""
    if not reports or len({r["selection"] for r in reports}) != 1:
        raise ValueError("Pooling requires a single frozen arm and at least one cohort")
    chosen = reports[0]["selection"]
    groups, items, holds = {}, {}, {}
    for scope, limit in (("Sanction", .01), ("Other", .02)):
        band = [r["arms"][chosen][scope] for r in reports]
        b = _band_counts(*(sum(row[k] for row in band) for k in ("newRight", "newWrong", "newUnknown")))
        b["inBound"] = b["upper95"] is not None and b["upper95"] <= limit
        groups[scope] = b
        items[scope], holds[scope] = {}, []
        for key in sorted(item_ids):
            def pool_items(field):
                observations = [r[field][scope].get(key, {}) for r in reports]
                return _band_counts(*(sum(t.get(k, 0) for t in observations) for k in ("right", "wrong", "unknown")))
            counts = pool_items("items")
            counts["local"] = pool_items("localItems")
            counts["offset"] = pool_items("offsetItems")
            counts["hold"] = counts["upper95"] is None or counts["upper95"] > limit
            items[scope][key] = counts
            if counts["hold"]:
                holds[scope].append(key)
    return dict(selection=chosen, groups=groups, items=items, holds=holds)


def selfcheck():
    from scorecard_math import FIELDS, Scorecard
    levels = {"birth": ("day-agree", 100.), "country": ("different", .02), "document": ("different", .03)}
    rates = {"corrected": True, "independent": [
        {"groups": [{"levels": [levels[field][0]], "ratio": levels[field][1]}] if field in levels else []}
        for field in FIELDS]}
    model = Scorecard(rates)
    mass = [.95, .05]
    row = dict(levels=["missing", "missing", "different", "different", "missing", "missing", "missing", "missing",
                       "missing", "SameName"], strict="SameName", direct="REVIEW", today="Review",
               noMatch="NoHit", mediumSupport=False, cause="6-disagreement", identityTruth=1)
    rows = [row.copy(), row.copy()]
    def annotate(group):
        for r, score in zip(group, model.case(mass, group), strict=True):
            r.update(posterior=score.probability(0), lowerEligible=score.model_lower)
        return group
    case = dict(count=300, list="Sanction", truth="NoHit", kind="invented", mass=mass, rows=annotate(rows))
    unknown = dict(case, count=1, list="Court", truth="Review")
    source = dict(case, count=4, list="News", rows=annotate([dict(row, direct="MATCH", cause="irrelevant")]))
    report = measure_scenario([case, unknown, source], model)
    t = report["arms"][report["selection"]]["overall"]
    assert (t["cases"], t["review"], t["newRight"], t["newWrong"], t["newUnknown"]) == (305, 4, 300, 0, 1)
    assert report["causes"]["News"] == {"1-source-unknown": 4}
    assert report["items"]["Sanction"]["country=different"]["right"] == 300
    pooled = pool_confidence([report], model.weights)
    assert (round(upper95(0, 300), 4), round(upper95(3, 1000), 4)) == (.0099, .0077)
    assert pooled["holds"]["Sanction"] == ["birth=day-agree"]
    assert sorted(pooled["holds"]["Other"]) == sorted(model.weights)
    held = measure_scenario([case, unknown, source], model, report["selection"], pooled["holds"], full_grid=False)
    assert held["arms"][report["selection"]]["Other"]["review"] == 5
    assert held["arms"][report["selection"]]["Sanction"]["newRight"] == 300

    # A tiny name term affects even a singleton's exact normaliser. A settled
    # rival's tiny work agreement affects only the offset. Neither rounds to a point.
    for field, level in (("name", "SameName"), ("work", "office-agree")):
        rates["independent"][FIELDS.index(field)]["groups"].append({"levels": [level], "ratio": 1.02})
    model = Scorecard(rates)
    rival_levels = ["missing"] * len(FIELDS)
    rival_levels[FIELDS.index("work")] = "office-agree"
    rival = dict(row, today="NoHit", direct="NO_MATCH", levels=rival_levels)
    with_rival = dict(case, count=3, rows=annotate([row.copy(), rival]))
    singleton = dict(case, count=2, rows=annotate([row.copy()]))
    with_offsets = measure_scenario([with_rival, singleton], model, report["selection"], full_grid=False)
    offset = with_offsets["offsetItems"]["Sanction"]
    local = with_offsets["localItems"]["Sanction"]
    assert offset["work=office-agree"]["right"] == 3 and offset["name=SameName"]["right"] == 5
    assert "work=office-agree" not in local and "name=SameName" not in local
    assert with_offsets["items"]["Sanction"]["work=office-agree"]["right"] == 3
    assert "country=different" not in offset


if __name__ == "__main__":
    selfcheck()
    print("Case aggregation selfcheck passed.")
