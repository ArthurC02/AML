"""Measure handoff 100 on identical grouped synthetic Cases, preserving candidate and source decisions."""

from collections import Counter

from scorecard_measure import SCOPES, VERDICTS, _scopes, upper95


ARMS = ("today", "model095", "card098", "card098Held", "approval")
OUTCOMES = ("right", "unknown", "wrong")


def _empty():
    return dict(
        arms={arm: {scope: {} for scope in SCOPES} for arm in ARMS},
        items={scope: {} for scope in SCOPES}, combinations={scope: {} for scope in SCOPES},
        principles={}, birthPaths={scope: dict(denominator={}, paths={}) for scope in SCOPES})


def _add(row, key, n):
    row[key] = row.get(key, 0) + n


def _count_answer(row, today, truth, closed, n):
    outcome = 0 if closed else today
    _add(row, "cases", n)
    if outcome == 1:
        _add(row, "review", n)
    elif outcome == 0:
        _add(row, ("rightNoHit", "unknownNoHit", "wrongNoHit")[truth], n)
    else:
        _add(row, ("wrongHit", "unknownHit", "rightHit")[truth], n)
    if closed:
        _add(row, ("newRight", "newUnknown", "newWrong")[truth], n)


def _compare(table, scopes, free, modified, truth, n):
    cell = ("both" if free and modified else "lost" if free else "gained" if modified else "neither")
    for scope in scopes:
        counts = table.setdefault(scope, {})
        _add(counts, cell, n)
        _add(counts, cell + OUTCOMES[truth].title(), n)


def _birth_paths(report, scopes, rows, scores, n):
    touches = Counter()
    comparable = 0
    year_outside = 0
    any_source_outside = 0
    for row, score in zip(rows, scores, strict=True):
        evidence = row["approval"]
        outside = evidence["birthOutsideTolerance"]
        year_gap = evidence["birthYearGapOverTwo"]
        sources = evidence["birthSources"]
        if not isinstance(outside, bool) or not isinstance(year_gap, bool) or not isinstance(sources, list):
            raise ValueError("Approval date diagnostics require the exported booleans and source array")
        comparable += bool(sources)
        any_source_outside += any(d["outsideTolerance"] for d in sources)
        if not outside:
            continue
        year_outside += year_gap
        path = "/".join((evidence["birthSource"], evidence["birthPath"], row["direct"]))
        route = "/".join((evidence["identityDecision"], "row=" + str(evidence["stage3Row"]),
                          "hard=" + (evidence["hardConflict"] or "none")))
        touches[path] += 1
        for scope in scopes:
            counts = report[scope]["paths"].setdefault(path, {})
            _add(counts, "candidateAppearances", n)
            _add(counts.setdefault("productRoutes", {}), route, n)
            if year_gap:
                _add(counts, "yearGapOverTwo", n)
            if row["today"] == "Review":
                _add(counts, "openAssessments", n)
            if "birth-outside" in score.negatives:
                _add(counts, "scoredNegative", n)
    for scope in scopes:
        denom = report[scope]["denominator"]
        _add(denom, "cases", n)
        _add(denom, "candidateAppearances", n * len(rows))
        _add(denom, "comparableCandidateAppearances", n * comparable)
        _add(denom, "anySourceOutsideCandidateAppearances", n * any_source_outside)
        _add(denom, "outsideCandidateAppearances", n * sum(touches.values()))
        _add(denom, "outsideWithYearGapOverTwo", n * year_outside)
        _add(denom, "outsideCases", n * bool(touches))
        for path in touches:
            _add(report[scope]["paths"][path], "casesWithPath", n)


def _finish(report):
    for arm in report["arms"].values():
        for row in arm.values():
            for key in ("cases", "review", "rightNoHit", "unknownNoHit", "wrongNoHit", "wrongHit", "unknownHit",
                        "rightHit", "newRight", "newWrong", "newUnknown"):
                row.setdefault(key, 0)
            row["wrongNoHitUpper95"] = upper95(row["wrongNoHit"], row["rightNoHit"] + row["wrongNoHit"])
            row["bandUpper95"] = upper95(row["newWrong"], row["newRight"] + row["newWrong"])
    for category in ("items", "combinations"):
        for scope in report[category].values():
            for row in scope.values():
                for key in OUTCOMES:
                    row.setdefault(key, 0)
                row["upper95"] = upper95(row["wrong"], row["right"] + row["wrong"])
    return report


