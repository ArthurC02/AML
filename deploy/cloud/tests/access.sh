#!/usr/bin/env bash
# What tofu test cannot see: a resource it does not name. This is the whole list of the resources that let someone in, give
# a right or open a way through the network; one more, or one less, fails until it is written here, and so read by someone.
#   bash deploy/cloud/tests/access.sh [<folder of the .tf files>]
set -euo pipefail
cd "${1:-$(dirname "$0")/..}"

expected='google_artifact_registry_repository_iam_member.gemma_image
google_bigquery_dataset_iam_member.read
google_bigquery_table_iam_member.write
google_cloud_run_v2_service.acquisition
google_cloud_run_v2_service.evidence_api
google_cloud_run_v2_service.search
google_cloud_run_v2_service_iam_member.invokers
google_cloud_tasks_queue_iam_member.enqueue
google_compute_firewall.allow_gemma_egress
google_compute_firewall.allow_gemma_ingress
google_compute_firewall.allow_web_egress
google_compute_firewall.deny_other_egress
google_compute_firewall.deny_private_egress
google_compute_forwarding_rule.platform
google_iam_workload_identity_pool.bank
google_iam_workload_identity_pool_provider.bank
google_kms_crypto_key_iam_member.agents
google_project_iam_audit_config.storage
google_project_iam_custom_role.fact_writer
google_project_iam_custom_role.object_lister
google_project_iam_member.project_roles
google_secret_manager_secret_iam_member.judgments
google_service_account_iam_member.bank_host_federation
google_service_account_iam_member.search_as_task
google_storage_bucket_iam_member.list
google_storage_bucket_iam_member.models
google_storage_bucket_iam_member.objects'

found=$(cat ./*.tf | tr -d '\r' \
  | sed -nE 's/^[[:space:]]*resource[[:space:]]+"([^"]+)"[[:space:]]+"([^"]+)".*/\1.\2/p' \
  | grep -E '^[^.]*(iam_|firewall|forwarding_rule|_acl|_access|access_control|cloud_run|cloudfunctions)' | LC_ALL=C sort)

if ! diff <(echo "$expected") <(echo "$found"); then
  echo "The resources that give access are not the ones listed in $0 (< listed, > defined)." >&2
  exit 1
fi

# A public or a whole-pool member, a service that checks no invoker, or a definition the list above cannot read.
if grep -nE 'allUsers|allAuthenticatedUsers|principalSet:|invoker_iam_disabled|^[[:space:]]*module[[:space:]]' ./*.tf || compgen -G './*.tf.json' || compgen -G './*.tofu*'; then
  echo "None of these may appear in the definitions." >&2
  exit 1
fi
echo "access: the listed resources and no public member"
