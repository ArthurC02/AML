#!/bin/bash
# Upload, start, watch, download and stop one Colab job packaged by colabjob.py.
# usage: run_job.sh <name> <T4|L4> <download dir> [stall seconds] [max seconds] [--reuse] [--dry-run] [--require-file=<path> ...]
#   stall: stop when log.txt has no new last line for this long (default 2700 = 45 min)
#   max:   overall limit (default 43200 = 12 h); peeks every AML_COLAB_PEEK seconds (default 180)
#   --reuse: use an already open session aml<name>; without it the runner refuses to start (an old done.txt or out/
#            there would pass as new results)
#   --dry-run: print every docker command instead of running it, answer with simulated Colab output (no Colab needed);
#            AML_DRY_SIM=existing simulates an already open aml<name>, AML_DRY_SIM=nolist a `colab sessions` that
#            answers nothing after the first stop
# Every docker/colab call runs under timeout. Once done is observed the EXIT trap retains the session
# until its archive has been verified and extracted. The trap ends with `colab sessions`. A session
# counts as gone only when `colab sessions` succeeds with its normal listing and that listing lacks [aml<name>].
# AML_COLAB_HOME: the host folder mounted at /home/colab in the `colab` container (default colab/home under the OS temp directory).
# Exit codes: 0 done, 1 no parts, no session listing, no session or upload failed, 2 start failed or job died,
# 3 fail.txt, 4 fetch failed, 5 session aml<name> already open (left untouched; --reuse to use it), 6 peeks failed,
# 7 session stop not confirmed: SESSION MAY STILL BE RUNNING (replaces any other code), 8 time limit, 9 stall,
# 64 usage, 130 interrupted.
export MSYS_NO_PATHCONV=1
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
unix() { cygpath -u "$1" 2> /dev/null || echo "$1"; }  # tar reads C:/... as host:path
H=$(unix "${AML_COLAB_HOME:-$(python -c 'import tempfile; print(tempfile.gettempdir(), end="")')/colab/home}"); DL=$(unix "$3")
S=aml$N

if [ $DRY = 0 ]; then
  runner_id="$$-$(date +%s)-$RANDOM-$RANDOM"
  cx() { timeout ${2:-900} docker exec -i -e AML_RUNNER_ID="$runner_id" -e OAUTHLIB_RELAX_TOKEN_SCOPE=1 -w /home/colab colab sh -c "$1 < /dev/null" 2>&1; }
  cleanup_execs() {
    timeout 30 docker exec -i colab python3 - "$runner_id" "$S" <<'PY'
import os
from pathlib import Path
import signal
import sys

tag = os.fsencode("AML_RUNNER_ID=" + sys.argv[1])
target = [b"exec", b"-s", os.fsencode(sys.argv[2])]
for proc in Path("/proc").glob("[0-9]*"):
    try:
        fd = os.pidfd_open(int(proc.name))
        try:
            argv = (proc / "cmdline").read_bytes().split(b"\0")
            # pip's console script normally has its Python interpreter at argv[0].
            for index in range(min(2, len(argv))):
                if os.path.basename(argv[index]) == b"colab" and argv[index+1:index+4] == target:
                    if tag in (proc / "environ").read_bytes().split(b"\0"):
                        signal.pidfd_send_signal(fd, signal.SIGKILL)
                    break
        finally:
            os.close(fd)
    except (FileNotFoundError, ProcessLookupError):
        pass  # exited between enumeration and inspection
PY
  }
