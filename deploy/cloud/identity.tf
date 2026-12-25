resource "google_service_account" "accounts" {
  for_each = {
    evidence-api = "Public Evidence API"
    search       = "Search orchestration"
    acquisition  = "Data acquisition"
    gemma        = "The Gemma instance"
    task         = "Carried by the document tasks"
    schedule     = "Carried by the scheduled calls"
    bank-host    = "The bank host, by federation"
  }

  account_id   = "aml-${each.key}"
  display_name = "AML: ${each.value}"
  depends_on   = [google_project_service.apis]
}

locals {
  emails = { for key, account in google_service_account.accounts : key => "${account.account_id}@${var.project_id}.iam.gserviceaccount.com" }
}

resource "google_cloud_run_v2_service_iam_member" "invokers" {
  for_each = {
    bank-host    = google_cloud_run_v2_service.evidence_api.name
    evidence-api = google_cloud_run_v2_service.search.name
    schedule     = google_cloud_run_v2_service.search.name
    task         = google_cloud_run_v2_service.acquisition.name
  }

  name     = each.value
  location = local.region
  role     = "roles/run.invoker"
  member   = "serviceAccount:${local.emails[each.key]}"
}

locals {
  bank_subject = "system:serviceaccount:aml:aml-bank"
}

resource "google_iam_workload_identity_pool" "bank" {
  workload_identity_pool_id = "aml-bank"
  display_name              = "The bank's cluster"
  depends_on                = [google_project_service.apis]
}

resource "google_iam_workload_identity_pool_provider" "bank" {
  workload_identity_pool_id          = google_iam_workload_identity_pool.bank.workload_identity_pool_id
  workload_identity_pool_provider_id = "bank-cluster"
  attribute_mapping                  = { "google.subject" = "assertion.sub" }
  attribute_condition                = "assertion.sub == '${local.bank_subject}'"

  oidc {
    issuer_uri = var.bank_cluster_issuer
    jwks_json  = var.bank_cluster_jwks
  }
}

resource "google_service_account_iam_member" "bank_host_federation" {
  service_account_id = "projects/${var.project_id}/serviceAccounts/${local.emails["bank-host"]}"
  role               = "roles/iam.workloadIdentityUser"
  member             = "principal://iam.googleapis.com/projects/${data.google_project.this.number}/locations/global/workloadIdentityPools/${google_iam_workload_identity_pool.bank.workload_identity_pool_id}/subject/${local.bank_subject}"
}

locals {
  objects = "projects/_/buckets/${google_storage_bucket.documents.name}/objects"

  object_rights = {
    evidence-api = { role = "roles/storage.objectViewer", prefixes = ["documents/", "judgments/"] }
    search       = { role = "roles/storage.objectUser", prefixes = ["documents/", "pending/", "transient/", "judgments/"] }
    acquisition  = { role = "roles/storage.objectUser", prefixes = ["documents/", "pending/", "sites/"] }
  }
}

resource "google_storage_bucket_iam_member" "objects" {
  for_each = local.object_rights

  bucket = google_storage_bucket.documents.name
  role   = each.value.role
  member = "serviceAccount:${local.emails[each.key]}"

  condition {
    title      = "by-prefix"
    expression = join(" || ", [for prefix in each.value.prefixes : "resource.name.startsWith(\"${local.objects}/${prefix}\")"])
  }
}

resource "google_project_iam_custom_role" "object_lister" {
  role_id     = "amlObjectLister"
  title       = "AML object lister"
  permissions = ["storage.objects.list"]
  depends_on  = [google_project_service.apis]
}

resource "google_storage_bucket_iam_member" "list" {
  for_each = local.object_rights

  bucket = google_storage_bucket.documents.name
  role   = "projects/${var.project_id}/roles/${google_project_iam_custom_role.object_lister.role_id}"
  member = "serviceAccount:${local.emails[each.key]}"
}

resource "google_project_iam_custom_role" "fact_writer" {
  role_id     = "amlFactWriter"
  title       = "AML fact writer"
  permissions = ["bigquery.tables.get", "bigquery.tables.getData", "bigquery.tables.updateData"]
  depends_on  = [google_project_service.apis]
}

resource "google_bigquery_table_iam_member" "write" {
  for_each = {
    document   = google_bigquery_table.document.table_id
    extraction = google_bigquery_table.extraction.table_id
    person     = google_bigquery_table.person.table_id
    event      = google_bigquery_table.event.table_id
    name_key   = google_bigquery_table.name_key.table_id
    tombstone  = google_bigquery_table.tombstone.table_id
  }

  dataset_id = google_bigquery_dataset.facts.dataset_id
  table_id   = each.value
  role       = "projects/${var.project_id}/roles/${google_project_iam_custom_role.fact_writer.role_id}"
  member     = "serviceAccount:${local.emails["acquisition"]}"
}

resource "google_bigquery_dataset_iam_member" "read" {
  dataset_id = google_bigquery_dataset.facts.dataset_id
  role       = "roles/bigquery.dataViewer"
  member     = "serviceAccount:${local.emails["evidence-api"]}"
}

resource "google_project_iam_member" "project_roles" {
  for_each = {
    acquisition = "roles/bigquery.jobUser"
    search      = "roles/aiplatform.user"
    gemma       = "roles/logging.logWriter"
  }

  project = var.project_id
  role    = each.value
  member  = "serviceAccount:${local.emails[each.key]}"
}

resource "google_cloud_tasks_queue_iam_member" "enqueue" {
  for_each = { pages = google_cloud_tasks_queue.pages.name, judgments = google_cloud_tasks_queue.judgments.name }

  name     = each.value
  location = local.region
  role     = "roles/cloudtasks.enqueuer"
  member   = "serviceAccount:${local.emails["search"]}"
}

resource "google_service_account_iam_member" "search_as_task" {
  service_account_id = "projects/${var.project_id}/serviceAccounts/${local.emails["task"]}"
  role               = "roles/iam.serviceAccountUser"
  member             = "serviceAccount:${local.emails["search"]}"
}

resource "google_secret_manager_secret_iam_member" "judgments" {
  for_each = { for pair in setproduct(["user", "password"], ["search", "acquisition"]) : "${pair[0]}-${pair[1]}" => { secret = pair[0], account = pair[1] } }

  secret_id = google_secret_manager_secret.judgments[each.value.secret].secret_id
  role      = "roles/secretmanager.secretAccessor"
  member    = "serviceAccount:${local.emails[each.value.account]}"
}

resource "google_artifact_registry_repository_iam_member" "gemma_image" {
  repository = google_artifact_registry_repository.aml.name
  location   = local.region
  role       = "roles/artifactregistry.reader"
  member     = "serviceAccount:${local.emails["gemma"]}"
}
