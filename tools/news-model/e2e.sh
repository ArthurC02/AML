#!/bin/bash
set -euo pipefail
if [[ ${1:-} == --help || ${1:-} == -h ]]; then echo "usage: e2e.sh <tag> [pair]"; exit 0; fi
tag=${1:?usage: e2e.sh <tag> [pair]}; pair=${2:-aml43-pair}
absolute() {
    if command -v cygpath >/dev/null; then cygpath -am -- "$1"
    elif [[ $1 == /* ]]; then printf '%s\n' "$1"
    else printf '%s/%s\n' "$PWD" "$1"; fi
}
AML_TRAIN=$(absolute "${AML_TRAIN:?set AML_TRAIN}")
AML_EVAL=$(absolute "${AML_EVAL:?set AML_EVAL}")
AML_DATA=$(absolute "${AML_DATA:?set AML_DATA}")
interpreter=${AML_PY:-$AML_TRAIN/.venv/Scripts/python.exe}
if [[ $interpreter != */* && $interpreter != *\\* && ! -f $interpreter ]]; then interpreter=$(command -v "$interpreter"); fi
AML_PY=$(absolute "$interpreter")
export AML_TRAIN AML_EVAL AML_DATA AML_PY
HERE=$(cd "$(dirname "$0")" && pwd)
if [[ -d "$pair" ]]; then P=$(absolute "$pair"); else P=$AML_TRAIN/measurements/$pair; fi
PROJ=$HERE/../Aml.NewsEval; EV=$PROJ/bin/Release/net10.0/Aml.NewsEval.dll
dotnet build "$PROJ/Aml.NewsEval.csproj" -c Release --verbosity quiet
cd "$AML_EVAL"
if [[ ! -f "$P/cache/tags-dev.jsonl" ]]; then dotnet "$EV" "$P" dev tagcache "cache=$P/cache"; fi
for split in dev dev2; do
    if [[ $split == dev ]]; then
        args=(dev cached "cache=$P/cache" "idsref=$AML_TRAIN/measurements/ner-ascii-validation/token-ids-dev.jsonl")
        dump="e2e-dev1-$tag.tsv"; gold=("$split" "$dump" 0.4 "$AML_DATA/labels/review-current/fix/")
    else
        args=(train "cache=$P/cache-dev2")
        dump="e2e-dev2-$tag.tsv"; gold=("$split" "$dump" 0.4)
    fi
    dotnet "$EV" "$P" "${args[@]}" e2e min=0.4 "dump=$dump"
    "$AML_PY" -I -X utf8 "$HERE/score_role_event.py" "$split" "$dump.pv"
    "$AML_PY" -I -X utf8 "$HERE/gold_merge.py" "${gold[@]}" | sed -n "2,3s/^/$split | /p"
done
