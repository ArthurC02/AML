resource "google_project_service" "apis" {
  for_each = toset([
    "artifactregistry.googleapis.com",
    "bigquery.googleapis.com",
    "compute.googleapis.com",
    "iam.googleapis.com",
    "run.googleapis.com",
    "storage.googleapis.com",
  ])

  service            = each.value
  disable_on_destroy = false
}

resource "google_artifact_registry_repository" "aml" {
  location      = local.region
  repository_id = "aml"
  format        = "DOCKER"
  depends_on    = [google_project_service.apis]
}

# The platform's identity. No key is created: Cloud Run runs as it.
resource "google_service_account" "platform" {
  account_id   = "aml-platform"
  display_name = "AML public-data platform"
  depends_on   = [google_project_service.apis]
}

# ---- Egress: the page fetches leave from one reserved address (Direct VPC egress, Cloud NAT) ----

resource "google_compute_network" "platform" {
  name                    = "aml-platform"
  auto_create_subnetworks = false
  depends_on              = [google_project_service.apis]
}

resource "google_compute_subnetwork" "platform" {
  name                     = "aml-platform"
  region                   = local.region
  network                  = google_compute_network.platform.id
  ip_cidr_range            = "10.8.0.0/24"
  private_ip_google_access = true
}

resource "google_compute_address" "egress" {
  name   = "aml-platform-egress"
  region = local.region
}

resource "google_compute_router" "platform" {
  name    = "aml-platform"
  region  = local.region
  network = google_compute_network.platform.id
}

resource "google_compute_router_nat" "platform" {
  name                               = "aml-platform"
  region                             = local.region
  router                             = google_compute_router.platform.name
  nat_ip_allocate_option             = "MANUAL_ONLY"
  nat_ips                            = [google_compute_address.egress.self_link]
  source_subnetwork_ip_ranges_to_nat = "LIST_OF_SUBNETWORKS"

  subnetwork {
    name                    = google_compute_subnetwork.platform.id
    source_ip_ranges_to_nat = ["ALL_IP_RANGES"]
  }
}

# ---- Egress firewall: the platform reaches web servers on the internet, nothing else ----
# The page fetcher's own SSRF guard (src/Aml.Infra/Net/UrlGuard.cs, every hop) is the first line; these rules are the second,
# for a defect or a bypass of it. A received URL on any port but 80 or 443 cannot be fetched. Google always lets an instance
# reach its metadata server (169.254.169.254, which also answers DNS), whatever these rules say. Revisit the private ranges
# when the bank's network is joined to this one: the bank's addresses must stay denied.

# RFC 1918 and link-local.
resource "google_compute_firewall" "deny_private_egress" {
  name               = "aml-platform-deny-private-egress"
  network            = google_compute_network.platform.id
  direction          = "EGRESS"
  priority           = 900
  destination_ranges = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16"]

  deny {
    protocol = "all"
  }
}

resource "google_compute_firewall" "allow_web_egress" {
  name               = "aml-platform-allow-web-egress"
  network            = google_compute_network.platform.id
  direction          = "EGRESS"
  priority           = 1000
  destination_ranges = ["0.0.0.0/0"]

  allow {
    protocol = "tcp"
    ports    = ["80", "443"]
  }
}

# Everything else; ranked above only the network's implied allow-all egress (65535).
resource "google_compute_firewall" "deny_other_egress" {
  name               = "aml-platform-deny-other-egress"
  network            = google_compute_network.platform.id
  direction          = "EGRESS"
  priority           = 65534
  destination_ranges = ["0.0.0.0/0"]

  deny {
    protocol = "all"
  }
}

# ---- The platform service ----

# The platform keeps the received pages and their FETCH_PAGE jobs in a SQLite file under /data today. Cloud Run's file system
# is in memory and not durable: this service loses its pages and queued jobs on every restart, scale-in or new revision, until
# the code stores them in Cloud Storage / BigQuery (docs/feature/platform-contract.md#the-fact-store-bigquery). No disk or
# database is mounted to work around it. For the same reason it runs as exactly one instance: a second one would hold other
# pages. Its writes to /data count against the instance's memory.
#
# Cloud Run kills a stopping instance 10 s after SIGTERM by default (a longer grace period is a preview), so Batch:ShutdownTimeout (150 s) cannot be
# waited out here as in deploy/compose.yaml; an interrupted fetch job is lost with the file above in any case.
#
# Cloud Run has no read-only root file system setting, unlike deploy/compose.yaml: the image's unprivileged user and its
# own /data directory are the assumptions kept; nothing else is written.
#
# Billed once applied, with no traffic: this always-on instance, the Cloud NAT gateway and the reserved address (and the
# bank cannot call the service yet, see the invoker below).
resource "google_cloud_run_v2_service" "platform" {
  name     = "aml-platform"
  location = local.region

  # Stated, not left to the provider's default. To remove the service: set false, apply, then destroy.
  deletion_protection = true

  # Internal only: reachable from the VPC and from networks joined to it (the bank over Cloud Interconnect or VPN, through a
  # Private Service Connect endpoint), never from the internet. The bank's connection is not chosen and not built here; if it
  # ends up arriving over the internet, this becomes INGRESS_TRAFFIC_ALL and the invoker check below is the only gate.
  ingress = "INGRESS_TRAFFIC_INTERNAL_ONLY"

  template {
    service_account = google_service_account.platform.email

    # One instance, always on: the SQLite file above, and the FETCH_PAGE worker runs outside requests.
    scaling {
      min_instance_count = 1
      max_instance_count = 1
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

      # Placeholders, to be measured. CPU stays allocated between requests for the job worker.
      resources {
        limits = {
          cpu    = "1"
          memory = "1Gi"
        }
        cpu_idle = false
      }

      # /health checks the platform's database (one query). Thresholds are the provider's defaults, to be measured.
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
      # No env: no models and no search provider yet (docs/feature/system-overview.md#infrastructure-definitions); the database
      # path is the image's (deploy/Dockerfile).
    }
  }

  depends_on = [google_project_service.apis]
}

