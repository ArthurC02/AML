#!/bin/sh
# The apply in stages, each shown and approved by a person. Run it again after any stop: a finished stage is skipped.
#   STATE_BUCKET=<bucket> TF_VAR_bank_vpn_shared_secrets='["..",".."]' sh deploy/cloud/deploy.sh
cd "$(dirname "$0")" || exit 1
P=$(sed -n 's/^project_id[[:space:]]*=[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' terraform.tfvars)
trap 'rm -f tfplan.bin' EXIT # it holds the VPN secrets
trap 'exit 1' INT TERM HUP
die() { echo "STOP $*" >&2; exit 1; }
[ -n "$P" ] || die "no project_id in terraform.tfvars"
[ -n "${STATE_BUCKET:-}" ] || die "set STATE_BUCKET"

# wait_for TRIES WHAT CMD...
wait_for() { n=$1; w=$2; shift 2; i=0
  until "$@" >/dev/null 2>&1; do i=$((i+1)); [ $i -ge "$n" ] && die "$w: not there after $n polls; run deploy.sh again later"; echo "waiting for $w ($i/$n)"; sleep "${POLL:-10}"; done
  echo "OK   $w"; }
apis_on() { on=$(gcloud services list --enabled --project="$P" --format='value(config.name)') || return 1
  need=$(sed -n 's/^[[:space:]]*"\([a-z]*\.googleapis\.com\)".*/\1/p' foundation.tf); [ -n "$need" ] || return 1
  for a in $need; do echo "$on" | grep -qx "$a" || return 1; done; }
agent_on() { gcloud projects get-iam-policy "$P" --flatten=bindings --filter='bindings.members:serverless-robot-prod' --format='value(bindings.role)' | grep -q run.serviceAgent; }
accounts_on() { made=$(tofu state list | sed -n 's/^google_service_account\.accounts\["\(.*\)"\]$/\1/p'); [ -n "$made" ] || return 1
  for k in $made; do
  gcloud iam service-accounts describe "aml-$k@$P.iam.gserviceaccount.com" --project="$P" || return 1; done; }
services_started() { [ "$(tofu state list | grep -c '^google_cloud_run_v2_service\.')" = "$(cat ./*.tf | grep -c '^resource "google_cloud_run_v2_service"')" ] && ! tofu show -json | grep -q '"tainted": *true'; }

# stage N [tofu plan arguments]
stage() { n=$1; shift
  tofu plan -input=false -detailed-exitcode -out=tfplan.bin "$@"; c=$?
  [ $c = 0 ] && { echo "OK   stage $n: nothing to do"; return; }
  [ $c = 2 ] || die "stage $n: the plan failed"
  printf 'Apply stage %s as planned above? Type yes: ' "$n"; read -r a; [ "$a" = yes ] || die "stage $n not approved"
  tofu apply -input=false tfplan.bin || die "stage $n failed, see the error above. Then run deploy.sh again: after a few minutes if a right or an account was refused (a new one takes up to 7 minutes or longer), after tofu untaint <address> if a protected service was to be replaced"; }

# The provider reads the project through these two before it can enable any other.
gcloud services enable serviceusage.googleapis.com cloudresourcemanager.googleapis.com --project="$P" || die "cannot enable the first two APIs"
tofu init -input=false -backend-config="bucket=$STATE_BUCKET" || die "tofu init failed: signed in, and the state bucket made?"
sh ./preflight.sh early || die "preflight (early) found problems"

stage 1 -target=google_project_service.apis -target=google_artifact_registry_repository.aml
wait_for 30 "the APIs" apis_on
# A new project has neither agent until its first service or disk, and the keys are granted to both before that.
for s in run compute; do gcloud beta services identity create --service=$s.googleapis.com --project="$P" || die "no service agent for $s"; done
wait_for 60 "the Cloud Run service agent" agent_on
stage 2 -target=google_service_account.accounts -target=google_kms_crypto_key_iam_member.agents
wait_for 60 "the service accounts" accounts_on

sh ./preflight.sh || die "preflight found problems: make what is made by hand (README), then run deploy.sh again"
services_started || stage 3 -var=services_deletion_protection=false
stage 4
tofu output || die "all applied, but the outputs cannot be read"
echo "Next: the bank's end of the VPN and its DNS (README), then smoke.sh from a machine that reaches the platform address."
