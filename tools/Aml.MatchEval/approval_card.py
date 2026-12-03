"""Export, measure and replay the frozen handoff 100 synthetic scorecard."""
import argparse
import json
import tempfile
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
import zipfile

from scorecard import HERE, FRESH, WORLDS, checksum, export, read, save, validate


def archived(archive, member):
    with zipfile.ZipFile(archive) as bundle:
        return json.loads(bundle.read(member))


def measure_world(job):
    from approval_math import ApprovalCard
    from approval_measure import measure
    from scorecard_math import Scorecard, arms
    directory, output, world = job
    source = directory / world / "approval-card.json"
    data = read(source)
    validate(world, data, read(directory / "reg" / source.name), "approval-card")
    previous = HERE / "SCORECARD-COUNTS.zip"
    fit = archived(previous, "fit.json")
    if any(fit[k] != data["results"][k] for k in ("fit", "rates")):
        raise ValueError("Export uses different training rates")
    policy = archived(previous, "policy.json")
    selected = next(a for a in arms() if a.key == policy["selection"])
    model = Scorecard(fit["rates"])
    card = ApprovalCard(fit["rates"])
    thresholds = card.thresholds(.05)
    original = archived(previous, world + ".json")
    results = {}
    for share, scenario in data["results"]["scenarios"].items():
        row = measure(scenario["patterns"], model, card, thresholds, selected, policy["confidence"]["holds"])
        old = original[share]
        comparisons = dict(today=old["raw"]["today"], model095=old["raw"]["reference095"],
                           card098=old["raw"]["arms"][selected.key], card098Held=old["held"]["arms"][selected.key])
        for arm, scopes in comparisons.items():
            for scope, baseline in scopes.items():
                for field in ("cases", "review", "wrongNoHit", "rightNoHit", "unknownNoHit", "wrongHit", "rightHit", "unknownHit",
                              "newRight", "newWrong", "newUnknown"):
                    if row["arms"][arm][scope][field] != baseline[field]:
                        raise ValueError(f"Baseline changed: {world} {share} {scope} {arm} {field}")
        reasons = Counter()
        for pattern in scenario["patterns"]:
            for candidate in pattern["rows"]:
                evidence = candidate["approval"]
                if evidence["birthYearGapOverTwo"] and evidence["birthOutsideTolerance"]:
                    detail = evidence["hardConflict"] or f"stage3-row-{evidence['stage3Row']}"
                    key = "/".join((evidence["birthSource"], evidence["birthPath"], candidate["direct"], detail))
                    reasons[key] += pattern["count"]
        row["birthReasons"] = dict(reasons)
        results[share] = row
    save(output / (world + ".json"), results)
    save(output / (world + ".source.json"), dict(seed=data["seed"], sources=data["sources"],
         parameterSha256=data["parameterSha256"], tableSha256=data["tableSha256"], inputSha256=checksum(source)))
    if world == "reg":
        save(output / "policy.json", dict(items=card.items, thresholds=thresholds,
             parentArchiveSha256=checksum(previous), parentArm=selected.key))
    print(world + " measured", flush=True)


def package(output):
    from approval_measure import pool
    fresh = [read(output / (world + ".json")) for world in FRESH]
    save(output / "pooled.json", {s: pool([r[s] for r in fresh]) for s in fresh[0]})
    reg = read(output / "reg.json")
    save(output / "reg-and-fresh.json", {s: pool([reg[s], *(r[s] for r in fresh)]) for s in reg})
    with tempfile.TemporaryDirectory(dir=HERE) as scratch:
        target = Path(scratch) / "APPROVAL-CARD-COUNTS.zip"
        with zipfile.ZipFile(target, "w") as archive:
            for name in ["policy", "pooled", "reg-and-fresh", *WORLDS, *(w + ".source" for w in WORLDS)]:
                filename = name + ".json"
                archive.writestr(zipfile.ZipInfo(filename), (output / filename).read_bytes(),
                                 compress_type=zipfile.ZIP_DEFLATED)
        target.replace(HERE / target.name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    for action in ("export", "measure", "replay"):
        sub = commands.add_parser(action)
        sub.add_argument("directory", type=Path)
        if action != "export":
            sub.add_argument("output", type=Path)
        sub.add_argument("--jobs", type=int, default=2)
        if action == "export":
            sub.add_argument("--worlds", nargs="+", choices=WORLDS, default=list(WORLDS))
            sub.add_argument("--fit", type=Path)
    args = parser.parse_args()
    if args.jobs < 1:
        parser.error("--jobs must be positive")
    if args.action == "export":
        export(args, "approval-card")
    elif args.action == "replay":
        measure_world((args.directory, args.output, "reg"))
        for name in ("reg.json", "policy.json"):
            if read(args.output / name) != archived(HERE / "APPROVAL-CARD-COUNTS.zip", name):
                raise ValueError("Regression replay differs in " + name)
        print("Regression matches archived counts and policy.")
    else:
        with ProcessPoolExecutor(max_workers=args.jobs) as workers:
            list(workers.map(measure_world, [(args.directory, args.output, world) for world in WORLDS]))
        package(args.output)


if __name__ == "__main__":
    main()
