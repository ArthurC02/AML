#!/bin/sh
# Read-only checks before deploy.sh; each prints OK, or FIX and what to do. Exit 1 if any FIX.
#   STATE_BUCKET=<bucket> sh deploy/cloud/preflight.sh [early]    early: without quotas and what is made by hand
cd "$(dirname "$0")" || exit 1
early=${1:-}
bad=0
ok() { echo "OK   $1"; }
fix() { echo "FIX  $1"; bad=1; }
chk() { d=$1; h=$2; shift 2; if "$@" >/dev/null 2>&1; then ok "$d"; else fix "$d: $h"; fi; }
v() { sed -n "s/^$1[[:space:]]*=[[:space:]]*\"\(.*\)\"[[:space:]]*\$/\1/p" terraform.tfvars | head -1; }

[ -f terraform.tfvars ] || { echo "FIX  tfvars: copy terraform.tfvars.example to terraform.tfvars and fill it"; exit 1; }
P=$(v project_id); host=$(v platform_host)

# tfvars: every variable without a default is set, no example value is left
req=$(awk '/^variable /{n=$2;gsub(/"/,"",n);d=0} /^[[:space:]]*default[[:space:]]*=/{d=1} /^}/{if(n&&!d)print n;n=""}' variables.tf)
miss=; for n in $req; do grep -q "^$n[[:space:]]*=" terraform.tfvars || miss="$miss $n"; done
miss=$(echo "$miss" | sed 's/ bank_vpn_shared_secrets//')
[ -z "$miss" ] && ok "tfvars: every variable without a default is set" || fix "tfvars: set$miss"
left=$(grep -nE 'your-|\.example|192\.0\.2\.|198\.51\.100\.|203\.0\.113\.' terraform.tfvars | cut -d: -f1 | tr '\n' ' ')
[ -z "$left" ] && ok "tfvars: no example value left" || fix "tfvars: example values left on line(s) $left"
[ -n "${TF_VAR_bank_vpn_shared_secrets:-}" ] && ok "VPN secrets: TF_VAR_bank_vpn_shared_secrets set" || fix "VPN secrets: export TF_VAR_bank_vpn_shared_secrets='[\"..\",\"..\"]'"

chk "signed in" "gcloud auth login" test -n "$(gcloud auth list --filter=status:ACTIVE --format='value(account)' 2>/dev/null)"
chk "application default credentials (what tofu uses)" "gcloud auth application-default login" gcloud auth application-default print-access-token
chk "billing enabled" "is $P the project's id, and yours to read? then link a billing account" test "$(gcloud billing projects describe "$P" --format='value(billingEnabled)' 2>/dev/null)" = True

on=$(gcloud services list --enabled --project="$P" --format='value(config.name)' 2>/dev/null) || fix "APIs: cannot list (gcloud services enable serviceusage.googleapis.com cloudresourcemanager.googleapis.com)"
off=; for a in $(sed -n 's/^[[:space:]]*"\([a-z]*\.googleapis\.com\)".*/\1/p' foundation.tf); do echo "$on" | grep -qx "$a" || off="$off $a"; done
if [ -z "$off" ]; then ok "APIs: all enabled"; elif [ -n "$early" ]; then ok "APIs: stage 1 enables$off"; else fix "APIs: not enabled$off (deploy.sh stage 1)"; fi

# a name a former deployment holds is a create that fails
st=$(tofu state list 2>/dev/null)
held() { a=$1; shift
  o=$("$@" 2>&1) || { echo "$o" | grep -qiE 'not.?found|SERVICE_DISABLED|has not been used' || fix "name $a: cannot tell whether it exists: $(echo "$o" | head -1)"; return; }
  echo "$st" | grep -qx "$a" || fix "name held: $a exists ($o) and is not in the state: tofu import it, undelete it, or change the name"; }
held google_kms_key_ring.aml gcloud kms keyrings describe aml-platform --location=asia-east1 --project="$P" --format='value(name)'
for r in amlObjectLister:object_lister amlFactWriter:fact_writer; do
  held "google_project_iam_custom_role.${r#*:}" gcloud iam roles describe "${r%:*}" --project="$P" --format='value(deleted)'; done
held google_iam_workload_identity_pool.bank gcloud iam workload-identity-pools describe aml-bank --location=global --project="$P" --format='value(state)'
held google_iam_workload_identity_pool_provider.bank gcloud iam workload-identity-pools providers describe bank-cluster --workload-identity-pool=aml-bank --location=global --project="$P" --format='value(state)'
for b in documents models; do
  held "google_storage_bucket.$b" gcloud storage buckets describe "gs://$P-aml-$b" --raw --format='value(name)'; done
ok "names: checked (key ring, 2 custom roles, pool and provider, 2 buckets)"

# the state bucket holds the VPN secrets
chk "state bucket ${STATE_BUCKET:-?} versioned, public access prevented" "make it so (README)" \
  sh -c "gcloud storage buckets describe gs://${STATE_BUCKET:-} --raw --format='value(versioning.enabled,iamConfiguration.publicAccessPrevention)' | grep -q '^True.*enforced'"

