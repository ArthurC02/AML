#!/usr/bin/env bash
set -eu
runner="$(dirname "$0")/run_job.sh"
scratch=$(mktemp -d)
trap 'rm -rf "$scratch"' EXIT
trap 'cat "$output" >&2' ERR
export AML_COLAB_HOME="$scratch/home"
mkdir "$AML_COLAB_HOME"
touch "$AML_COLAB_HOME/jcodexbackup.part.00"

check_ok() {
  local output=$1 dest=$2
  grep -q 'Retrying the completed job download' "$output"
  grep -qx DONE "$dest/done.txt"
  grep -qx 1 "$dest/out/r.txt"
  grep -qx 'dry run' "$dest/log.txt"
  awk '/VERIFIED and extracted/ {verified=NR} /sh -c "colab stop / {stop=NR}
       END {exit !(verified && stop > verified)}' "$output"
}

check_fail() {
  local scenario=$1 code=$2 output=$3
  if [[ $scenario != backup-interrupt ]]; then
    [[ $code == 4 ]]
    grep -q 'Retrying the completed job download' "$output"
  else
    [[ $code == 130 ]]
  fi
  if grep -q 'sh -c "colab stop ' "$output"; then exit 1; fi
  grep -q 'Backup unverified. Leaving amlcodexbackup open for recovery.' "$output"
  grep -q '^\[amlcodexbackup\] .*Hardware:' "$output"
}

for scenario in backup-once backup-never backup-interrupt backup-no-marker backup-no-log backup-no-weight; do
  output="$scratch/$scenario.log"
  dest="$scratch/$scenario"
  required=(--require-file=out/r.txt)
  if [[ $scenario == backup-no-weight ]]; then
    mkdir -p "$dest/out"
    echo 'from an earlier run' > "$dest/out/weights.bin"
    required+=(--require-file=out/weights.bin)
  fi
  code=0
  AML_DRY_SIM="$scenario" bash "$runner" codexbackup T4 "$dest" --dry-run "${required[@]}" >"$output" 2>&1 || code=$?
  if [[ $scenario == backup-once ]]; then
    [[ $code == 0 ]]
    check_ok "$output" "$dest"
  else
    check_fail "$scenario" "$code" "$output"
  fi
  echo "$scenario: exit $code"
done
