"""Check API expectations by profile key and compare report answers by question."""
from collections import Counter
import json
import math
import re
from statistics import median
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def answers(path):
    ns = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
    result = {}
    with ZipFile(path) as book:
        def strings(cell):
            return "".join(t.text or "" for t in cell.iter(ns + "t"))

        shared = []
        if "xl/sharedStrings.xml" in book.namelist():
            shared = [strings(si) for si in ET.fromstring(book.read("xl/sharedStrings.xml"))]
        links = {r.get("Id"): r.get("Target").lstrip("/") for r in
                 ET.fromstring(book.read("xl/_rels/workbook.xml.rels"))}
        sheets = ET.fromstring(book.read("xl/workbook.xml")).iter(ns + "sheet")
        next(sheets)  # cover
        for sheet in sheets:
            name = sheet.get("name")
            target = links[sheet.get("{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id")]
            xml = book.read(target if target.startswith("xl/") else "xl/" + target)
            for row in ET.fromstring(xml).iter(ns + "row"):
                cells = {}
                for cell in row.iter(ns + "c"):
                    value = cell.findtext(ns + "v", "")
                    if cell.get("t") == "s":
                        value = shared[int(value)]
                    elif cell.get("t") == "inlineStr":
                        value = strings(cell)
                    cells[cell.get("r").rstrip("0123456789")] = value
                q = cells.get("A", "")
                if not re.fullmatch(r"P\d\d", q):
                    continue
                if name.startswith("疑似名單 ") and name != "疑似名單 1":
                    q = name.split()[-1] + "/" + q
                while q in result:
                    q += "'"
                value = re.sub(r"S\d{3}(?=/|-)", "<S>", cells.get("C", ""))
                result[q] = re.sub(r"(?<!\d)71\d{6}(?!\d)", "<pid>", value).replace("http:", "https:")
    if not result:
        raise ValueError(f"No report questions in {path}")
    return result


def check(case, alerts, metrics, counts):
    errors = []
    listed = {a["profile"]["profileKey"]: a for a in alerts if a["profile"]["profileKey"].startswith("DJ:")}
    extra = [a for a in alerts if not a["profile"]["profileKey"].startswith("DJ:")]
    decisions = []
    for index, e in enumerate(case["expect"]):
        alert = extra.pop(0) if e["key"] == "other" and extra else listed.pop(e["key"], None)
        if alert is None:
            errors.append("missing alert")
            continue
        actual = alert["identity"]["decision"]
        decisions.append(actual)
        want = e["identity"]
        allowed = [want] if isinstance(want, str) else want
        if actual not in allowed:
            errors.append(f"identity {actual} expected {want}")
            truth = case["truth"] if index == 0 else None
            if (actual == "MATCH" and (truth == "other" or "NO_MATCH" in allowed) or
                    actual == "NO_MATCH" and (truth == "same" or "MATCH" in allowed)):
                counts["wrong_conclusions"] += 1
        if e.get("pair") and alert["pairResult"] != e["pair"]:
            errors.append("pair " + alert["pairResult"])
        if "lean" in e and not alert["leaning"].endswith(e["lean"]):
            errors.append("leaning " + alert["leaning"])
        cs = alert["conditions"]
        if "cond" in e and not any(c["type"] == e["cond"] and e.get("status") in (None, c["status"]) for c in cs):
            errors.append("condition " + e["cond"])
        if "stage" in e:
            stages = [c.get("legalStage") or "UNKNOWN" for c in cs if c["type"] == "ADVERSE_MEDIA"]
            if e["stage"] not in stages:
                errors.append(f"stage {stages} expected {e['stage']}")
    if listed or len(alerts) != len(case["expect"]) + len(extra) or (extra and "f" not in case):
        errors.append("alert count")
    if metrics["report"] != 200:
        raise ValueError(f"Report failed {case['id']}")
    if case.get("platform") != "down" and metrics["settledMs"] < 0:
        raise RuntimeError(f"Unsettled Case {case['id']}")
    if "f" not in case:
        review = any(a["pairResult"] == "REVIEW" for a in alerts)
        lookup, search = metrics.get("lookupStatus"), metrics["searches"]
        if not review and (lookup or search):
            errors.append("lookup/search after decision")
        if case.get("platform") != "down":
            if metrics.get("step") not in ("DECIDED", "LEFT_TO_REVIEWER"):
                errors.append("workflow step")
            if review and not (lookup and (search or lookup == "FAILED")):
                errors.append("missing lookup/search")
        if "reads" in case and metrics["web"] != case["reads"]:
            errors.append("page reads")
        if case.get("articles") and not case.get("judgment") and any(c.get("known") is False for c in metrics["llm"]):
            errors.append("unknown text")
    return decisions, errors


