# The bank's API: evidence-api behind a regional internal load balancer, reached from the bank over HA VPN.

locals {
  platform_url = "https://${var.platform_host}"
}

# Every operation of the platform contract (docs/feature/platform-contract.md). Invoked by the bank host only.
resource "google_cloud_run_v2_service" "evidence_api" {
  name                = "aml-evidence-api"
  location            = local.region
  deletion_protection = var.services_deletion_protection

  # Internal: this network and the internal load balancer below, never the internet.
  ingress = "INGRESS_TRAFFIC_INTERNAL_ONLY"

  # The audience the bank's identity token names; the service's own run.app URL is not reachable from the bank.
  custom_audiences = [local.platform_url]

  template {
    service_account = local.emails["evidence-api"]
    encryption_key  = google_kms_crypto_key.keys["run"].id

    # A stream's longest: search's answer (Platform__TimeoutSeconds below), the wait a caller may ask for (300 s), and the last
    # pages. The load balancer's serverless backend has no timeout to set; that it holds a stream this long is to be measured.
    timeout = "450s"

    scaling {
      min_instance_count = var.evidence_api_instances.min
      max_instance_count = var.evidence_api_instances.max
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
          Platform__Role           = "evidence-api"
          Platform__SearchUrl      = google_cloud_run_v2_service.search.uri
          Platform__Audience       = google_cloud_run_v2_service.search.uri
          Platform__TimeoutSeconds = "90" # for search's answer; below the bank host's own, so it hears 503 before it gives up
        })
        content {
          name  = env.key
          value = env.value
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

  depends_on = [google_kms_crypto_key_iam_member.agents, google_storage_bucket_iam_member.models]
}

# ---- The regional internal Application Load Balancer: the one address the bank calls ----

# The load balancer's own proxies (Google's); one such subnet serves the network and region.
resource "google_compute_subnetwork" "proxies" {
  name          = "aml-platform-proxies"
  region        = local.region
  network       = google_compute_network.platform.id
  ip_cidr_range = cidrsubnet(var.network_range, 3, 1)
  purpose       = "REGIONAL_MANAGED_PROXY"
  role          = "ACTIVE"
}

resource "google_compute_subnetwork" "bank" {
  name          = "aml-platform-bank"
  region        = local.region
  network       = google_compute_network.platform.id
  ip_cidr_range = cidrsubnet(var.network_range, 7, 33)
}

resource "google_compute_address" "platform" {
  name         = "aml-platform"
  region       = local.region
  address_type = "INTERNAL"
  subnetwork   = google_compute_subnetwork.bank.id
}

resource "google_compute_region_network_endpoint_group" "evidence_api" {
  name                  = "aml-evidence-api"
  region                = local.region
  network_endpoint_type = "SERVERLESS"

  cloud_run {
    service = google_cloud_run_v2_service.evidence_api.name
  }
}

resource "google_compute_region_backend_service" "evidence_api" {
  name                  = "aml-evidence-api"
  region                = local.region
  load_balancing_scheme = "INTERNAL_MANAGED"
  protocol              = "HTTPS" # required and ignored for a serverless backend

  backend {
    group           = google_compute_region_network_endpoint_group.evidence_api.id
    balancing_mode  = "UTILIZATION"
    capacity_scaler = 1
  }
}

resource "google_compute_region_url_map" "platform" {
  name            = "aml-platform"
  region          = local.region
  default_service = google_compute_region_backend_service.evidence_api.id
}

resource "google_compute_region_ssl_policy" "platform" {
  name            = "aml-platform"
  region          = local.region
  profile         = "MODERN"
  min_tls_version = "TLS_1_2"
  depends_on      = [google_project_service.apis]
}

resource "google_compute_region_target_https_proxy" "platform" {
  name                             = "aml-platform"
  region                           = local.region
  url_map                          = google_compute_region_url_map.platform.id
  ssl_policy                       = google_compute_region_ssl_policy.platform.id
  certificate_manager_certificates = ["//certificatemanager.googleapis.com/${var.platform_certificate}"]
}

resource "google_compute_forwarding_rule" "platform" {
  name                  = "aml-platform"
  region                = local.region
  load_balancing_scheme = "INTERNAL_MANAGED"
  network               = google_compute_network.platform.id
  subnetwork            = google_compute_subnetwork.bank.id
  ip_address            = google_compute_address.platform.id
  ip_protocol           = "TCP"
  port_range            = "443"
  target                = google_compute_region_target_https_proxy.platform.id
  depends_on            = [google_compute_subnetwork.proxies]
}

# ---- HA VPN to the bank: two tunnels, routes by BGP. Cloud Interconnect is not defined. ----

resource "google_compute_ha_vpn_gateway" "bank" {
  name    = "aml-bank"
  region  = local.region
  network = google_compute_network.platform.id
}

resource "google_compute_external_vpn_gateway" "bank" {
  name            = "aml-bank"
  redundancy_type = length(var.bank_vpn.peer_addresses) == 2 ? "TWO_IPS_REDUNDANCY" : "SINGLE_IP_INTERNALLY_REDUNDANT"

  dynamic "interface" {
    for_each = var.bank_vpn.peer_addresses
    content {
      id         = interface.key
      ip_address = interface.value
    }
  }

  depends_on = [google_project_service.apis]
}

# The bank learns one route, the load balancer's address. What it advertises here should be its callers' ranges only, never a
# default route, which could draw the page fetches into the bank.
resource "google_compute_router" "bank" {
  name    = "aml-bank"
  region  = local.region
  network = google_compute_network.platform.id

  bgp {
    asn            = var.bank_vpn.platform_asn
    advertise_mode = "CUSTOM"

    advertised_ip_ranges {
      range       = "${google_compute_address.platform.address}/32"
      description = "The platform's address"
    }
  }
}

# The provider keeps each shared secret in the state (this version has no write-only argument): the state's store must be
# encrypted and as closed as the secret itself.
resource "google_compute_vpn_tunnel" "bank" {
  count                           = 2
  name                            = "aml-bank-${count.index}"
  region                          = local.region
  vpn_gateway                     = google_compute_ha_vpn_gateway.bank.id
  vpn_gateway_interface           = count.index
  peer_external_gateway           = google_compute_external_vpn_gateway.bank.id
  peer_external_gateway_interface = count.index % length(var.bank_vpn.peer_addresses)
  shared_secret                   = var.bank_vpn_shared_secrets[count.index]
  router                          = google_compute_router.bank.id
  ike_version                     = 2
}

resource "google_compute_router_interface" "bank" {
  count      = 2
  name       = "aml-bank-${count.index}"
  region     = local.region
  router     = google_compute_router.bank.name
  ip_range   = var.bank_vpn.tunnels[count.index].platform_range
  vpn_tunnel = google_compute_vpn_tunnel.bank[count.index].name
}

resource "google_compute_router_peer" "bank" {
  count           = 2
  name            = "aml-bank-${count.index}"
  region          = local.region
  router          = google_compute_router.bank.name
  interface       = google_compute_router_interface.bank[count.index].name
  peer_ip_address = var.bank_vpn.tunnels[count.index].peer_address
  peer_asn        = var.bank_vpn.peer_asn
}
