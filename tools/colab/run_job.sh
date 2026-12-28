#!/bin/bash
export MSYS_NO_PATHCONV=1
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
DRY=0; REUSE=0; args=(); required=(done.txt log.txt)
for a in "$@"; do
  case $a in
    --dry-run) DRY=1 ;;
    --reuse) REUSE=1 ;;
    --require-file=*) file=${a#*=}
      case "/$file/" in *//*|*/../*|*/./*) echo "required file must be a relative archive path"; exit 64;; esac
      required+=("$file") ;;
    *) args+=("$a") ;;
  esac
done
set -- "${args[@]}"
[ $# -ge 3 ] || { echo "usage: run_job.sh <name> <T4|L4> <download dir> [stall seconds] [max seconds] [--reuse] [--dry-run] [--require-file=<path> ...]"; exit 64; }
N=$1; GPU=$2; STALL=${4:-2700}; MAX=${5:-43200}; PEEK=${AML_COLAB_PEEK:-180}
[[ $N =~ ^[A-Za-z0-9_-]+$ ]] || { echo "name: letters, digits, _ and - only"; exit 64; }
case $GPU in T4|L4) ;; *) echo "gpu must be T4 or L4"; exit 64;; esac
[[ "$STALL$MAX$PEEK" =~ ^[0-9]+$ ]] || { echo "stall, max and AML_COLAB_PEEK are seconds"; exit 64; }
unix() { cygpath -u "$1" 2> /dev/null || echo "$1"; }
H=$(unix "${AML_COLAB_HOME:-$(python -c 'import tempfile; print(tempfile.gettempdir(), end="")')/colab/home}"); DL=$(unix "$3")
S=aml$N

if [ $DRY = 0 ]; then
  runner_id="$$-$(date +%s)-$RANDOM-$RANDOM"
  cx() { timeout ${2:-900} docker exec -i -e AML_RUNNER_ID="$runner_id" -e OAUTHLIB_RELAX_TOKEN_SCOPE=1 -w /home/colab colab sh -c "$1 < /dev/null" 2>&1; }
  cleanup_execs() { timeout 30 docker exec -i colab python3 - cleanup "$runner_id" "$S" < "$SCRIPT_DIR/run_job_checks.py"; }
else
  . "$SCRIPT_DIR/run_job_sim.sh"
  init_sim
fi

listed() { local o; o=$(cx "colab sessions" 300) || return 2
  echo "$o" | awk -v s="[$S]" '$1 == s {f = 1} /^\[colab\] No active sessions found/ || / \| Hardware: / {ok = 1} END {exit f ? 0 : ok ? 1 : 2}'; }
stopped=0; unconfirmed=0; backup_pending=0
stop() { echo "STOPPING SESSION: $1"; stopped=1; local n r
  for n in 1 2 3 4 5; do
    cx "colab stop -s $S" | tail -1; listed; r=$?
    [ $r = 1 ] && { echo "session gone"; return 0; }
    [ $r = 2 ] && echo "colab sessions gave no normal listing (try $n)"
    sleep 20
  done
  unconfirmed=1; echo "SESSION MAY STILL BE RUNNING: $S (stop it by hand and check colab sessions)"; return 1; }
finish() { local result=$?
  if [ "$backup_pending" = 1 ]; then echo "Backup unverified. Leaving $S open for recovery."
  elif [ "$stopped" = 0 ]; then stop "runner exited without stopping"; fi
  if ! cleanup_execs; then echo "could not clean up this runner's colab exec processes" >&2; [ "$result" != 0 ] || result=1; fi
  echo "== colab sessions $(date +%H:%M)"; cx "colab sessions" 300
  [ $DRY = 1 ] && rm -rf "$D"; [ $unconfirmed = 0 ] || { echo "exit 7: session stop not confirmed"; exit 7; }; exit "$result"; }
trap finish EXIT
trap 'echo interrupted; exit 130' INT TERM HUP

ensure_session() {
  local r=$1 n created
  [ $r = 1 ] || return 0
  for n in 1 2 3; do
    created=$(cx "colab new -s $S --gpu $GPU"); echo "$created" | tail -1
    listed; r=$?
    [ $r = 0 ] && return 0
    [ $r = 2 ] && { stop "could not confirm session after colab new"; exit 1; }
    [[ $created == *"Service Unavailable"* ]] || { stop "no session after colab new"; exit 1; }
    [ $n = 3 ] && { echo "no session after colab new"; stopped=1; exit 1; }
    sleep 120
  done
}

upload_parts() {
  local p ok n
  for p in $(cd "$H" && ls j$N.part.*); do
    ok=0; for n in 1 2 3 4 5; do cx "colab upload -s $S $p $p > /dev/null 2>&1 && echo UPOK" | grep -q UPOK && { ok=1; break; }; sleep 20; done
    [ $ok = 1 ] || { stop "upload failed $p"; exit 1; }
  done
  echo "uploaded $(date +%H:%M)"
}

start_job() {
  local n st
  for n in 1 2 3 4 5; do
    echo "start attempt $n/5"
    st=$(cx "colab exec -s $S -f start$N.py --timeout 90" 150 | tr -d '\r' | grep -Ex "(STARTED|ALREADY) job$N" | tail -1)
    [ -n "$st" ] && { echo "$st"; return 0; }
    [ $n = 5 ] && { stop "start failed"; exit 2; }
    sleep 10
  done
}