# Not public: no allUsers. Only the bank side's identity may invoke it. The bank's client sends no identity token today
# (docs/feature/platform-contract.md, identity of the caller, not built), so it cannot pass this check until it does.
resource "google_cloud_run_v2_service_iam_member" "bank_invoker" {
  name     = google_cloud_run_v2_service.platform.name
  location = local.region
  role     = "roles/run.invoker"
  member   = var.bank_invoker
}

# ---- Public document text (Cloud Storage) and the fact store (BigQuery) ----
# The code does not write either yet: they are the stores the contract designs.

# No lifecycle rule: how long public data is kept is the user's open decision (docs/plan/open-questions.md#external-sources).
# No versioning and no soft delete: a withdrawn text (a takedown) must be gone when its object is deleted, not kept as a
# noncurrent version or for the service's default 7-day soft-delete window.
resource "google_storage_bucket" "documents" {
  name                        = "${var.project_id}-aml-documents"
  location                    = upper(local.region)
  uniform_bucket_level_access = true
  public_access_prevention    = "enforced"

  versioning {
    enabled = false
  }

  soft_delete_policy {
    retention_duration_seconds = 0
  }

  depends_on = [google_project_service.apis]
}

# No access is granted to the bucket or the dataset yet: no code writes either. When the code that writes exists, the
# platform gets object rights on the bucket, and on the dataset table-level append rights plus roles/bigquery.jobUser on
# the project, not dataset-level roles/bigquery.dataEditor (which could drop the append-only tables and runs no query).

resource "google_bigquery_dataset" "facts" {
  dataset_id = "aml_public"
  location   = local.region
  depends_on = [google_project_service.apis]
}

# The six tables of docs/feature/platform-contract.md#the-fact-store-bigquery: the same columns in the same order, with the
# types, modes, partitioning and clustering the contract states; what each column holds is said there, not here. No
# default value and no policy tag: whether the name and stated-value columns get one is open in the contract. Not yet
# columns, as the contract says: extraction.status and the status of person.stage_readers (no field holds them). A query of
# a partitioned table must name the days it reads (require_partition_filter), so none scans a whole table by accident.

resource "google_bigquery_table" "document" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "document"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "fetched_at"
  }

  schema = jsonencode([
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "kind", type = "STRING", mode = "NULLABLE" },
    { name = "url", type = "STRING", mode = "NULLABLE" },
    { name = "final_url", type = "STRING", mode = "NULLABLE" },
    { name = "publisher", type = "STRING", mode = "NULLABLE" },
    { name = "title", type = "STRING", mode = "NULLABLE" },
    { name = "fetched_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "content_hash", type = "STRING", mode = "NULLABLE" },
    { name = "text_uri", type = "STRING", mode = "NULLABLE" },
    { name = "published_on", type = "STRING", mode = "NULLABLE" },
    { name = "published_on_precision", type = "STRING", mode = "NULLABLE" },
    { name = "published_on_source", type = "STRING", mode = "NULLABLE" },
    { name = "status", type = "STRING", mode = "REQUIRED" },
    { name = "problem", type = "STRING", mode = "NULLABLE" },
  ])
}

resource "google_bigquery_table" "extraction" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "extraction"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "read_at"
  }

  schema = jsonencode([
    { name = "extraction_id", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "content_hash", type = "STRING", mode = "REQUIRED" },
    { name = "schema_version", type = "INTEGER", mode = "REQUIRED" },
    { name = "pipeline_version", type = "STRING", mode = "NULLABLE" },
    { name = "rules_version", type = "STRING", mode = "NULLABLE" },
    {
      name = "models"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "name", type = "STRING", mode = "NULLABLE" },
        { name = "version", type = "STRING", mode = "NULLABLE" },
      ]
    },
    { name = "prompt_hash", type = "STRING", mode = "NULLABLE" },
    { name = "read_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "findings", type = "STRING", mode = "REPEATED" },
  ])
}

