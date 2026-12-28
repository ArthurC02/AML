init_sim() {
  D=$(mktemp -d)
  mkdir -p "$D/vm/out" "$D/parts"
  echo "dry run" > "$D/vm/log.txt"
  echo DONE > "$D/vm/done.txt"
  echo 1 > "$D/vm/out/r.txt"
  [ "${AML_DRY_SIM:-}" = backup-no-log ] && rm "$D/vm/log.txt"
  [ "${AML_DRY_SIM:-}" = backup-no-marker ] && rm "$D/vm/done.txt"
  tar cf "$D/out.tar" -C "$D/vm" . && split -b 6000 -d "$D/out.tar" "$D/parts/out$N.part."
  [ "${AML_DRY_SIM:-}" = existing ] && touch "$D/open" "$D/new"
  sleep() { :; }
  cleanup_execs() { echo "DRY: clean this runner's colab exec -s $S processes"; }
}

sim_sessions() {
  [ "${AML_DRY_SIM:-}" = nolist ] && [ -f "$D/stopcalled" ] && return 124
  [ -f "$D/new" ] || echo "[${S}0] gpu-t4-s-dry0 | Hardware: T4 | Shape: Standard | Variant: GPU"
  [ -f "$D/open" ] && echo "[$S] gpu-${GPU,,}-s-dry | Hardware: $GPU | Shape: Standard | Variant: GPU"
  [ -f "$D/new" ] && [ ! -f "$D/open" ] && echo "[colab] No active sessions found on server."
  return 0
}

sim_new() {
  [ "${AML_DRY_SIM:-}" = new-unknown ] && { echo "allocation response interrupted"; return 124; }
  if [ "${AML_DRY_SIM:-}" = new-never ] || { [ "${AML_DRY_SIM:-}" = new-once ] && [ ! -f "$D/unavailable" ]; }; then
    touch "$D/unavailable"; echo "Service Unavailable"; return 1
  fi
  touch "$D/open" "$D/new"; echo "[colab] Session READY."
}

sim_start() {
  local k=$(($(cat "$D/starts" 2> /dev/null || echo 0) + 1))
  echo "$k" > "$D/starts"
  if [ "${AML_DRY_SIM:-}" = start-never ] || { [ "${AML_DRY_SIM:-}" = start-twice ] && [ "$k" -le 2 ]; }; then return 124; fi
  echo "STARTED job$N"
}

sim_peek() {
  local k=$(($(cat "$D/peeks" 2> /dev/null || echo 0) + 1))
  echo $k > "$D/peeks"
  if [ $k -lt 2 ]; then
    printf 'PEEK done=False alive=True fail=False\nstep 1/2\nLAST 1 step 1/2\nepoch 1 note done=True fail=True alive=False\n'
  else
    printf 'PEEK done=True alive=False fail=False\nstep 2/2\nLAST 2 JOB_DONE\nJOB_DONE\n'
  fi
}

sim_pack() {
  case "${AML_DRY_SIM:-}" in
    backup-interrupt) kill -TERM "$$"; return 1 ;;
    backup-never) return 1 ;;
    backup-once)
      local k=$(($(cat "$D/packs" 2> /dev/null || echo 0) + 1))
      echo "$k" > "$D/packs"
      [ "$k" -le 3 ] && return 1 ;;
  esac
  local n=0 f
  for f in "$D"/parts/*; do echo "PART $(basename $f) $(md5sum "$f" | cut -c1-32)"; n=$((n+1)); done
  echo "PACKED $(sha256sum "$D/out.tar" | cut -c1-64) $(wc -c < "$D/out.tar") $n"
}

cx() {
  echo "DRY: timeout ${2:-900} docker exec -i -e OAUTHLIB_RELAX_TOKEN_SCOPE=1 -w /home/colab colab sh -c \"$1 < /dev/null\"" >&2
  case "$1" in
    "colab sessions"*) sim_sessions ;;
    "colab new "*) sim_new ;;
    "colab stop "*) rm -f "$D/open"; touch "$D/stopcalled"; echo "[colab] Session terminated." ;;
    "colab upload "*) echo UPOK ;;
    *"-f start$N.py"*) sim_start ;;
    *"-f peek$N.py"*) sim_peek ;;
    *"-f pack$N.py"*) sim_pack ;;
    "colab download "*) set -- $1; cp "$D/parts/$(basename $5)" "$H/$6" && echo DLOK ;;
  esac
}
