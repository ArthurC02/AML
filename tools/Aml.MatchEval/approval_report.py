"""Render the three reader tables from handoff 100's archived counts."""
from approval_card import HERE, WORLDS, archived

LABELS = {
    "near-name": "a name one edit apart", "native-name": "different native names with the same romanisation",
    "title-gender": "an opposite-gender honorific", "office-age": "an office or event before age 18",
    "birth-outside": "birth years over two apart on an open comparison",
    "document-different": "different numbers on comparable documents", "country-different": "different countries",
    "document-agree": "matching documents", "birth-support": "supporting birth dates",
    "address-support": "a matching timed address", "association-support": "a supporting association",
}


def sentence(signature):
    readings = [" and ".join(LABELS[k] for k in part.split("+")) for part in signature.split("|")]
    return "Each candidate shows " + " / ".join(readings) + "." if len(readings) > 1 else readings[0].capitalize() + "."


def render():
    archive = HERE / "APPROVAL-CARD-COUNTS.zip"
    pooled = archived(archive, "pooled.json")["0.05/0.05"]
    policy = archived(archive, "policy.json")
    lines = ["# A short identity scorecard for approval", "",
             "Candidate for independent verification. Six fresh synthetic seeds, 5% target share. A Case clears only when every outstanding candidate clears. At least two independent differences are required. A medium or stronger support blocks clearance. The inclusive cut is −10 for other lists and −20 for Sanction.", "",
             "| What the reader can observe | Points | Newly concluded Cases, right / wrong |",
             "|---|---:|---:|"]
    for key, item in policy["items"].items():
        counts = pooled["items"]["overall"].get(key, {})
        distinct = list(dict.fromkeys(item["points"].values()))
        points = " / ".join(f"{v:+d}" if v else "0" for v in distinct)
        if key == "near-name":
            points = "−10 one edit / 0 same reading"
        if key == "birth-support":
            points = "+25 day or month / +15 year / +10 tolerance¹"
        if key == "address-support":
            points = "+5 district / +15 house number¹"
        lines.append(f"| {item['sentence']} | {points} | {counts.get('right',0):,} / {counts.get('wrong',0):,} |")
    lines += ["", "¹ Support qualified from text can receive fewer points for source quality. Item counts overlap. A missing value, address/employer/location difference, or gender/nationality/name agreement scores zero.", "",
              "| Evidence in each newly concluded Case | Right | Wrong |", "|---|---:|---:|"]
    signatures = sorted(pooled["combinations"]["overall"].items(), key=lambda pair: -sum(pair[1][k] for k in ("right","wrong","unknown")))
    for sig, counts in signatures[:8]:
        lines.append(f"| {sentence(sig)} | {counts['right']:,} | {counts['wrong']:,} |")
    if len(signatures) > 8:
        rest = [v for _,v in signatures[8:]]
        lines.append(f"| All {len(rest)} remaining combinations | {sum(v['right'] for v in rest):,} | {sum(v['wrong'] for v in rest):,} |")
    lines += ["", "| Method | REVIEW left | Wrong NO HIT, Sanction (upper 95%) | Wrong NO HIT, other (upper 95%) | Wrong HIT |",
              "|---|---:|---:|---:|---:|"]
    for key, name in (("today","Product today"), ("model095","095 model"), ("card098","098 rounded card"),
                      ("card098Held","098 after item holds"), ("approval","100 short card")):
        a = pooled["arms"][key]
        def error(scope):
            x = a[scope]
            ratio = x["wrongNoHitUpper95"]
            return f"{x['wrongNoHit']} ({ratio:.2%})" if ratio is not None else "0 (no known outcomes)"
        lines.append(f"| {name} | {a['overall']['review']:,} | {error('Sanction')} | {error('Other')} | {a['overall']['wrongHit']:,} |")
    p = pooled["principles"]["all"]["overall"]
    lost, gained = p.get("lost",0), p.get("gained",0)
    lines += ["", f"Honouring rule 2 on the same 098 Cases lost {lost:,} conclusions and gained {gained:,}, leaving {lost-gained:,} fewer conclusions overall.", "",
              "Isolating each principle gives the following lost / gained counts. " + ", ".join(
                  f"{k.replace('-',' ')} {v['overall'].get('lost',0):,} / {v['overall'].get('gained',0):,}"
                  for k,v in pooled["principles"].items() if k not in ("all","approval-vs-free","approval-vs-095")) + ". The counts overlap.", "",
              f"The results table covers {a['overall']['cases']:,} Cases. Bounds use concluded NO HIT Cases with known truth in the indicated list group. The counts archive contains all three shares, individual seeds, size and density changes, both official rosters, and birth-evidence paths. See the [measurement method](README.md#approval-card).", ""]
    unknown = a["overall"]["newUnknown"]
    if unknown:
        lines.append(f"An additional {unknown:,} new clearances have unknown truth and are excluded from the right/wrong columns.")
    paths = pooled["birthPaths"]["overall"]["paths"]
    scored = {k: v["scoredNegative"] for k, v in paths.items() if v.get("scoredNegative")}
    veto = sum(v.get("yearGapOverTwo", 0) for k, v in paths.items() if "/veto/" in k)
    reasons = pooled["birthReasons"]
    stage = sum(n for k, n in reasons.items() if k == "context/context-review/REVIEW/stage3-row-6")
    lines += ["**Open birth-year comparisons.** Scored candidate appearances by source and product route: " +
              (", ".join(f"{k.split('/')[0] + ' (' + k.split('/')[1] + ')'} {n:,}" for k, n in sorted(scored.items())) or "none") +
              f". All other routes contributed zero scored appearances. Context rows carry a year from the measurement's attached evidence. "
              f"The product left {stage:,} such comparisons at stage 3 row 6. "
              f"It already vetoed {veto:,} candidate appearances with years over two apart; these contributed zero new conclusions.", ""]
    risks = []
    for world in WORLDS:
        for share, result in archived(archive, world + ".json").items():
            group = result["arms"]["approval"]
            if group["overall"]["wrongNoHit"] or group["overall"]["wrongHit"]:
                risks.append((world, share, group))
    if risks:
        worst = max(risks, key=lambda r: r[2]["overall"]["wrongNoHit"])
        world, share, groups = worst
        lines += [f"**Stress results.** {len(risks)} world/share combinations had a wrong verdict. "
                  f"The largest wrong NO HIT count in one run was {groups['overall']['wrongNoHit']} "
                  f"({world}, target share {share.split('/')[0]}), including {groups['Sanction']['wrongNoHit']} Sanction. "
                  "Worlds and shares reuse Cases.", ""]
    (HERE / "APPROVAL-CARD.md").write_text("\n".join(lines), encoding="utf-8")


if __name__ == "__main__":
    render()
