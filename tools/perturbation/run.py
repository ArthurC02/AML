"""Run the two invented Case sets in an isolated build of the API test host."""
import json
import os
from pathlib import Path
import subprocess
import sys

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


def run(out):
    if out.is_relative_to(ROOT):
        sys.exit("Choose a new directory outside the repository")
    out.mkdir(parents=True)
    cache = out / "empty"
    cache.mkdir()
    build = out / "build"
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("AML_") and "__" not in k}
    env.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1",
               NO_PROXY="127.0.0.1,localhost", no_proxy="127.0.0.1,localhost")
    with (out / "build.log").open("w") as log:
        subprocess.run(["dotnet", "build", "tests/Aml.Tests/Aml.Tests.csproj", "--artifacts-path", build,
                        f"-p:CustomAfterMicrosoftCommonTargets={HERE / 'Measure.targets'}",
                        f"-p:RestoreSources={cache}", "-p:NuGetAudit=false"],
                       cwd=ROOT, env=env, stdout=log, stderr=subprocess.STDOUT, check=True)
    for name, size in (("factors", 290), ("situations", 102)):
        folder = out / name
        folder.mkdir()
        cases = __import__(name).S
        if len(cases) != size or len({s["id"] for s in cases}) != size:
            raise ValueError(f"Unexpected {name} set")
        (folder / "scenarios.json").write_text(json.dumps(cases, ensure_ascii=False), encoding="utf8")
        cases.clear()
        with (folder / "run.log").open("w") as log:
            subprocess.run(["dotnet", build / "bin/Aml.Tests/debug/Aml.Tests.dll", "-class",
                            "Aml.Tests.E2E.Cases.ScenarioRun", "-noLogo"], cwd=ROOT,
                           env=dict(env, AML_SCENARIOS=str(folder)), stdout=log,
                           stderr=subprocess.STDOUT, check=True, timeout=600)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("Usage: python tools/perturbation/run.py NEW_OUTPUT_DIRECTORY")
    directory = Path(sys.argv[1]).resolve()
    run(directory)
    sys.stdout.reconfigure(encoding="utf8")
    from measure import summarize
    summarize(directory)