def compare(f, current, centre, changes):
    diff = {q for q in current.keys() | centre.keys() if current.get(q) != centre.get(q)}
    errors = []
    if f["inv"]:
        changes.update({q.split("/")[-1].rstrip("'") for q in diff})
        off = sorted(q for q in diff if q.rstrip("'") not in f["may"].split())
        if off and f["may"] != "*":
            errors.append("changed " + " ".join(off))
    if not diff and f["may"] == "*":
        errors.append("no effect")
    for rule in ("must", "never"):
        for q, pattern in f[rule]:
            if bool(re.search(pattern, current.get(q, ""))) != (rule == "must"):
                errors.append(f"{q} {rule}")
    return errors


def read(path):
    return json.loads(path.read_text(encoding="utf8"))


def summarize(out):
    totals, times, misses, changed, dependent = {}, {}, [], [], []
    centres, changes = {}, Counter()
    for name in ("factors", "situations"):
        data = out / name
        counts = Counter(wrong_conclusions=0)
        totals[name] = counts
        elapsed = {"createMs": [], "reportMs": []}
        for case in read(data / "scenarios.json"):
            sid = case["id"]
            prefix = data / "out" / sid
            metrics = read(prefix.with_suffix(".metrics.json"))
            for key in elapsed:
                elapsed[key].append(metrics[key])
            alerts = read(prefix.with_suffix(".final.json"))["result"]["alerts"]
            info = dict(set=name, id=sid, axis=case["axis"], factor=case["leaf"])
            group = "situations"
            if case.get("needsModel"):
                dependent.append(info)
                group = "needs_model"
            decisions, errors = check(case, alerts, metrics, counts)
            if "f" in case:
                f = case["f"]
                info["base"] = base = f["base"]
                report = answers(prefix.with_suffix(".xlsx"))
                if case["axis"] == "BASE":
                    centres[base] = decisions, report
                    group = "centres"
                else:
                    group = "invariant" if f["inv"] else "informative"
                    before, original = centres[base]
                    if decisions != before:
                        counts[group + "_changed"] += 1
                        changed.append(dict(info, before=before, after=decisions))
                    if errors:
                        counts[group + "_decision_misses"] += 1
                    errors.extend(compare(f, report, original, changes))
            elif not prefix.with_suffix(".xlsx").stat().st_size:
                raise ValueError(f"Missing workbook {sid}")
            counts[group] += 1
            if errors:
                counts[group + "_misses"] += 1
                misses.append(dict(info, errors=errors, group=group))
        times[name] = {k: dict(median=median(v), p95=sorted(v)[math.ceil(.95 * len(v)) - 1]) for k, v in elapsed.items()}
    totals["invariant_changes_by_question"] = changes
    for filename, obj in (("summary", totals), ("times", times), ("misses", misses),
                          ("changed", changed), ("needs-model", dependent)):
        (out / (filename + ".json")).write_text(json.dumps(obj, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf8")
    print(json.dumps(totals, sort_keys=True))
    print(json.dumps(times))
    for m in misses:
        print(m["set"], m["id"], m["axis"], m["factor"], *m["errors"])
