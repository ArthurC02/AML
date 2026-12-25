# Collection and search: the services search and acquisition, the task queues between them, the account of the judgment
# source, and the schedules
# (docs/plan/cloud-platform.md#services). Every number here is a placeholder, to be measured.
#
# Every service: Cloud Run kills a stopping instance 10 s after SIGTERM by default (a longer grace period is a preview), and
# has no read-only root file system setting, unlike deploy/compose.yaml: the image's unprivileged user is what is kept.

locals {
  # Attempts of one task, the first included: the queue's limit, which acquisition compares with the task's retry count to
  # know its last attempt.
  task_attempts = 5

  # How many tasks one instance of acquisition works on at once; the two queues send no more than all its instances take.
  task_concurrency = 4

  # The settings that hold the judgment source's account, each from its secret; none before the secrets have a value.
  judgment_account = var.judgments_account ? { Judgments__User = "user", Judgments__Password = "password" } : {}

  store_env = {
    GoogleCloud__Project  = var.project_id
    GoogleCloud__Location = local.region
    GoogleCloud__Bucket   = google_storage_bucket.documents.name
  }

  # Of the services that read text: the facts, the Gemma server and the model files (extraction.tf).
  reader_env = merge(local.models_env, {
    GoogleCloud__Dataset  = google_bigquery_dataset.facts.dataset_id
    StageModels__LlmUrl   = "http://${google_compute_address.gemma.address}:${local.gemma_port}"
    StageModels__LlmModel = var.gemma_model
  })
}

# The grounding search, the URLs submitted, the sweep and the collection of court judgments. Invoked by evidence-api and Cloud Scheduler.
resource "google_cloud_run_v2_service" "search" {
  name     = "aml-search"
  location = local.region

  # False only until the first start succeeds (deploy.sh). To remove a service: set false, apply, then destroy.
  deletion_protection = var.services_deletion_protection

  # Never from the internet: from this network, and from Cloud Scheduler and Cloud Tasks of this project at the run.app URL.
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

# One task a request, a web page's or a court judgment's: fetch, main text, readings, page judgment, the facts. Invoked by
# the queues' tasks only.
resource "google_cloud_run_v2_service" "acquisition" {
  name                = "aml-acquisition"
  location            = local.region
  deletion_protection = var.services_deletion_protection
  ingress             = "INGRESS_TRAFFIC_INTERNAL_ONLY"

  template {
    service_account = local.emails["acquisition"]
    encryption_key  = google_kms_crypto_key.keys["run"].id

    # Cloud Tasks gives a task up after 10 minutes unless the task's own dispatch deadline says otherwise.
    timeout                          = "600s"
    max_instance_request_concurrency = local.task_concurrency

    # A site's delay holds among the instances by the bucket's sites/ objects (docs/feature/external-sources.md#among-instances).
    # One instance more than the pages' queue fills: the judgments' queue fills that one.
    scaling {
      min_instance_count = 0
      max_instance_count = var.acquisition_max_instances + 1
    }

    vpc_access {
      egress = "ALL_TRAFFIC"
      network_interfaces {
        network    = google_compute_network.platform.id
        subnetwork = google_compute_subnetwork.platform.id
        tags       = [local.gemma_client]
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

      dynamic "volume_mounts" {
        for_each = var.models_version[*]
        content {
          name       = "models"
          mount_path = local.models_path
        }
      }

      # Long enough to load the models before the first answer; a placeholder.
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

  depends_on = [google_kms_crypto_key_iam_member.agents, google_storage_bucket_iam_member.models, google_secret_manager_secret_iam_member.judgments]
}

# search creates each task with acquisition's URL and the identity aml-task, which may invoke acquisition only.
# No customer-managed key: this provider version has no argument for it, and a task holds a page id, no text.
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

# The court judgments' own: their source answers from 00:00 to 06:00 in Taipei only, so a task spends most of its attempts at a
# closed source and has many of them, about four days' worth; and a night's judgments never stand before a page someone waits
# for. The number of attempts is the code's too (PageWork.JudgmentAttempts), by which it knows the last.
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

# The account of the judgment source: the two secrets' names only. The operator adds each value as a version
# (deploy/README.md), so none is in the code or the state. No customer-managed key: that would be a fifth key and a right for
# Secret Manager's agent, for one account's name and password, which Google encrypts by default. Kept in the region.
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

resource "google_cloud_scheduler_job" "schedules" {
  for_each = {
    # Creates again the task of each unfinished page.
    sweep = { schedule = "*/5 * * * *", deadline = "240s" }
    # Submits the judgments changed, within the source's hours; each later call goes on where the one before stopped and sees what
    # has been read. The last comes when the source has closed and only does that.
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