def measure(patterns, model, card, thresholds, selected_arm, held_by_group):
    """The threshold, original arm and held items are frozen across all replay inputs."""
    report = _empty()
    for scope in SCOPES:
        report["items"][scope] = {key: {} for key in card.items}
    for pattern in patterns:
        rows, n = pattern["rows"], pattern["count"]
        name, truth = pattern["list"], VERDICTS[pattern["truth"]]
        sanction = name == "Sanction"
        group = "Sanction" if sanction else "Other"
        scopes = _scopes(name)
        today = max(VERDICTS[row["today"]] for row in rows)
        open_ids = [i for i, row in enumerate(rows) if row["today"] == "Review"]
        closable = today == 1 and all(rows[i]["direct"] == "REVIEW" and rows[i]["noMatch"] == "NoHit" for i in open_ids)
        scores = [card.score(r) for r in rows]
        _birth_paths(report["birthPaths"], scopes, rows, scores, n)
        closed = dict.fromkeys(ARMS, False)
        if closable:
            mass = pattern["mass"]
            def clears(values):
                return all(values[i].clears(selected_arm, sanction=sanction) for i in open_ids)
            closed["model095"] = all(rows[i]["lowerEligible"] and rows[i]["posterior"] < .01 for i in open_ids)
            closed["card098"] = clears(model.case(mass, rows))
            closed["card098Held"] = clears(model.case(mass, rows, held_by_group[group]))
            closed["approval"] = all(scores[i].clears(thresholds[group]) for i in open_ids)
            for rule, values in card.principle_scores(mass, rows).items():
                _compare(report["principles"].setdefault(rule, {}), scopes, closed["card098"], clears(values), truth, n)
            _compare(report["principles"].setdefault("approval-vs-free", {}), scopes, closed["card098"], closed["approval"], truth, n)
            _compare(report["principles"].setdefault("approval-vs-095", {}), scopes, closed["model095"], closed["approval"], truth, n)
        for arm, result in closed.items():
            for scope in scopes:
                _count_answer(report["arms"][arm][scope], today, truth, result, n)
        if closed["approval"]:
            # '+' joins distinct terms on one candidate; '|' separates necessary candidate
            # assessments, including multiplicity if two candidates share a signature.
            candidates = [sorted(k for k, value in scores[i].items if value) for i in open_ids]
            signature = "|".join(sorted("+".join(keys) for keys in candidates))
            items = {key for keys in candidates for key in keys}
            for scope in scopes:
                _add(report["combinations"][scope].setdefault(signature, {}), OUTCOMES[truth], n)
                for key in items:
                    _add(report["items"][scope].setdefault(key, {}), OUTCOMES[truth], n)
    return _finish(report)


def pool(reports):
    """Add count cells across distinct seeds at one share; recompute bounds from the pooled counts."""
    result = _empty()
    def merge(target, source):
        for key, value in source.items():
            if isinstance(value, dict):
                merge(target.setdefault(key, {}), value)
            elif key not in ("upper95", "bandUpper95", "wrongNoHitUpper95"):
                _add(target, key, value)
    for report in reports:
        merge(result, report)
    return _finish(result)


def selfcheck():
    from types import SimpleNamespace

    class Model:
        def case(self, mass, rows, held=()):
            return [SimpleNamespace(clears=lambda *_args, **_kwargs: not held) for _ in rows]

    class Card:
        items = ("near-name", "birth-outside")

        def score(self, row):
            return SimpleNamespace(items=[("near-name", -10), ("birth-outside", -20)],
                                   negatives=["near-name", "birth-outside"] if row["direct"] == "REVIEW" else [],
                                   clears=lambda threshold: -30 <= threshold)

        def principle_scores(self, mass, rows):
            return {"all": Model().case(mass, rows, ("held",))}

    birth = dict(birthOutsideTolerance=True, birthYearGapOverTwo=True, birthSources=[{"outsideTolerance": True}],
                 identityDecision="Review", stage3Row=6, hardConflict=None)
    open_row = dict(today="Review", direct="REVIEW", noMatch="NoHit", lowerEligible=True, posterior=.001,
                    approval=dict(birth, birthSource="context", birthPath="review"))
    veto = dict(open_row, today="NoHit", direct="NO_MATCH",
                approval=dict(birth, birthSource="record", birthPath="veto"))
    source = dict(open_row, direct="MATCH")
    patterns = [dict(rows=[open_row, open_row, veto], count=3, list="News", truth="NoHit", mass=[]),
                dict(rows=[open_row], count=1, list="Sanction", truth="Hit", mass=[]),
                dict(rows=[source], count=2, list="Court", truth="Review", mass=[])]
    r = measure(patterns, Model(), Card(), {"Other": -25, "Sanction": -40}, None, {"Other": (), "Sanction": ("held",)})
    a = r["arms"]["approval"]["overall"]
    assert (a["cases"], a["review"], a["newRight"], a["newWrong"]) == (6, 3, 3, 0)
    assert r["arms"]["model095"]["Sanction"]["newWrong"] == 1
    assert r["arms"]["card098Held"]["Sanction"]["newWrong"] == 0
    assert r["principles"]["all"]["overall"]["lost"] == 4
    assert r["principles"]["all"]["overall"]["lostWrong"] == 1
    assert r["items"]["overall"]["birth-outside"]["right"] == 3
    assert r["combinations"]["overall"]["birth-outside+near-name|birth-outside+near-name"]["right"] == 3
    assert r["birthPaths"]["News"]["denominator"]["outsideCandidateAppearances"] == 9
    assert r["birthPaths"]["News"]["paths"]["context/review/REVIEW"]["casesWithPath"] == 3
    doubled = pool([r, r])
    assert doubled["arms"]["approval"]["overall"]["wrongNoHitUpper95"] == upper95(0, 6)
    assert doubled["items"]["overall"]["birth-outside"]["right"] == 6


if __name__ == "__main__":
    selfcheck()
    print("Approval Case counts passed.")
