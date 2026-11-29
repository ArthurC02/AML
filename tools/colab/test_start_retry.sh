#!/usr/bin/env bash
# Run the handoff 002 contract against the simulated VM, with isolated upload and download folders.
set -eu
runner="$(dirname "$0")/run_job.sh"
scratch=$(mktemp -d)
trap 'rm -rf "$scratch"' EXIT
export AML_COLAB_HOME="$scratch/home"
mkdir "$AML_COLAB_HOME"
touch "$AML_COLAB_HOME/jcodexcheck.part.00"

check() {
  local scenario=$1 expected=$2 new=$3 starts=$4 stops=$5 code=0
  local output="$scratch/$scenario.log" dest="$scratch/$scenario"
  AML_DRY_SIM="$scenario" bash "$runner" codexcheck T4 "$dest" --dry-run >"$output" 2>&1 || code=$?
  if [[ $code != "$expected" ]] ||
     [[ $(grep -c 'sh -c "colab new ' "$output" || true) != "$new" ]] ||
     [[ $(grep -c 'sh -c "colab exec .* -f startcodexcheck.py' "$output" || true) != "$starts" ]] ||
     [[ $(grep -c 'sh -c "colab stop ' "$output" || true) != "$stops" ]]; then
    cat "$output" >&2
    return 1
  fi
  awk '/^DRY: clean this runner/ {clean=NR}
       /^== colab sessions/ {listing=NR}
       END {exit !(clean && listing > clean)}' "$output"
  if [[ $expected == 0 ]]; then
    grep -qx DONE "$dest/done.txt"
    grep -qx 'dry run' "$dest/log.txt"
    grep -qx 1 "$dest/out/r.txt"
  fi
  echo "$scenario: exit $code, creates $new, starts $starts, stops $stops"
}

check start-twice 0 1 3 1
check start-never 2 1 5 1
check new-once 0 2 1 1
check new-never 1 3 0 0
check new-unknown 1 1 0 1
