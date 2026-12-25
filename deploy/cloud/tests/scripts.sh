#!/bin/sh
# deploy.sh, preflight.sh and smoke.sh against canned gcloud, tofu and curl (./stub): each check once passing, once failing.
#   sh deploy/cloud/tests/scripts.sh [preflight|deploy|smoke]
here=$(cd "$(dirname "$0")" && pwd)
src=$here/..
fails=0

mk() { d=$(mktemp -d); cp "$src"/*.tf "$src/preflight.sh" "$src/deploy.sh" "$src/smoke.sh" "$d/"
  cat >"$d/terraform.tfvars" <<'EOT'
project_id             = "aml-prod-1"
platform_image         = "asia-east1-docker.pkg.dev/aml-prod-1/aml/platform:v1"
vertex_model           = "gemini-x"
vertex_location        = "asia-east1"
search_allowed_hosts   = ["news.site.test"]
gemma_zone             = "asia-east1-a"
gemma_image            = "asia-east1-docker.pkg.dev/aml-prod-1/aml/ollama@sha256:0123456789"
gemma_model            = "gemma:q4"
gemma_weights_snapshot = "projects/aml-prod-1/global/snapshots/weights-1"
platform_host          = "platform.bank.test"
platform_certificate   = "projects/aml-prod-1/locations/asia-east1/certificates/platform"
bank_cluster_issuer    = "https://k8s.bank.test"
bank_vpn = {
  peer_addresses = ["198.18.0.10", "198.18.0.11"]
  peer_asn       = 64520
  platform_asn   = 64514
  tunnels        = []
}
alert_channels = ["projects/aml-prod-1/notificationChannels/1"]
judgments_account = true
EOT
  case " ${FAIL:-} " in *" tfvars_missing "*) sed -i '/^platform_host/d' "$d/terraform.tfvars";; esac
  case " ${FAIL:-} " in *" tfvars_example "*) sed -i 's|k8s.bank.test|k8s.bank.example|' "$d/terraform.tfvars";; esac
  case " ${FAIL:-} " in *" bare_snap "*) sed -i 's|projects/aml-prod-1/global/snapshots/weights-1|weights-1|' "$d/terraform.tfvars";; esac
  case " ${FAIL:-} " in *" wildcard "*) : >"$d/x.bank.test";; esac
  case " ${FAIL:-} " in *" tag "*) sed -i 's|ollama@sha256:0123456789|ollama:v1|' "$d/terraform.tfvars";; esac
  echo "$d"; }

# run SCRIPT [ARGS]: env for the stubs; the output goes to $out, the exit code to $rc
run() { d=$(mk); s=$1; shift; case " ${FAIL:-} " in *" secrets "*) sec=;; *) sec='["a","b"]';; esac
  [ -n "${STATE:-}" ] && echo "$STATE" >"$d/state"
  out=$(cd "$d" && printf '%s' "${INPUT:-}" | env PATH="$here/stub:$PATH" STUB_DIR="$d" STATE_BUCKET=tfstate-aml POLL=0 TF_VAR_bank_vpn_shared_secrets="$sec" SMOKE_PAGE_URL=https://pages.test/a sh "./$s" "$@" 2>&1); rc=$?
  applied=$(cat "$d/applied" 2>/dev/null | wc -l); left=$([ -f "$d/tfplan.bin" ] && echo yes || echo no); rm -rf "$d"; }

has() { echo "$out" | grep -qF -- "$1"; }
# row ID SCRIPT PASSKEY FAILKEY [ARGS]: the key is shown on a clean run and the failing one shows its own
# batch SCRIPT "ids": one clean run and one run with all the ids failing at once (the checks are independent)
batch() { bscript=$1; bset=" $2 "; FAIL= run "$1"; bout=$out; brc=$rc; FAIL="$2" run "$1"; fout=$out; frc=$rc; }
row() { id=$1; s=$2; pk=$3; fk=$4; shift 4
  case "$bset" in *" $id "*) [ "$bscript" = "$s" ] && { out=$bout; rc=$brc; } ;; *) out=; esac
  if [ -z "$out" ]; then FAIL= run "$s" "$@"; fi
  if has "$pk" && [ $rc = 0 ]; then p="shown"; else p="NOT SHOWN"; fails=$((fails+1)); fi
  case "$bset" in *" $id "*) out=$fout; rc=$frc ;; *) FAIL=$id run "$s" "$@" ;; esac
  if has "$fk" && [ $rc = 1 ]; then f="shown"; else f="NOT SHOWN"; fails=$((fails+1)); fi
  printf '%-10s %-16s pass: %-9s fail: %-9s %s\n' "$s" "$id" "$p" "$f" "$fk"; }

only=${1:-}; [ -z "$only" ] || [ "$only" = preflight ] && {
echo "== preflight (full) =="
batch preflight.sh "tfvars_missing tfvars_example secrets auth adc billing apis ring role pool held perms l4 gpuall addr ssd image tag snap secret"
row tfvars_missing preflight.sh "OK   tfvars: every variable" "FIX  tfvars: set platform_host"
row tfvars_example preflight.sh "OK   tfvars: no example value" "FIX  tfvars: example values left"
row secrets preflight.sh "OK   VPN secrets" "FIX  VPN secrets"
row auth preflight.sh "OK   signed in" "FIX  signed in"
row adc preflight.sh "OK   application default" "FIX  application default"
row billing preflight.sh "OK   billing enabled" "FIX  billing enabled"
row apis preflight.sh "OK   APIs: all enabled" "FIX  APIs: not enabled run.googleapis.com"
row ring preflight.sh "OK   names: checked" "FIX  name held: google_kms_key_ring.aml"
row role preflight.sh "OK   names: checked" "FIX  name held: google_project_iam_custom_role.object_lister"
row pool preflight.sh "OK   names: checked" "FIX  name held: google_iam_workload_identity_pool.bank"
row held preflight.sh "OK   names: checked" "FIX  name held: google_storage_bucket.documents"
row unreadable preflight.sh "OK   names: checked" "FIX  name google_kms_key_ring.aml: cannot tell"
row state_ver preflight.sh "OK   state bucket tfstate-aml" "FIX  state bucket tfstate-aml"
row perms preflight.sh "OK   applier holds all" "FIX  applier lacks: run.services.create"
row l4 preflight.sh "OK   quota NVIDIA_L4_GPUS" "FIX  quota NVIDIA_L4_GPUS: 0 free"
row gpuall preflight.sh "OK   quota GPUS_ALL_REGIONS" "FIX  quota GPUS_ALL_REGIONS: 0 free"
row addr preflight.sh "OK   quota STATIC_ADDRESSES" "FIX  quota STATIC_ADDRESSES: 0 free"
row ssd preflight.sh "OK   quota SSD_TOTAL_GB" "FIX  quota SSD_TOTAL_GB: 100 free, need 150"
row image preflight.sh "OK   image platform_image present" "FIX  image platform_image present"
row tag preflight.sh "OK   gemma_image named by digest" "FIX  gemma_image: name it by digest"
row snap preflight.sh "OK   weights snapshot weights-1 READY" "FIX  weights snapshot weights-1: CREATING"
row secret preflight.sh "OK   secret aml-judgments-password has a value" "FIX  secret aml-judgments-password has a value"
row cert_name preflight.sh "OK   certificate covers platform.bank.test" "FIX  certificate: not found"
row cert_exp preflight.sh "OK   certificate expires" "FIX  certificate: expires"
STATE='google_kms_key_ring.aml' FAIL=ring run preflight.sh; has "name held" && { echo "in-state key ring wrongly flagged"; fails=$((fails+1)); } || echo "state-held ring is not flagged: shown"
STATE='google_compute_instance.gemma' FAIL='l4 gpuall' run preflight.sh; if [ $rc = 0 ]; then echo "a rerun is not stopped by the quota its own instance uses: shown"; else echo "own quota wrongly flagged"; fails=$((fails+1)); fi
FAIL=bare_snap run preflight.sh; if has "OK   weights snapshot weights-1 READY" && [ $rc = 0 ]; then echo "a snapshot named without its project is the project's own: shown"; else echo "bare snapshot name refused"; fails=$((fails+1)); fi
FAIL=wildcard run preflight.sh; if has "OK   certificate covers platform.bank.test" && [ $rc = 0 ]; then echo "a wildcard certificate is not expanded to a file's name: shown"; else echo "wildcard certificate refused"; fails=$((fails+1)); fi
FAIL= run preflight.sh early; has "OK   APIs: all enabled" && has "preflight (early): all OK" && echo "early mode: passes, leaves out quotas, images, snapshot, certificate: shown"
FAIL=apis run preflight.sh early; has "OK   APIs: stage 1 enables run.googleapis.com" && echo "early mode: missing APIs are the stage-1 work, not a FIX: shown"

}
[ -z "$only" ] || [ "$only" = deploy ] && {
echo "== deploy =="
# case NAME CONDITION: the condition holds on the last run
case_() { if eval "$2"; then echo "$1: shown"; else echo "$1: NOT SHOWN"; echo "$out" | tail -5; fails=$((fails+1)); fi; }
Y='yes
yes
yes
yes
'
FAIL= INPUT=$Y APIS_AFTER=3 AGENT_AFTER=2 run deploy.sh
case_ "fresh run: polls, four stages approved, the plan file removed" 'has "waiting for the APIs" && has "waiting for the Cloud Run service agent" && has "OK   the service accounts" && [ $applied = 4 ] && [ $rc = 0 ] && [ $left = no ]'
case_ "the services are unprotected in stage 3 only" 'has "plan of stage 3 (exit 2) unprotected" && has "plan of stage 4 (exit 2) protected"'
FAIL= PLAN1=0 PLAN2=0 PLAN4=0 STARTED=1 INPUT= run deploy.sh
case_ "finished: every stage skipped, protection never lifted" '[ $rc = 0 ] && [ $applied = 0 ] && ! has "unprotected"'
FAIL= PLAN1=0 PLAN2=0 STARTED=1 TAINTED=1 INPUT=$Y run deploy.sh
case_ "a service that failed its first start is replaced unprotected" 'has "unprotected" && [ $applied = 2 ]'
FAIL= INPUT='no
' run deploy.sh
case_ "anything but yes applies nothing" 'has "STOP stage 1 not approved" && [ $applied = 0 ] && [ $rc = 1 ] && [ $left = no ]'
FAIL= INPUT=$Y APIS_AFTER=999 run deploy.sh
case_ "what never comes: stops at the limit" 'has "STOP the APIs: not there after 30 polls" && [ $rc = 1 ]'
FAIL=image INPUT=$Y run deploy.sh
case_ "something made by hand is missing: stops before stage 3" 'has "STOP preflight found problems" && [ $applied = 2 ]'
d=$(mk); (cd "$d" && rm terraform.tfvars && env PATH="$here/stub:$PATH" STUB_DIR="$d" STATE_BUCKET=b sh ./deploy.sh >o 2>&1); out=$(cat "$d/o")
case_ "no project: stops before any call" 'has "STOP no project_id" && [ ! -f "$d/calls" ]'; rm -rf "$d"
FAIL=billing run deploy.sh
case_ "the early preflight fails: nothing planned" 'has "STOP preflight (early) found problems" && [ $applied = 0 ]'
}
[ -z "$only" ] || [ "$only" = smoke ] && {
echo "== smoke =="
batch smoke.sh "health ready noauth read name lookup gemma_state llm alerts log ingress public extip"
row token smoke.sh "OK   evidence-api /health 200" "FAIL token:"
row health smoke.sh "OK   evidence-api /health 200" "FAIL evidence-api /health not 200"
row ready smoke.sh "OK   aml-search Ready" "FAIL aml-search not Ready"
row noauth smoke.sh "OK   no credentials refused (403)" "FAIL no credentials answered 200"
row receive smoke.sh "OK   page received" "FAIL readUrls: no page id"
row read smoke.sh "OK   page READ" "FAIL page not READ"
row name smoke.sh "OK   page names the person" "FAIL page reading does not name"
row lookup smoke.sh "OK   lookupPersons finds the page" "FAIL lookupPersons does not find"
row gemma_state smoke.sh "OK   Gemma instance RUNNING" "FAIL Gemma instance not RUNNING"
row llm smoke.sh "OK   Gemma read a text" "FAIL readText: Gemma gave no answer"
row alerts smoke.sh "OK   5 alert policies enabled" "FAIL alert policies enabled: 4 of 5"
row log smoke.sh "OK   audit log received the page write by aml-acquisition" "FAIL no audit log entry"
row ingress smoke.sh "OK   aml-search run.app URL refused from here (404)" "FAIL aml-search run.app URL answered 200"
row public smoke.sh "OK   aml-search has no public invoker" "FAIL aml-search has a public invoker"
row extip smoke.sh "OK   Gemma has no external address" "FAIL Gemma has an external address"

}
echo "failures: $fails"
[ $fails = 0 ]
