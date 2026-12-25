# What every layer stands on: the APIs, the image repository, the network the services leave through.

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

# Read at plan, so the plan names the members made from the project's number. The APIs are on by then (deploy/README.md, step 3).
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

# The three services' egress (Direct VPC egress). Private Google Access is also what makes evidence-api's call to search
# count as internal traffic.
resource "google_compute_subnetwork" "platform" {
  name                     = "aml-platform"
  region                   = local.region
  network                  = google_compute_network.platform.id
  ip_cidr_range            = cidrsubnet(var.network_range, 3, 0)
  private_ip_google_access = true
}

# ---- Egress: the page fetches leave from one reserved address (Cloud NAT) ----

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

# ---- Egress firewall: web servers on the internet, the Gemma server for the services that read, nothing else ----
# The page fetcher's own SSRF guard (src/Aml.Infra/Net/UrlGuard.cs, every hop) is the first line; these rules are the second,
# for a defect or a bypass of it. A received URL on any port but 80 or 443 cannot be fetched. Google always lets an instance
# reach its metadata server (169.254.169.254, which also answers DNS), whatever these rules say. The VPN brings routes to
# the bank's private ranges into this network: the deny below keeps every service from using them.

# Only a revision carrying the tag local.gemma_client (evidence-api and acquisition, never search).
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

# RFC 1918, shared address space (RFC 6598) and link-local.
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