resource "google_bigquery_table" "person" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "person"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "read_at"
  }

  schema = jsonencode([
    { name = "extraction_id", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "read_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "person_n", type = "INTEGER", mode = "REQUIRED" },
    { name = "name", type = "STRING", mode = "REQUIRED" },
    { name = "forms", type = "STRING", mode = "REPEATED" },
    { name = "masked", type = "BOOLEAN", mode = "NULLABLE" },
    { name = "roles", type = "STRING", mode = "REPEATED" },
    { name = "party", type = "STRING", mode = "NULLABLE" },
    { name = "read_by", type = "STRING", mode = "REQUIRED" },
    { name = "stated_age", type = "INTEGER", mode = "NULLABLE" },
    {
      name = "stated_birth_dates"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "value", type = "STRING", mode = "REQUIRED" },
        { name = "precision", type = "STRING", mode = "REQUIRED" },
      ]
    },
    { name = "stated_gender", type = "STRING", mode = "NULLABLE" },
    {
      name = "identifiers"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "kind", type = "STRING", mode = "REQUIRED" },
        { name = "value", type = "STRING", mode = "NULLABLE" },
      ]
    },
    { name = "residence", type = "STRING", mode = "REPEATED" },
    { name = "occupation", type = "STRING", mode = "REPEATED" },
    { name = "stage", type = "STRING", mode = "REQUIRED" },
    { name = "stage_basis", type = "STRING", mode = "NULLABLE" },
    { name = "stage_reason_codes", type = "STRING", mode = "REPEATED" },
    {
      name = "stage_readers"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "reader", type = "STRING", mode = "REQUIRED" },
        { name = "stage", type = "STRING", mode = "NULLABLE" },
        { name = "quote", type = "STRING", mode = "NULLABLE" },
      ]
    },
    {
      name = "evidence"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "field", type = "STRING", mode = "NULLABLE" },
        { name = "quote", type = "STRING", mode = "NULLABLE" },
        { name = "offset", type = "INTEGER", mode = "NULLABLE" },
        { name = "length", type = "INTEGER", mode = "NULLABLE" },
      ]
    },
  ])
}

resource "google_bigquery_table" "event" {
  dataset_id               = google_bigquery_dataset.facts.dataset_id
  table_id                 = "event"
  deletion_protection      = true
  clustering               = ["document_key"]
  require_partition_filter = true

  time_partitioning {
    type  = "DAY"
    field = "read_at"
  }

  schema = jsonencode([
    { name = "extraction_id", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "read_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "event_n", type = "INTEGER", mode = "REQUIRED" },
    { name = "person_n", type = "INTEGER", mode = "NULLABLE" },
    { name = "step", type = "STRING", mode = "REQUIRED" },
    { name = "offence_category", type = "STRING", mode = "REPEATED" },
    { name = "court", type = "STRING", mode = "NULLABLE" },
    { name = "case_number", type = "STRING", mode = "NULLABLE" },
    {
      name = "dates"
      type = "RECORD"
      mode = "REPEATED"
      fields = [
        { name = "text", type = "STRING", mode = "NULLABLE" },
        { name = "value", type = "STRING", mode = "NULLABLE" },
        { name = "precision", type = "STRING", mode = "NULLABLE" },
      ]
    },
    { name = "certainty", type = "STRING", mode = "REQUIRED" },
    { name = "quote", type = "STRING", mode = "REQUIRED" },
    { name = "offset", type = "INTEGER", mode = "NULLABLE" },
    { name = "length", type = "INTEGER", mode = "NULLABLE" },
  ])
}

# No partition: the contract states none for name_key, which is rebuilt whole from the current extractions.
resource "google_bigquery_table" "name_key" {
  dataset_id          = google_bigquery_dataset.facts.dataset_id
  table_id            = "name_key"
  deletion_protection = true
  clustering          = ["name_key"]

  schema = jsonencode([
    { name = "name_key", type = "STRING", mode = "REQUIRED" },
    { name = "key_kind", type = "STRING", mode = "REQUIRED" },
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "person_n", type = "INTEGER", mode = "REQUIRED" },
    { name = "masked", type = "BOOLEAN", mode = "NULLABLE" },
    { name = "stated_birth_year_min", type = "INTEGER", mode = "NULLABLE" },
    { name = "stated_birth_year_max", type = "INTEGER", mode = "NULLABLE" },
    { name = "has_identifier", type = "BOOLEAN", mode = "NULLABLE" },
  ])
}

# No partition and no clustering: the contract states none for tombstone.
resource "google_bigquery_table" "tombstone" {
  dataset_id          = google_bigquery_dataset.facts.dataset_id
  table_id            = "tombstone"
  deletion_protection = true

  schema = jsonencode([
    { name = "document_key", type = "STRING", mode = "REQUIRED" },
    { name = "removed_at", type = "TIMESTAMP", mode = "REQUIRED" },
    { name = "reason", type = "STRING", mode = "NULLABLE" },
  ])
}
