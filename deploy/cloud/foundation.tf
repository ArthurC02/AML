resource "google_project_service" "apis" {
  for_each = toset([
    "aiplatform.googleapis.com",
    "artifactregistry.googleapis.com",
    "bigquery.googleapis.com",
    "certificatemanager.googleapis.com",
    "cloudkms.googleapis.com",
    "cloudresourcemanager.googleapis.com",
    "cloudscheduler.googleapis.com",
    "cloudtasks.googleapis.com",
    "compute.googleapis.com",
    "iam.googleapis.com",
    "iamcredentials.googleapis.com",
    "logging.googleapis.com",
    "monitoring.googleapis.com",
    "run.googleapis.com",
    "secretmanager.googleapis.com",
    "storage.googleapis.com",
    "sts.googleapis.com",
  ])

  service            = each.value
  disable_on_destroy = false
}

data "google_project" "this" {}

resource "google_artifact_registry_repository" "aml" {
  location      = local.region
  repository_id = "aml"
  format        = "DOCKER"
  depends_on    = [google_project_service.apis]
}

resource "google_compute_network" "platform" {
  name                    = "aml-platform"
  auto_create_subnetworks = false
  depends_on              = [google_project_service.apis]
}

resource "google_compute_subnetwork" "platform" {
  name                     = "aml-platform"
  region                   = local.region
  network                  = google_compute_network.platform.id
  ip_cidr_range            = cidrsubnet(var.network_range, 3, 0)
  private_ip_google_access = true
}

resource "google_compute_address" "egress" {
  name       = "aml-platform-egress"
  region     = local.region
  depends_on = [google_project_service.apis]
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

resource "google_compute_firewall" "allow_gemma_egress" {
  name               = "aml-platform-allow-gemma-egress"
  network            = google_compute_network.platform.id
  direction          = "EGRESS"
  priority           = 800
  target_tags        = [local.gemma_client]
  destination_ranges = ["${google_compute_address.gemma.address}/32"]

  allow {
    protocol = "tcp"
    ports    = [local.gemma_port]
  }
}

resource "google_compute_firewall" "deny_private_egress" {
  name               = "aml-platform-deny-private-egress"
  network            = google_compute_network.platform.id
  direction          = "EGRESS"
  priority           = 900
  destination_ranges = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "169.254.0.0/16"]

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
