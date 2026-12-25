resource "google_kms_key_ring" "aml" {
  name       = "aml-platform"
  location   = local.region
  depends_on = [google_project_service.apis]
}

resource "google_kms_crypto_key" "keys" {
  for_each = toset(["storage", "bigquery", "disk", "run"])

  name            = each.value
  key_ring        = google_kms_key_ring.aml.id
  rotation_period = "7776000s"

  lifecycle {
    prevent_destroy = true
  }
}

data "google_storage_project_service_account" "agent" {
  depends_on = [google_project_service.apis]
}

data "google_bigquery_default_service_account" "agent" {
  depends_on = [google_project_service.apis]
}

resource "google_kms_crypto_key_iam_member" "agents" {
  for_each = {
    storage  = data.google_storage_project_service_account.agent.email_address
    bigquery = data.google_bigquery_default_service_account.agent.email
    disk     = "service-${data.google_project.this.number}@compute-system.iam.gserviceaccount.com"
    run      = "service-${data.google_project.this.number}@serverless-robot-prod.iam.gserviceaccount.com"
  }

  crypto_key_id = google_kms_crypto_key.keys[each.key].id
  role          = "roles/cloudkms.cryptoKeyEncrypterDecrypter"
  member        = "serviceAccount:${each.value}"
}

resource "google_project_iam_audit_config" "storage" {
  project = var.project_id
  service = "storage.googleapis.com"

  audit_log_config {
    log_type = "DATA_READ"
  }
  audit_log_config {
    log_type = "DATA_WRITE"
  }

  depends_on = [google_project_service.apis]
}

locals {
  queue_filter = "resource.type = \"cloud_tasks_queue\" AND resource.labels.queue_id = \"${google_cloud_tasks_queue.pages.name}\""

  alerts = {
    "service errors" = {
      filter    = "resource.type = \"cloud_run_revision\" AND metric.type = \"run.googleapis.com/request_count\" AND metric.labels.response_code_class = \"5xx\""
      aligner   = "ALIGN_DELTA"
      threshold = 5
      duration  = "0s"
    }
    "task attempts failing" = {
      filter    = "${local.queue_filter} AND metric.type = \"cloudtasks.googleapis.com/queue/task_attempt_count\" AND metric.labels.response_code != \"ok\""
      aligner   = "ALIGN_DELTA"
      threshold = 10
      duration  = "0s"
    }
    "document backlog" = {
      filter    = "${local.queue_filter} AND metric.type = \"cloudtasks.googleapis.com/queue/depth\""
      aligner   = "ALIGN_MIN"
      threshold = 100
      duration  = "1800s"
    }
    "tasks waiting" = {
      filter    = "${local.queue_filter} AND metric.type = \"cloudtasks.googleapis.com/queue/task_attempt_delays\""
      aligner   = "ALIGN_PERCENTILE_95"
      threshold = 600000
      duration  = "0s"
    }
  }
}

resource "google_monitoring_alert_policy" "over_threshold" {
  for_each = local.alerts

  display_name          = "AML platform: ${each.key}"
  combiner              = "OR"
  notification_channels = var.alert_channels

  conditions {
    display_name = each.key

    condition_threshold {
      filter          = each.value.filter
      comparison      = "COMPARISON_GT"
      threshold_value = each.value.threshold
      duration        = each.value.duration

      aggregations {
        alignment_period     = "300s"
        per_series_aligner   = each.value.aligner
        cross_series_reducer = "REDUCE_SUM"
      }
    }
  }

  depends_on = [google_project_service.apis]
}

resource "google_monitoring_alert_policy" "gemma_down" {
  display_name          = "AML platform: Gemma instance down"
  combiner              = "OR"
  notification_channels = var.alert_channels

  conditions {
    display_name = "no uptime reported"

    condition_absent {
      filter   = "resource.type = \"gce_instance\" AND metric.type = \"compute.googleapis.com/instance/uptime\" AND metric.labels.instance_name = \"${google_compute_instance.gemma.name}\""
      duration = "600s"

      aggregations {
        alignment_period   = "60s"
        per_series_aligner = "ALIGN_RATE"
      }
    }
  }
}