# the applier's rights, as tofu (application default credentials) holds them
perms="serviceusage.services.enable artifactregistry.repositories.create iam.serviceAccounts.create iam.serviceAccounts.actAs iam.roles.create iam.workloadIdentityPools.create resourcemanager.projects.setIamPolicy run.services.create run.services.setIamPolicy compute.instances.create compute.networks.create compute.vpnGateways.create compute.forwardingRules.create compute.snapshots.useReadOnly cloudkms.keyRings.create cloudkms.cryptoKeys.create storage.buckets.create bigquery.datasets.create cloudtasks.queues.create cloudscheduler.jobs.create secretmanager.secrets.create monitoring.alertPolicies.create"
body="{\"permissions\":[$(echo $perms | sed 's/ /","/g; s/^/"/; s/$/"/')]}"
got=$(curl -s -X POST -H "Authorization: Bearer $(gcloud auth application-default print-access-token 2>/dev/null)" -H 'Content-Type: application/json' -d "$body" "https://cloudresourcemanager.googleapis.com/v1/projects/$P:testIamPermissions")
lack=; for p in $perms; do echo "$got" | grep -q "\"$p\"" || lack="$lack $p"; done
[ -z "$lack" ] && ok "applier holds all $(echo $perms | wc -w) permissions tested" || fix "applier lacks:$lack (or the cloudresourcemanager API is off)"

[ -n "$early" ] && { [ $bad = 0 ] && echo "preflight (early): all OK"; exit $bad; }

# quotas of what is not in the state yet, as limit,usage per metric: a GPU needs the regional and the all-regions quota
rq=$(gcloud compute regions describe asia-east1 --project="$P" --flatten='quotas[]' --format='csv[no-heading](quotas.metric,quotas.limit,quotas.usage)' 2>/dev/null)
gq=$(gcloud compute project-info describe --project="$P" --flatten='quotas[]' --format='csv[no-heading](quotas.metric,quotas.limit,quotas.usage)' 2>/dev/null)
quota() { echo "$st" | grep -qx "$4" && return; f=$(echo "$1" | grep "^$2," | awk -F, '{print $2-$3}'); if [ -n "$f" ] && awk "BEGIN{exit !($f>=$3)}"; then ok "quota $2: $f free, need $3"; else fix "quota $2: ${f:-not listed} free, need $3 (request an increase; GPUs take days)"; fi; }
snap=$(v gemma_weights_snapshot); sn=${snap##*/}; sp=$P; case $snap in projects/*) sp=${snap#projects/}; sp=${sp%%/*};; esac
ss=$(gcloud compute snapshots describe "$sn" --project="$sp" --format='value(status,diskSizeGb)' 2>/dev/null)
quota "$rq" NVIDIA_L4_GPUS 1 google_compute_instance.gemma
quota "$gq" GPUS_ALL_REGIONS 1 google_compute_instance.gemma
quota "$rq" STATIC_ADDRESSES 1 google_compute_address.egress
quota "$rq" SSD_TOTAL_GB $((50 + $(echo "$ss" | cut -f2 | grep -o '[0-9]*' || echo 0))) google_compute_disk.gemma_weights

# by-hand items (README)
for var in platform_image gemma_image; do
  chk "image $var present" "build or copy and push it (README)" gcloud artifacts docker images describe "$(v $var)"; done
case $(v gemma_image) in *@sha256:*) ok "gemma_image named by digest";; *) fix "gemma_image: name it by digest (@sha256:...)";; esac
case $ss in READY*) ok "weights snapshot $sn READY";; *) fix "weights snapshot $sn: ${ss:-not found}; make it (README)";; esac
if grep -q '^judgments_account[[:space:]]*=[[:space:]]*true' terraform.tfvars; then for s in user password; do
  chk "secret aml-judgments-$s has a value" "add it as a version (README)" gcloud secrets versions describe latest --secret="aml-judgments-$s" --project="$P"; done; fi
c=$(v platform_certificate); cl=$(echo "$c" | sed -n 's|.*/locations/\([^/]*\)/.*|\1|p'); cp=$(echo "$c" | sed -n 's|projects/\([^/]*\)/.*|\1|p')
cv=$(gcloud certificate-manager certificates describe "${c##*/}" --location="$cl" --project="$cp" --format='value(expireTime,sanDnsnames)' 2>/dev/null)
exp=$(echo "$cv" | cut -f1); san=$(echo "$cv" | cut -f2 | tr ';' ' ')
m=; set -f; for s in $san; do [ "$s" = "$host" ] && m=1; case $s in '*.'*) [ "${host#*.}" = "${s#\*.}" ] && m=1;; esac; done; set +f
[ "$cl" = asia-east1 ] && [ -n "$cv" ] && [ -n "$m" ] && ok "certificate covers $host" || fix "certificate: not found in asia-east1, or not valid for $host (names: ${san:-none})"
[ -n "$exp" ] && [ "$(date -u -d "$exp" +%s)" -gt "$(date -u -d '+30 days' +%s)" ] && ok "certificate expires $exp (over 30 days)" || fix "certificate: expires ${exp:-?}, renew it"

[ $bad = 0 ] && echo "preflight: all OK"
exit $bad
