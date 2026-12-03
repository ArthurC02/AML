"""Write the reader's scorecard, pooled validation and complete aggregate archive."""
import argparse
from collections import Counter, defaultdict
import csv
import io
import json
import math
from pathlib import Path
import re
import zipfile

from scorecard import COHORT, FRESH, HERE, WORLDS, patterns, read, checksum, validate
from scorecard_math import Scorecard, arms
from scorecard_measure import pool_confidence, upper95


def percent(value):
    return "—" if value is None else f"{100 * value:.2f}%"


def table(header, rows):
    def line(row):
        return "|" + "|".join(str(x).replace("|", " / ") for x in row) + "|"
    return [line(header), line(["---"] * len(header)), *map(line, rows), ""]


def binomial_tail(n, k, p):
    if k == 0 or p == 1:
        return 1.
    if p == 0:
        return 0.
    if k <= n * p:
        return max(0., 1. - binomial_tail(n, n - k + 1, 1. - p))
    log_mass = math.lgamma(n+1) - math.lgamma(k+1) - math.lgamma(n-k+1) + k*math.log(p) + (n-k)*math.log1p(-p)
    total = term = 1.
    for j in range(k, n):
        term *= (n-j)*p / ((j+1)*(1-p))
        total += term
        if term <= total*1e-16:
            break
    return min(1., math.exp(log_mass) * total)


def pooled_tails(reports):
    pooled = defaultdict(lambda: [0, 0, 0.])
    for report in reports:
        for method, scopes in report["tails"].items():
            for scope, bins in scopes.items():
                for edge, b in bins.items():
                    row = pooled[method, scope, edge]
                    row[0] += b["count"]
                    row[1] += b["same"]
                    row[2] += b["predictedSum"]
    result = []
    for (method, scope, edge), (n, same, expected) in sorted(pooled.items()):
        p = binomial_tail(n, same, min(1., expected/n)) if n else None
        result.append(dict(method=method, scope=scope, upperEdge=float(edge), count=n, same=same, expected=expected,
                           pOneSided=p, failed=None if p is None else p < .05))
    return result


def sentence(key):
    field, level = key.split("=")
    if field == "birth":
        if m := re.fullmatch(r"(partial|full)-gap-(\d+)", level):
            suffix = "year" if m[2] == "1" else "years"
            return f"The {'partial' if m[1]=='partial' else 'complete'} birth dates are {m[2]} {suffix} apart."
        return {"day-agree":"The full birth dates agree.", "month-agree":"The birth year and month agree.",
                "year-agree":"The stated birth years agree.", "within-year-different":"The dates share a year but disagree on the month or day."}.get(level, level)
    descriptions = {
        "gender":("The stated genders agree.", "The stated genders differ."),
        "country":("The listed country agrees with a customer country.", "The listed country differs from both nationality and residence."),
        "document":("Comparable document numbers agree.", "The document type and issuing country agree, but the numbers differ."),
        "address":("The normalised Taiwan addresses agree.", "The comparable Taiwan address records differ."),
        "work":("The stated employment details agree.", "The comparable employment details differ."),
        "other":("Other comparable identifiers or evidence agree.", "Other comparable evidence conflicts."),
        "role-age":("The customer could have been an adult in the office year.", "The customer would have been under 18 in the office year."),
        "title-gender":("The honorific agrees with customer gender.", "The honorific conflicts with customer gender."),
    }
    if field == "name":
        return {"NativeConflict":"Native-script names differ under agreeing romanisation.", "OneError":"The names differ by one edit.",
                "SameName":"The observed names receive the same-name grade.", "SameReading":"Different written names have the same reading."}.get(level,level)
    return descriptions[field][int(not (level == "agree" or level.endswith("-agree")))]


def arrange(key):
    prefix, level = key.split("=")
    group = ["document","name","gender","address","country","work","role-age","title-gender","other","birth"].index(prefix)
    digit = re.search(r"-(\d+)$", level)
    return group, level[:digit.start()] if digit else level, int(digit[1]) if digit else 0


def put(z, name, value):
    entry = zipfile.ZipInfo(name, (2026, 12, 3, 0, 0, 0))
    entry.compress_type = zipfile.ZIP_DEFLATED
    z.writestr(entry, value, compresslevel=7)


def csv_text(rows):
    buffer = io.StringIO(newline="")
    csv.writer(buffer,lineterminator="\n").writerows(rows)
    return buffer.getvalue()


def as_json(data):
    return json.dumps(data, ensure_ascii=False, allow_nan=False, separators=(",",":"))