else
  # Simulated VM: session state, a peek counter and a two-part fake output archive in a temp folder. The listing has
  # the real forms ("[<session>] <id> | Hardware: ..." per session, else "[colab] No active sessions found on server.");
  # before `colab new` it lists a session aml<name>0, which must not count as aml<name>.
  D=$(mktemp -d); mkdir -p "$D/vm/out" "$D/parts"; echo "dry run" > "$D/vm/log.txt"; echo DONE > "$D/vm/done.txt"; echo 1 > "$D/vm/out/r.txt"
  [ "$AML_DRY_SIM" = backup-no-log ] && rm "$D/vm/log.txt"
  [ "$AML_DRY_SIM" = backup-no-marker ] && rm "$D/vm/done.txt"
  tar cf "$D/out.tar" -C "$D/vm" . && split -b 6000 -d "$D/out.tar" "$D/parts/out$N.part."
  [ "$AML_DRY_SIM" = existing ] && touch "$D/open" "$D/new"
  sleep() { :; }
  cleanup_execs() { echo "DRY: clean this runner's colab exec -s $S processes"; }
  cx() {
    echo "DRY: timeout ${2:-900} docker exec -i -e OAUTHLIB_RELAX_TOKEN_SCOPE=1 -w /home/colab colab sh -c \"$1 < /dev/null\"" >&2
    case "$1" in
      "colab sessions"*) [ "$AML_DRY_SIM" = nolist ] && [ -f "$D/stopcalled" ] && return 124
        [ -f "$D/new" ] || echo "[${S}0] gpu-t4-s-dry0 | Hardware: T4 | Shape: Standard | Variant: GPU"
        [ -f "$D/open" ] && echo "[$S] gpu-${GPU,,}-s-dry | Hardware: $GPU | Shape: Standard | Variant: GPU"
        [ -f "$D/new" ] && [ ! -f "$D/open" ] && echo "[colab] No active sessions found on server."
        return 0 ;;
      "colab new "*)
        [ "$AML_DRY_SIM" = new-unknown ] && { echo "allocation response interrupted"; return 124; }
        if [ "$AML_DRY_SIM" = new-never ] || { [ "$AML_DRY_SIM" = new-once ] && [ ! -f "$D/unavailable" ]; }; then
          touch "$D/unavailable"; echo "Service Unavailable"; return 1
        fi
        touch "$D/open" "$D/new"; echo "[colab] Session READY." ;;
      "colab stop "*) rm -f "$D/open"; touch "$D/stopcalled"; echo "[colab] Session terminated." ;;
      "colab upload "*) echo UPOK ;;
      *"-f start$N.py"*)
        k=$(($(cat "$D/starts" 2> /dev/null || echo 0) + 1)); echo "$k" > "$D/starts"
        if [ "$AML_DRY_SIM" = start-never ] || { [ "$AML_DRY_SIM" = start-twice ] && [ "$k" -le 2 ]; }; then return 124; fi
        echo "STARTED job$N" ;;
      # The first peek carries a log line with "done=True fail=True" in it: only the PEEK status line may count.
      *"-f peek$N.py"*) k=$(($(cat "$D/peeks" 2> /dev/null || echo 0) + 1)); echo $k > "$D/peeks"
        if [ $k -lt 2 ]; then printf 'PEEK done=False alive=True fail=False\nstep 1/2\nLAST 1 step 1/2\nepoch 1 note done=True fail=True alive=False\n'
        else printf 'PEEK done=True alive=False fail=False\nstep 2/2\nLAST 2 JOB_DONE\nJOB_DONE\n'; fi ;;
      *"-f pack$N.py"*)
        case "$AML_DRY_SIM" in
          backup-interrupt) kill -TERM "$$"; return 1 ;;
          backup-never) return 1 ;;
          backup-once) k=$(($(cat "$D/packs" 2> /dev/null || echo 0) + 1)); echo "$k" > "$D/packs"
            [ "$k" -le 3 ] && return 1 ;;
        esac
        n=0; for f in "$D"/parts/*; do echo "PART $(basename $f) $(md5sum "$f" | cut -c1-32)"; n=$((n+1)); done
        echo "PACKED $(sha256sum "$D/out.tar" | cut -c1-64) $(wc -c < "$D/out.tar") $n" ;;
      "colab download "*) set -- $1; cp "$D/parts/$(basename $5)" "$H/$6" && echo DLOK ;;
    esac
  }
fi

# listed: 0 = aml<name> is listed, 1 = a normal listing without it, 2 = no normal listing (failed, timed out, other form)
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
  if [ "$backup_pending" = 1 ]; then
    echo "Backup unverified. Leaving $S open for recovery."
  elif [ "$stopped" = 0 ]; then
    stop "runner exited without stopping"
  fi
  if ! cleanup_execs; then echo "could not clean up this runner's colab exec processes" >&2; [ "$result" != 0 ] || result=1; fi
  echo "== colab sessions $(date +%H:%M)"; cx "colab sessions" 300
  [ $DRY = 1 ] && rm -rf "$D"; [ $unconfirmed = 0 ] || { echo "exit 7: session stop not confirmed"; exit 7; }; exit "$result"; }
trap finish EXIT
trap 'echo interrupted; exit 130' INT TERM HUP

ls "$H"/j$N.part.* > /dev/null 2>&1 || { echo "no parts j$N.part.* in $H (run colabjob.py package)"; stopped=1; exit 1; }
listed; r=$?
[ $r = 2 ] && { echo "colab sessions gave no normal listing: not starting"; stopped=1; exit 1; }
[ $r = 0 ] && [ $REUSE = 0 ] && { echo "session $S is already open: not starting and not stopping it (its old done.txt or out/ could pass as new results); stop it by hand, or pass --reuse"; stopped=1; exit 5; }
if [ $r = 1 ]; then
  for n in 1 2 3; do
    created=$(cx "colab new -s $S --gpu $GPU"); echo "$created" | tail -1
    listed; r=$?
    [ $r = 0 ] && break
    [ $r = 2 ] && { stop "could not confirm session after colab new"; exit 1; }
    [[ $created == *"Service Unavailable"* ]] || { stop "no session after colab new"; exit 1; }
    [ $n = 3 ] && { echo "no session after colab new"; stopped=1; exit 1; }
    sleep 120
  done
fi
for p in $(cd "$H" && ls j$N.part.*); do
  ok=0; for n in 1 2 3 4 5; do cx "colab upload -s $S $p $p > /dev/null 2>&1 && echo UPOK" | grep -q UPOK && { ok=1; break; }; sleep 20; done
  [ $ok = 1 ] || { stop "upload failed $p"; exit 1; }
done
echo "uploaded $(date +%H:%M)"
for n in 1 2 3 4 5; do
  echo "start attempt $n/5"
  st=$(cx "colab exec -s $S -f start$N.py --timeout 90" 150 | tr -d '\r' | grep -Ex "(STARTED|ALREADY) job$N" | tail -1)
  [ -n "$st" ] && { echo "$st"; break; }
  [ $n = 5 ] && { stop "start failed"; exit 2; }
  sleep 10
done

# pack and download in 40 MiB parts (md5 per part, sha256 of the joined archive), extract to the download dir
fetch() {
  packed=""; for n in 1 2 3; do packed=$(cx "colab exec -s $S -f pack$N.py --timeout 600" 700 | grep -E "^(PART|PACKED) "); echo "$packed" | grep -q "^PACKED " && break; packed=""; sleep 30; done
  [ -n "$packed" ] || { echo "pack failed"; return 1; }
  sha=$(echo "$packed" | grep "^PACKED " | tail -1 | awk '{print $2}'); np=$(echo "$packed" | grep "^PACKED " | tail -1 | awk '{print $4}')
  echo "packed $(echo "$packed" | grep "^PACKED " | tail -1 | awk '{print $3}') bytes in $np parts $sha"
  [ "$(echo "$packed" | grep -c "^PART ")" = "$np" ] || { echo "part list incomplete"; return 1; }
  rm -rf "$H/dl$N" && mkdir -p "$H/dl$N"
  for k in $(seq 0 $((np - 1))); do
    f=$(printf "out$N.part.%02d" $k); want=$(echo "$packed" | awk -v f=$f '$1 == "PART" && $2 == f {print $3}'); ok=0
    for t in 1 2 3 4 5; do
      rm -f "$H/dl$N/$f"
      cx "colab download -s $S /content/$f dl$N/$f > /dev/null 2>&1 && echo DLOK" 600 | grep -q DLOK && [ "$(md5sum "$H/dl$N/$f" | cut -c1-32)" = "$want" ] && { ok=1; break; }
      echo "part $f failed or md5 mismatch (try $t)"; sleep 20
    done
    [ $ok = 1 ] || { echo "download failed $f"; return 1; }
  done
  for k in $(seq 0 $((np - 1))); do cat "$H/dl$N/$(printf "out$N.part.%02d" $k)"; done > "$H/dl$N/out$N.tar"
  got=$(sha256sum "$H/dl$N/out$N.tar" | cut -c1-64)
  [ "$got" = "$sha" ] || { echo "sha mismatch of the joined archive"; return 1; }
  if [ "$backup_pending" = 1 ]; then
    (cd "$H/dl$N" && python -I - "out$N.tar" "${required[@]}" <<'PY'
import sys
import tarfile
from pathlib import PurePosixPath

required = dict.fromkeys(sys.argv[2:], False)
with tarfile.open(sys.argv[1]) as archive:
    for member in archive:
        path = str(PurePosixPath(member.name))
        if path in required:
            required[path] = member.isfile() and (member.size > 0 or path == "done.txt")
missing = sorted(path for path, present in required.items() if not present)
if missing:
    sys.exit("Missing or empty required file in completed archive: " + ", ".join(missing))
PY
    ) || return 1
  fi
  mkdir -p "$DL" && tar xf "$H/dl$N/out$N.tar" -C "$DL" && { echo "VERIFIED and extracted to $DL"; return 0; }
  echo "extract failed"; return 1
}

# Peek every $PEEK s until done; the time check ends the loop at $MAX s. Stall = the LAST line unchanged for $STALL s.
# done/alive/fail are read from the PEEK status line only (the rest of the output holds log lines and tails).
t0=$(date +%s); fails=0; last=""; tlast=$t0; out=""; st=""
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
