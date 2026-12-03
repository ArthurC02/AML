"""Export synthetic Case counts and measure the 098 scorecard with frozen 095 rates."""
import argparse
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import zipfile

HERE = Path(__file__).resolve().parent
COHORT = "0.05/0.05"
FRESH = ["fresh", *(f"seed{s}" for s in range(28, 33))]
WORLDS = {
    "reg": [], "fresh": ["seed=27"], "small": ["profiles=7500"],
    "large": ["profiles=500000"], "crowded": ["density=crowded"],
    **{w: ["seed=27", f"table={HERE / ('third-world-' + w + '.json')}"] for w in ("double", "half", "shift")},
    "ofac": ["source=ofac"], "tw-cec": ["source=tw-cec"],
    **{f"seed{s}": [f"seed={s}"] for s in range(28, 33)},
}


def read(path):
    with path.open(encoding="utf-8") as stream:
        return json.load(stream)


def save(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile("w", encoding="utf-8", dir=path.parent, delete=False) as stream:
        try:
            json.dump(value, stream, separators=(",", ":"), allow_nan=False)
        except BaseException:
            stream.close()
            Path(stream.name).unlink(missing_ok=True)
            raise
    os.replace(stream.name, path)


def export(args, experiment="scorecard"):
    env = dict(os.environ)
    env.setdefault("DOTNET_PROCESSOR_COUNT", "3")
    with tempfile.TemporaryDirectory() as scratch:
        fit = args.fit
        if fit is None:
            fit = Path(scratch) / "score-items.json"
            with zipfile.ZipFile(HERE / "SCORE-ITEMS-COUNTS.zip") as z:
                fit.write_bytes(z.read("reg.json"))
        dll = HERE / "bin/Release/net10.0/Aml.MatchEval.dll"

        def run(world):
            command = ["dotnet", str(dll), experiment, f"model={fit.resolve()}",
                       *WORLDS[world], f"out={args.directory / world}"]
            subprocess.run(command, env=env, stdout=subprocess.DEVNULL, check=True)
            print(f"{world} exported", flush=True)

        with ThreadPoolExecutor(max_workers=args.jobs) as pool:
            list(pool.map(run, args.worlds))


def patterns(directory, world):
    return read(directory / world / "scorecard.json")


def checksum(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def validate(world, data, reference, experiment="scorecard"):
    options = dict(arg.split("=",1) for arg in WORLDS[world])
    expected = {"experiment":experiment, "caseWorld":"corrected", "mode":"frozen",
                "seed":int(options.get("seed",20261202)), "density":options.get("density","population"),
                "requestedProfiles":int(options.get("profiles",50000)), "source":options.get("source","world")}
    if expected["source"] == "world":
        expected["cases"] = 10000
    table = options.get("table")
    expected["tableSha256"] = hashlib.sha256(Path(table).read_text(encoding="utf-8").encode()).hexdigest() if table else None
    for k,v in expected.items():
        if data.get(k) != v:
            raise ValueError(f"{world} has unexpected {k}")
    for key in ("parameterSha256","dependence"):
        if data[key] != reference[key]:
            raise ValueError(f"{world} uses different {key}")
    for key in ("fit","rates"):
        if data["results"][key] != reference["results"][key]:
            raise ValueError(f"{world} uses a different frozen {key}")


def measure_world(job):
    from scorecard_math import Scorecard
    from scorecard_measure import measure_scenario
    directory, output, world, selection, holds = job
    data = patterns(directory, world)
    validate(world, data, patterns(directory,"reg"))
    model = Scorecard(data["results"]["rates"])
    report = {}
    for key, scenario in data["results"]["scenarios"].items():
        report[key] = {
            "raw": measure_scenario(scenario["patterns"], model, selection=selection, full_grid=True),
            "held": measure_scenario(scenario["patterns"], model, selection=selection, holds=holds, full_grid=False),
        }
    path = output / (world + ".json")
    save(path, report)
    save(output / (world + ".provenance.json"), {"world":world,
         "input":checksum(directory/world/"scorecard.json"),"output":checksum(path),
         "seed":data["seed"],"sources":data["sources"],"parameterSha256":data["parameterSha256"],
         "tableSha256":data["tableSha256"]})
    print(f"{world} measured", flush=True)


def measure(args):
    from scorecard_math import Scorecard
    from scorecard_measure import measure_scenario, pool_confidence
    directory, output = args.directory, args.output
    regression = patterns(directory, "reg")
    validate("reg",regression,regression)
    model = Scorecard(regression["results"]["rates"])
    first = measure_scenario(regression["results"]["scenarios"][COHORT]["patterns"], model)
    selection = first["selection"]
    pool_rows = [first]
    for world in FRESH:
        data = patterns(directory, world)
        validate(world,data,regression)
        pool_rows.append(measure_scenario(data["results"]["scenarios"][COHORT]["patterns"], model,
                                          selection=selection, full_grid=False))
    confidence = pool_confidence(pool_rows, model.weights)
    holds = confidence["holds"]
    save(output / "policy.json", {"selection": selection, "confidence": confidence})
    jobs = [(directory, output, world, selection, holds) for world in WORLDS]
    with ProcessPoolExecutor(max_workers=args.jobs) as pool:
        list(pool.map(measure_world, jobs))


def replay(args):
    directory, output = args.directory, args.output
    with zipfile.ZipFile(args.archive) as z:
        policy = json.loads(z.read("policy.json"))
        expected = json.loads(z.read("fit.json"))
        stored = json.loads(z.read("reg.json"))
    reg = patterns(directory,"reg")
    validate("reg",reg,reg)
    if any(expected[k] != reg["results"][k] for k in ("fit","rates")):
        raise ValueError("Regression export differs from the scorecard training fit")
    measure_world((directory,output,"reg",policy["selection"],policy["confidence"]["holds"]))
    if read(output/"reg.json") != stored:
        raise ValueError("Regression replay differs from the archived Case results")
    print("regression replay matches every archived arm",flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(required=True)
    exp = sub.add_parser("export")
    exp.add_argument("directory", type=Path)
    exp.add_argument("--fit", type=Path)
    exp.add_argument("--worlds", nargs="+", choices=list(WORLDS), default=list(WORLDS))
    exp.add_argument("--jobs", type=int, default=2)
    exp.set_defaults(action=export)
    run = sub.add_parser("measure")
    run.add_argument("directory", type=Path)
    run.add_argument("output", type=Path)
    run.add_argument("--jobs", type=int, default=2)
    run.set_defaults(action=measure)
    replay_parser = sub.add_parser("replay")
    replay_parser.add_argument("directory",type=Path)
    replay_parser.add_argument("output",type=Path)
    replay_parser.add_argument("--archive",type=Path,default=HERE/"SCORECARD-COUNTS.zip")
    replay_parser.set_defaults(action=replay,jobs=1)
    args = parser.parse_args()
    if args.jobs < 1:
        parser.error("--jobs must be positive")
    args.action(args)


if __name__ == "__main__":
    main()