def representative_mass(prior, list_type, grade, share=.05):
    p = prior.get(f"{list_type}/{grade}", prior[f"overall/{grade}"])
    return [(1-share)*(p["no"]+.5)/(p["totalNo"]+1),
            *(share*(v+.5)/(p["totalHit"]+len(p["hit"])) for v in p["hit"])]


def fictional(**fields):
    names=("birth","gender","country","document","address","work","other","role","title","name")
    levels=[fields.get(f,"missing") for f in names]
    return {"levels":levels, "strict":levels[-1],"mediumSupport":False}


def rounded(points, step):
    return int(math.copysign(math.floor(abs(points)/step+.5)*step, points))


def render(directory, results, destination):
    destination.mkdir(parents=True, exist_ok=True)
    policy = read(results / "policy.json")
    selected = policy["selection"]
    arm = next(a for a in arms() if a.key == selected)
    raw_pool = policy["confidence"]
    reg = patterns(directory, "reg")["results"]
    model = Scorecard(reg["rates"])
    prior = reg["fit"]["prior"]
    provenance = {}
    ref_meta = patterns(directory,"reg")
    for w in WORLDS:
        src = patterns(directory,w)
        validate(w,src,ref_meta)
        stamp = read(results / (w + ".provenance.json"))
        if stamp["world"] != w or stamp["input"] != checksum(directory/w/"scorecard.json") or stamp["output"] != checksum(results/(w+".json")):
            raise ValueError(f"{w} input or result has changed since measurement")
        provenance[w] = stamp
    reports = {w:read(results / (w+".json")) for w in WORLDS}
    pooled = {}
    for share in (.01,.05,.2):
        scenario=f"{share:g}/{share:g}"
        pooled[scenario] = {method:pool_confidence([reports[w][scenario][method] for w in ("reg", *FRESH)],model.weights)
                            for method in ("raw","held")}
    if pooled[COHORT]["raw"] != raw_pool:
        raise ValueError("The selection pool disagrees with the frozen policy.")
    tails = {scenario:{method:pooled_tails([reports[w][scenario][method] for w in FRESH])
                       for method in ("raw","held")} for scenario in pooled}
    rows, deltas = [], []
    proposed = defaultdict(Counter)
    for world in WORLDS:
        # Equal shares use overlapping Cases. Count observed proposal alternatives once per 5% cohort.
        data = reg if world == "reg" else patterns(directory, world)["results"]
        for key, options in data["scenarios"][COHORT]["proposalItems"].items():
            proposed[key].update(options)
    def display_order(key):
        counts = [raw_pool["items"][s][key] for s in ("Sanction","Other")]
        return -sum(c["right"] + c["wrong"] for c in counts), arrange(key)

    for key in sorted(model.weights,key=display_order):
        pts=rounded(model.weights[key],arm.step)
        sc,other=(raw_pool["items"][s][key] for s in ("Sanction","Other"))
        def flag(x): return "hold" if x["hold"] else "release"
        rows.append([key,pts,sentence(key),sc["right"],sc["wrong"],flag(sc),other["right"],other["wrong"],flag(other)])
    for key in sorted(proposed,key=arrange):
        pts=rounded(model.weights.get(key,0),arm.step)
        for desc in sorted(proposed[key]):
            base=0 if desc=="none" else float(desc.split("/")[-2])
            if abs(pts-base)>=5:
                deltas.append([key, "no product item" if desc=="none" else desc, f"{base:g}",pts,f"{pts-base:+g}"])
    doc=["# Evidence scorecard for open identity decisions",""]
    doc+=table(["Evidence item","Points","What the reader observes","Sanction right","Sanction wrong","Sanction status","Other right","Other wrong","Other status"],rows)
    doc+=["Counts refer to newly concluded Cases in seven 5% synthetic cohorts before holding items. Each evidence level counts once per Case across both its rounded local items and the exact terms that enter its offset, including evidence on competing candidates. Positive items can offset negative items in the same Case. Rows overlap. A release label means the pooled sample meets the specified bound for that group. Unseen levels, missing values and unsupported ratios contribute zero. The archive reports local and offset participation separately. A term rounding to zero locally can still enter the offset.","","## Bands and worked examples",""]
    doc+=[f"The regression selected the {100*arm.cut:g}% lower cut and {arm.step}-point rounding. Full-date agreement has likelihood ratio {math.exp(25/model.scale):.2f} and anchors +25 points. The scale is {model.scale:.6f} points per unit of natural log odds. Round individual item values to the nearest {arm.step} before adding them. To conclude NO_MATCH, the local item sum must be strictly below the row's band and the arm's guards must pass.","",
          "The table gives local-sum bands for a single candidate at a 5% list prior using the fitted list and observed name grade. The Election list uses the overall fit. The table treats a same-name row as ordinary same-name evidence and an other-name row as a one-edit name. The third decimal is for display. The tool uses the full-precision band. Different name evidence, additional candidates and held items can change the local band.",""]
    bands=[]
    for list_type in ("Sanction","PEP","RCA","News","Court","Election"):
        for grade,name in (("same-name","SameName"),("other-name","OneError")):
            mass=representative_mass(prior,list_type,grade)
            cut=arm.effective_cut(list_type=="Sanction")
            row=fictional(name=name)
            raw=model.case(mass,[row])[0]
            held=model.case(mass,[row],held=raw_pool["holds"]["Sanction" if list_type=="Sanction" else "Other"])[0]
            bands.append([list_type,grade,percent(cut),f"{raw.threshold(cut):.3f}",f"{held.threshold(cut):.3f}"])
    post = pooled[COHORT]["held"]["groups"]
    doc += [f"At 5% prevalence after holds, Sanction produced {post['Sanction']['right']} right and {post['Sanction']['wrong']} wrong new clearances. Its upper bound is {percent(post['Sanction']['upper95'])} against the 1% limit. Other lists produced {post['Other']['right']:,} right and {post['Other']['wrong']} wrong, with an upper bound of {percent(post['Other']['upper95'])} against 2%. The whole Sanction band is assigned {'within the confidence limit' if post['Sanction']['inBound'] else 'hold'}.",""]
    doc+=table(["List","Observed name grade","Cut","Band before holds","Band after holds"],bands)
    doc+=["For candidate i, let B be the list/cardinality offset. Its band is scale × log(cut / (1 − cut)) − B. When there is only one candidate, B equals scale × log(mass₁ / (mass₀ × name ratio)). With competing candidates, the offset incorporates their evidence and the fitted probabilities for each possible number of true candidates. This gives the unrounded 095 posterior exactly. Holding an item removes it from every candidate before computing the offset again. The guards and competing-candidate arithmetic are documented in the tool. [Measurement method](README.md#evidence-scorecard-098).","",
          "These three invented Cases start with open candidates and a positive list condition. The numbers below use the selected raw arm. Each candidate must pass for its Case to conclude NO HIT.",""]
    examples=[("PEP","other-name",[fictional(title="different",name="OneError")]),
              ("Court","same-name",[fictional(birth="partial-gap-2",address="conflict",name="SameName")]),
              ("News","other-name",[fictional(document="different",work="title-conflict",name="OneError"),
                                    fictional(birth="partial-gap-1",title="different",name="OneError")])]
    e=[]
    for num,(list_type,grade,subjects) in enumerate(examples,1):
        mass=representative_mass(prior,list_type,grade);cut=arm.effective_cut(False)
        raw=model.case(mass,subjects);hold=model.case(mass,subjects,held=raw_pool["holds"]["Other"])
        if not all(p.clears(arm,sanction=False) for p in raw):
            raise ValueError(f"Example {num} does not meet selected scorecard")
        for j,(pair,after) in enumerate(zip(raw,hold),1):
            e.append([f"{num}. {list_type} ({j}/{len(subjects)})",", ".join(f"{k} {v:+g}" for k,v in pair.item_points(arm.step)),pair.points(arm.step),
                      f"{pair.threshold(cut):.3f}","NO_MATCH","NO_MATCH" if after.clears(arm,sanction=False) else "REVIEW"])
    doc+=table(["Case and candidate","Retained items","Sum","Local band","Raw identity","After holds"],e)
    doc+=["## Cases and confidence",""]
    rr,band_bounds=[],[]
    for world,scenarios in reports.items():
        if world not in FRESH[1:]:
            for scenario,entries in scenarios.items():
                if world!="reg" and scenario not in (COHORT,"natural/0.05"):continue
                raw,held=entries["raw"],entries["held"]
                t=raw["today"]["overall"];m=raw["reference095"]["overall"];a=raw["arms"][selected]["overall"];h=held["arms"][selected]["overall"]
                rr.append([world,scenario,t["cases"],t["review"],m["review"],a["review"],h["review"],a["scorecardOnly"],a["modelOnly"],h["wrongNoHit"],h["wrongHit"]])
    doc+=table(["World","Share / prior","Cases","REVIEW today","095 model REVIEW","Raw points REVIEW","After holds REVIEW","Raw points only","Model only","Wrong NO HIT after holds","Wrong HIT after holds"],rr)
    for scenario,stages in pooled.items():
        for method,pool in stages.items():
            for scope,c in pool["groups"].items():
                band_bounds.append([scenario.split("/")[0],method,scope,c["right"],c["wrong"],c["unknown"],percent(c["upper95"]),"yes" if c["inBound"] else "no"])
    doc+=["The following bounds use only newly cleared Cases with known truth. Today's existing NO HIT answers do not increase that denominator. The full archive also gives bounds over all known NO HIT answers, wrong HIT, remaining REVIEW by cause, and both directions of disagreement for each measured arm.",""]
    doc+=table(["Hit share","Stage","List group","Right","Wrong","Unknown","One-sided 95% upper","Meets group limit"],band_bounds)
    doc+=["The arm was chosen on regression by disagreement with 095 at 1%. Item holds were learned from the pooled regression and six fresh seeds at 5%. Each Sanction item requires a one-sided 95% upper error bound of at most 1%. Other lists require at most 2%. Insufficient observations yield a hold. Results after holds on those same seven cohorts describe selection performance. Size changes, composition shifts and official rosters apply the frozen rule. These synthetic experiments do not estimate a bank's live error rate.","","## Calibration and open Cases",""]
    cal=[]
    for phase in ("raw","held"):
        for method in ("model","scorecard"):
            for scope in ("overall","Sanction","Other"):
                bs=[b for b in tails[COHORT][phase] if b["method"]==method and b["scope"]==scope and b["upperEdge"]<=arm.effective_cut(scope=="Sanction")]
                if not bs:continue
                cal.append([phase,method,scope,sum(v["count"] for v in bs),sum(v["same"] for v in bs),
                            f"{sum(v['expected'] for v in bs):.2f}",sum(v["failed"] is True for v in bs),sum(v["count"]==0 for v in bs)])
    doc+=table(["Six fresh seeds, 5%","Predictor","Scope","Eligible pairs","Observed same","Expected same","Failed bins","Empty bins"],cal)
    regsc=reports["reg"][COHORT]
    causes=sorted(regsc["held"]["causes"]["overall"].items(),key=lambda v:-v[1])
    doc+=table(["Most frequent remaining REVIEW causes at 5%","Cases"],causes[:8])
    doc+=["## Proposed points that differ by at least five","",
          "Comparison uses the actual product evidence items observed with each scorecard level in the measured 5% cohorts. One level can have multiple product values because the product distinguishes source, tolerance and precision. An observation with no proposed item has zero proposed points. Wide birth gaps can already trigger a direct decision before either score reaches an open Case.",""]
    doc+=table(["Scorecard evidence","Observed product item","Proposed","Measured","Difference"],deltas)
    doc+=["[All arms, per-item bounds, calibration bins, remaining REVIEW causes and frozen parameters](SCORECARD-COUNTS.zip). [Reproduction commands](README.md#evidence-scorecard-098)."]
    (destination/"SCORECARD.md").write_text("\n".join(doc)+"\n",encoding="utf-8")
    with zipfile.ZipFile(destination/"SCORECARD-COUNTS.zip","w") as z:
        metadata={k:v for k,v in reg.items() if k!="scenarios"}
        put(z,"provenance.json",as_json(provenance));put(z,"fit.json",as_json(metadata));put(z,"policy.json",as_json(policy));put(z,"pooled.json",as_json(pooled));put(z,"calibration.json",as_json(tails))
        pooled_grid = [["share/prior","arm","scope","newRight","newWrong","newUnknown","upper95"]]
        for scenario in pooled:
            for arm_key in reports["reg"][scenario]["raw"]["arms"]:
                for scope in ("Sanction","Other","overall"):
                    group = [reports[w][scenario]["raw"]["arms"][arm_key][scope] for w in ("reg",*FRESH)]
                    right,wrong,unknown=(sum(row[k] for row in group) for k in ("newRight","newWrong","newUnknown"))
                    pooled_grid.append([scenario,arm_key,scope,right,wrong,unknown,upper95(wrong,right+wrong)])
        put(z,"pooled-arms.csv",csv_text(pooled_grid))
        fields=list(reports["reg"][COHORT]["raw"]["arms"][selected]["overall"])
        summary=[["world","share/prior","stage","arm","scope",*fields]]
        for world,rep in reports.items():
            put(z,world+".json",as_json(rep))
            for scenario,pair in rep.items():
                for stage,r in pair.items():
                    for name,scopes in r["arms"].items():
                        for scope,counts in scopes.items():
                            summary.append([world,scenario,stage,name,scope,*(counts[k] for k in fields)])
        put(z,"arms.csv",csv_text(summary))
        put(z,"proposed-points.csv",csv_text([["level","source/code","proposed","measured","difference"],*deltas]))
    print(f"{len(summary)-1} arm/scope rows; {len(model.weights)} evidence levels",flush=True)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ("directory","results","destination"):
        parser.add_argument(name,type=Path)
    config=parser.parse_args()
    render(config.directory,config.results,config.destination)