download_part() {
  local k=$1 want=$2 f t
  f=$(printf "out$N.part.%02d" $k)
  for t in 1 2 3 4 5; do
    rm -f "$H/dl$N/$f"
    cx "colab download -s $S /content/$f dl$N/$f > /dev/null 2>&1 && echo DLOK" 600 | grep -q DLOK && [ "$(md5sum "$H/dl$N/$f" | cut -c1-32)" = "$want" ] && return 0
    echo "part $f failed or md5 mismatch (try $t)"; sleep 20
  done
  echo "download failed $f"; return 1
}

fetch() {
  local packed="" n sha np k f want
  for n in 1 2 3; do packed=$(cx "colab exec -s $S -f pack$N.py --timeout 600" 700 | grep -E "^(PART|PACKED) "); echo "$packed" | grep -q "^PACKED " && break; packed=""; sleep 30; done
  [ -n "$packed" ] || { echo "pack failed"; return 1; }
  sha=$(echo "$packed" | grep "^PACKED " | tail -1 | awk '{print $2}'); np=$(echo "$packed" | grep "^PACKED " | tail -1 | awk '{print $4}')
  echo "packed $(echo "$packed" | grep "^PACKED " | tail -1 | awk '{print $3}') bytes in $np parts $sha"
  [ "$(echo "$packed" | grep -c "^PART ")" = "$np" ] || { echo "part list incomplete"; return 1; }
  rm -rf "$H/dl$N" && mkdir -p "$H/dl$N"
  for k in $(seq 0 $((np - 1))); do
    f=$(printf "out$N.part.%02d" $k); want=$(echo "$packed" | awk -v f=$f '$1 == "PART" && $2 == f {print $3}')
    download_part "$k" "$want" || return 1
  done
  for k in $(seq 0 $((np - 1))); do cat "$H/dl$N/$(printf "out$N.part.%02d" $k)"; done > "$H/dl$N/out$N.tar"
  [ "$(sha256sum "$H/dl$N/out$N.tar" | cut -c1-64)" = "$sha" ] || { echo "sha mismatch of the joined archive"; return 1; }
  if [ "$backup_pending" = 1 ]; then
    (cd "$H/dl$N" && python -I - archive "out$N.tar" "${required[@]}" < "$SCRIPT_DIR/run_job_checks.py") || return 1
  fi
  mkdir -p "$DL" && tar xf "$H/dl$N/out$N.tar" -C "$DL" && { echo "VERIFIED and extracted to $DL"; return 0; }
  echo "extract failed"; return 1
}

watch_job() {
  local t0=$(date +%s) fails=0 last="" tlast=$t0 i now line
  for i in $(seq 1 $((MAX / (PEEK > 0 ? PEEK : 1) + 2))); do
    [ "$i" = 1 ] || sleep $PEEK
    now=$(date +%s)
    [ $((now - t0)) -gt $MAX ] && break
    out=$(cx "colab exec -s $S -f peek$N.py --timeout 90" 200); st=$(echo "$out" | grep -m1 "^PEEK done=")
    [[ $st == *"done=True"* ]] && backup_pending=1
    if [ -z "$st" ]; then fails=$((fails+1)); echo "$(date +%H:%M) peek failed ($fails)"; [ $fails -ge 5 ] && { stop "five peeks failed in a row"; exit 6; }; continue; fi
    fails=0
    echo "$(date +%H:%M) $(echo "$out" | grep -m1 -A2 "^PEEK done=" | tr '\n' ' ' | cut -c1-240)"
    [[ $st == *" fail=True"* && $backup_pending = 0 ]] && { echo "$out" | tail -15 | cut -c1-300; fetch; stop "job wrote fail.txt"; exit 3; }
    [[ $st == *"done=True"* ]] && break
    [[ $st == *" alive=False"* ]] && { echo "$out" | tail -15 | cut -c1-300; fetch; stop "job not alive and not done"; exit 2; }
    line=$(echo "$out" | grep -m1 "^LAST ")
    if [ "$line" != "$last" ]; then last=$line; tlast=$now
    elif [ $((now - tlast)) -gt $STALL ]; then echo "$out" | tail -10 | cut -c1-300; fetch; stop "no new log line for $STALL s"; exit 9; fi
  done
}

ls "$H"/j$N.part.* > /dev/null 2>&1 || { echo "no parts j$N.part.* in $H (run colabjob.py package)"; stopped=1; exit 1; }
listed; r=$?
[ $r = 2 ] && { echo "colab sessions gave no normal listing: not starting"; stopped=1; exit 1; }
[ $r = 0 ] && [ $REUSE = 0 ] && { echo "session $S is already open: not starting and not stopping it (its old done.txt or out/ could pass as new results); stop it by hand, or pass --reuse"; stopped=1; exit 5; }
ensure_session "$r"
upload_parts
start_job
out=""; st=""
watch_job
if [[ $st != *"done=True"* ]]; then echo "time limit"; fetch; stop "not done after $MAX s"; exit 8; fi
echo "$out" | grep -v "^PEEK " | tail -40 | cut -c1-300
if ! fetch; then
  echo "Backup verification failed. Retrying the completed job download in 60 seconds."
  sleep 60
  fetch || exit 4
fi
backup_pending=0
[[ $st == *" fail=True"* ]] && { stop "job wrote fail.txt"; exit 3; }
stop "finished"
