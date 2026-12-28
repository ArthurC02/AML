locals {
  task_attempts = 5

  task_concurrency = 4

  judgment_account = var.judgments_account ? { Judgments__User = "user", Judgments__Password = "password" } : {}

  store_env = {
    GoogleCloud__Project  = var.project_id
    GoogleCloud__Location = local.region
    GoogleCloud__Bucket   = google_storage_bucket.documents.name

    Logging__Console__FormatterName = "json"
  }

  reader_env = merge(local.models_env, {
    GoogleCloud__Dataset            = google_bigquery_dataset.facts.dataset_id
    StageModels__LlmUrl             = "https://generativelanguage.googleapis.com/v1beta/openai"
    StageModels__LlmModel           = var.llm_model
    StageModels__LlmReasoningEffort = "low"
  })
}

resource "google_cloud_run_v2_service" "search" {
  name     = "aml-search"
  location = local.region

  deletion_protection = var.services_deletion_protection

  ingress = "INGRESS_TRAFFIC_INTERNAL_ONLY"

  template {
    service_account = local.emails["search"]
    encryption_key  = google_kms_crypto_key.keys["run"].id
    timeout         = "300s"

    scaling {
      min_instance_count = 0
      max_instance_count = 2
    }

    vpc_access {
      egress = "ALL_TRAFFIC"
      network_interfaces {
        network    = google_compute_network.platform.id
        subnetwork = google_compute_subnetwork.platform.id
      }
    }

    containers {
      image = var.platform_image

      ports {
        container_port = 8080
      }

      resources {
        limits = { cpu = "1", memory = "1Gi" }
      }

      dynamic "env" {
        for_each = merge(local.store_env, {
          Platform__Role                     = "search"
          GoogleCloud__Tasks__Queue          = google_cloud_tasks_queue.pages.name
          GoogleCloud__Tasks__JudgmentQueue  = google_cloud_tasks_queue.judgments.name
          GoogleCloud__Tasks__Url            = google_cloud_run_v2_service.acquisition.uri
          GoogleCloud__Tasks__ServiceAccount = local.emails["task"]
          GoogleCloud__Tasks__MaxAttempts    = tostring(local.task_attempts)
          Search__Provider                   = "vertex"
          Search__Vertex__Model              = var.vertex_model
          Search__Vertex__Location           = var.vertex_location
          },
          { for n, host in var.search_allowed_hosts : "Search__AllowedHosts__${n}" => host },
          { for n, kind in var.judgment_kinds : "Judgments__Kinds__${n}" => kind },
          { for n, court in var.judgment_courts : "Judgments__Courts__${n}" => court },
        )
        content {
          name  = env.key
          value = env.value
        }
      }

      dynamic "env" {
        for_each = local.judgment_account
        content {
          name = env.key
          value_source {
            secret_key_ref {
              secret  = google_secret_manager_secret.judgments[env.value].secret_id
              version = "latest"
            }
          }
        }
      }

      startup_probe {
        http_get {
          path = "/health"
        }
      }
      liveness_probe {
        http_get {
          path = "/health"
        }
      }
    }
  }

  depends_on = [google_kms_crypto_key_iam_member.agents, google_secret_manager_secret_iam_member.judgments]
}

resource "google_cloud_run_v2_service" "acquisition" {
  name                = "aml-acquisition"
  location            = local.region
  deletion_protection = var.services_deletion_protection
  ingress             = "INGRESS_TRAFFIC_INTERNAL_ONLY"

  template {
    service_account = local.emails["acquisition"]
    encryption_key  = google_kms_crypto_key.keys["run"].id

    timeout                          = "600s"
    max_instance_request_concurrency = local.task_concurrency

    scaling {
      min_instance_count = 0
      max_instance_count = var.acquisition_max_instances + 1
    }

    vpc_access {
      egress = "ALL_TRAFFIC"
      network_interfaces {
        network    = google_compute_network.platform.id
        subnetwork = google_compute_subnetwork.platform.id
      }
    }

    containers {
      image = var.platform_image

      ports {
        container_port = 8080
      }

      resources {
        limits = local.reader_limits
      }

      dynamic "env" {
        for_each = merge(local.store_env, local.reader_env, {
          Platform__Role                  = "acquisition"
          GoogleCloud__Tasks__MaxAttempts = tostring(local.task_attempts)
        })
        content {
          name  = env.key
          value = env.value
        }
      }

      dynamic "env" {
        for_each = local.judgment_account
        content {
          name = env.key
          value_source {
            secret_key_ref {
              secret  = google_secret_manager_secret.judgments[env.value].secret_id
              version = "latest"
            }
          }
        }
      }

      env {
        name = "StageModels__LlmApiKey"
        value_source {
          secret_key_ref {
            secret  = google_secret_manager_secret.llm.secret_id
            version = "latest"
          }
        }
      }

      dynamic "volume_mounts" {
        for_each = var.models_version[*]
        content {
          name       = "models"
          mount_path = local.models_path
        }
      }

      startup_probe {
        failure_threshold = 24
        http_get {
          path = "/health"
        }
      }
      liveness_probe {
        http_get {
          path = "/health"
        }
      }
    }

    dynamic "volumes" {
      for_each = var.models_version[*]
      content {
        name = "models"
        gcs {
          bucket    = google_storage_bucket.models.name
          read_only = true
        }
      }
    }
  }

  depends_on = [google_kms_crypto_key_iam_member.agents, google_storage_bucket_iam_member.models, google_secret_manager_secret_iam_member.judgments, google_secret_manager_secret_iam_member.llm]
}

resource "google_cloud_tasks_queue" "pages" {
  name     = "aml-pages"
  location = local.region

  rate_limits {
    max_dispatches_per_second = 2
    max_concurrent_dispatches = local.task_concurrency * var.acquisition_max_instances
  }

  retry_config {
    max_attempts  = local.task_attempts
    min_backoff   = "10s"
    max_backoff   = "300s"
    max_doublings = 5
  }

  depends_on = [google_project_service.apis]
}

resource "google_cloud_tasks_queue" "judgments" {
  name     = "aml-judgments"
  location = local.region

  rate_limits {
    max_dispatches_per_second = 2
    max_concurrent_dispatches = local.task_concurrency
  }

  retry_config {
    max_attempts  = 100
    min_backoff   = "300s"
    max_backoff   = "3600s"
    max_doublings = 4
  }

  depends_on = [google_project_service.apis]
}

resource "google_secret_manager_secret" "judgments" {
  for_each  = toset(["user", "password"])
  secret_id = "aml-judgments-${each.key}"

  replication {
    user_managed {
      replicas {
        location = local.region
      }
    }
  }

  depends_on = [google_project_service.apis]
}

resource "google_secret_manager_secret" "llm" {
  secret_id = "aml-llm-key"

  replication {
    user_managed {
      replicas {
        location = local.region
      }
    }
  }

  depends_on = [google_project_service.apis]
}

resource "google_cloud_scheduler_job" "schedules" {
  for_each = {
    sweep      = { schedule = "*/5 * * * *", deadline = "240s" }
    collection = { schedule = "15 0-6 * * *", deadline = "300s" }
  }

  name             = "aml-${each.key}"
  region           = local.region
  schedule         = each.value.schedule
  time_zone        = "Asia/Taipei"
  attempt_deadline = each.value.deadline

  http_target {
    http_method = "POST"
    uri         = "${google_cloud_run_v2_service.search.uri}/internal/${each.key}"

    oidc_token {
      service_account_email = local.emails["schedule"]
      audience              = google_cloud_run_v2_service.search.uri
    }
  }
}
