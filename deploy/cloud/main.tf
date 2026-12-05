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

# ---- The platform service ----

# The platform keeps the received pages and their FETCH_PAGE jobs in a SQLite file under /data today. Cloud Run's file system
# is in memory and not durable: this service loses its pages and queued jobs on every restart, scale-in or new revision, until
# the code stores them in Cloud Storage / BigQuery (docs/feature/platform-contract.md#the-fact-store-bigquery). No disk or
# database is mounted to work around it. For the same reason it runs as exactly one instance: a second one would hold other
# pages. Its writes to /data count against the instance's memory.
#
# Cloud Run has no read-only root file system setting, unlike deploy/compose.yaml: the image's unprivileged user and its
# own /data directory are the assumptions kept; nothing else is written.
resource "google_cloud_run_v2_service" "platform" {
  name     = "aml-platform"
  location = local.region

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
      # No env: deploy/compose.yaml gives the platform none; its database path is the image's (deploy/Dockerfile).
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
resource "google_storage_bucket" "documents" {
  name                        = "${var.project_id}-aml-documents"
  location                    = "ASIA-EAST1"
  uniform_bucket_level_access = true
  public_access_prevention    = "enforced"

  versioning {
    enabled = true
  }

  depends_on = [google_project_service.apis]
}

resource "google_storage_bucket_iam_member" "platform_documents" {
  bucket = google_storage_bucket.documents.name
  role   = "roles/storage.objectUser"
  member = google_service_account.platform.member
}

resource "google_bigquery_dataset" "facts" {
  dataset_id = "aml_public"
  location   = local.region
  depends_on = [google_project_service.apis]
}

resource "google_bigquery_dataset_iam_member" "platform_facts" {
  dataset_id = google_bigquery_dataset.facts.dataset_id
  role       = "roles/bigquery.dataEditor"
  member     = google_service_account.platform.member
}

# The six tables of docs/feature/platform-contract.md#the-fact-store-bigquery, which names their columns but states no
# column's type. A BigQuery column cannot be defined without one, and partitioning and clustering need their columns, so
# each table is created empty of schema until the contract states the types; its columns, partitioning and clustering are
# the contract's, not repeated here.
resource "google_bigquery_table" "facts" {
  for_each = toset(["document", "extraction", "person", "event", "name_key", "tombstone"])

  dataset_id          = google_bigquery_dataset.facts.dataset_id
  table_id            = each.value
  deletion_protection = true
}
