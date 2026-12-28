locals {
  operations = ["readUrls", "getDocument", "getDocuments", "searchWeb", "readText", "lookupPersons"]

  callers = merge(var.other_callers, {
    bank = { account = local.emails["bank-host"], operations = local.operations, page_text = true }
  })

  caller_env = merge([
    for name, caller in local.callers : merge(
      {
        "Callers__${name}__Account"  = caller.account
        "Callers__${name}__PageText" = tostring(caller.page_text)
      },
      { for i, operation in caller.operations : "Callers__${name}__Operations__${i}" => operation }
    )
  ]...)
}

resource "google_cloud_run_v2_service_iam_member" "other_callers" {
  for_each = var.other_callers

  name     = google_cloud_run_v2_service.evidence_api.name
  location = local.region
  role     = "roles/run.invoker"
  member   = "serviceAccount:${each.value.account}"
}

resource "google_bigquery_dataset" "usage" {
  dataset_id                      = "aml_usage"
  location                        = local.region
  default_partition_expiration_ms = var.usage_retention_days == null ? null : var.usage_retention_days * 86400000

  default_encryption_configuration {
    kms_key_name = google_kms_crypto_key.keys["bigquery"].id
  }

  depends_on = [google_kms_crypto_key_iam_member.agents]
}

resource "google_logging_project_sink" "usage" {
  name                   = "aml-usage"
  destination            = "bigquery.googleapis.com/projects/${var.project_id}/datasets/${google_bigquery_dataset.usage.dataset_id}"
  unique_writer_identity = true

  filter = join(" AND ", [
    "resource.type = \"cloud_run_revision\"",
    "resource.labels.service_name = (\"${google_cloud_run_v2_service.evidence_api.name}\" OR \"${google_cloud_run_v2_service.acquisition.name}\")",
    "log_id(\"run.googleapis.com/stdout\")",
    "jsonPayload.Category = \"Aml.Hosting.Host.RequestLineLogging\"",
    "jsonPayload.State.Units >= 0",
  ])

  bigquery_options {
    use_partitioned_tables = true
  }
}

resource "google_bigquery_dataset_iam_member" "usage_writer" {
  dataset_id = google_bigquery_dataset.usage.dataset_id
  role       = "roles/bigquery.dataEditor"
  member     = google_logging_project_sink.usage.writer_identity
}
